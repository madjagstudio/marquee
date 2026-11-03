using System.Runtime.ExceptionServices;
using Marquee.Core.Logging;
using Marquee.Core.Sensors;
using Marquee.Host.Resources;
using Marquee.Providers.Hardware;

namespace Marquee.Host;

/// One writer for normalized hardware keys. Each reader keeps its own mapping and lifetime; a recent primary
/// observation reserves its key, but only current samples are ever written to the destination or its history.
internal sealed class FallbackHardwareProvider : ISensorProvider, IRawReadings
{
    readonly ISensorProvider _primary;
    readonly ISensorProvider _fallback;
    readonly ILog _log;
    readonly TimeProvider _time;
    readonly Dictionary<string, long> _primaryObserved = new(StringComparer.Ordinal);
    readonly HashSet<string> _fallbackOwned = new(StringComparer.Ordinal);
    sealed class Retry
    {
        public int Failures;
        public long FailedAt;
        public TimeSpan Delay;
        public Exception? Failure;
    }
    readonly Retry _primaryRetry = new();
    readonly Retry _fallbackRetry = new();
    bool _disposed;

    public FallbackHardwareProvider(ISensorProvider primary, ISensorProvider fallback, ILog log, TimeProvider? time = null)
    {
        _primary = primary;
        _fallback = fallback;
        _log = log;
        _time = time ?? TimeProvider.System;
    }

    public string Name => Strings.HardwareFallbackSource;
    public TimeSpan Interval => TimeSpan.FromSeconds(1);
    public bool BackoffOnFailure => false;
    public IReadOnlyList<RawReading> LastReadings => (_primary as IRawReadings)?.LastReadings ?? [];

    public void Poll(SensorStore store)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var primary = Read(_primary, Strings.SensorSourceLhm, _primaryRetry);
        var fallback = Read(_fallback, Strings.SensorSourceHwInfo, _fallbackRetry,
            reportFailure: _fallbackOwned.Count > 0);

        foreach (var (key, value) in primary.Values)
        {
            _primaryObserved[key] = primary.Observed;
            if (!Publish(store, key, value, primary.Observed)) continue;
            if (_fallbackOwned.Remove(key)) _log.Info(Strings.HardwarePrimaryRestored(key));
        }

        var fallbackPublished = false;
        foreach (var (key, value) in fallback.Values)
        {
            if (_primaryObserved.TryGetValue(key, out var observed)
                && Remaining(observed) > TimeSpan.Zero) continue;
            if (!Publish(store, key, value, fallback.Observed)) continue;
            fallbackPublished = true;
            if (_fallbackOwned.Add(key)) _log.Info(Strings.HardwareFallbackActivated(key));
        }

        // Keep actionable runner/CLI failures, but only the failing child backs off. The runner continues calling
        // this composite at the hardware interval, including while primary ownership is waiting to expire.
        if (primary.Failure is { } failure && !fallbackPublished)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    (Dictionary<string, double> Values, long Observed, Exception? Failure) Read(
        ISensorProvider provider, string source, Retry retry, bool reportFailure = true)
    {
        if (retry.Failure is not null && _time.GetElapsedTime(retry.FailedAt) < retry.Delay)
            return (new Dictionary<string, double>(StringComparer.Ordinal), _time.GetTimestamp(), retry.Failure);
        // A new store per read prevents an omitted key from looking like a current sample. A throwing child may
        // already have written several keys; none of that partial sample is allowed through.
        var sample = new SensorStore(_time.GetUtcNow);
        try
        {
            provider.Poll(sample);
        }
        catch (Exception ex)
        {
            if (retry.Failures == 0 && reportFailure) _log.Error(Strings.SourceUnavailable(source, ex.Message));
            retry.Failures = Math.Min(retry.Failures + 1, 21);
            retry.FailedAt = _time.GetTimestamp();
            retry.Delay = TimeSpan.FromTicks(Math.Min(ProviderRunner.MaxRetry.Ticks, Interval.Ticks << (retry.Failures - 1)));
            retry.Failure = ex;
            return (new Dictionary<string, double>(StringComparer.Ordinal), _time.GetTimestamp(), ex);
        }

        var observed = _time.GetTimestamp();
        retry.Failures = 0;
        retry.Failure = null;
        var snapshot = sample.Snapshot();
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var key in snapshot.Keys)
        {
            if (IsHardware(key) && snapshot.TryGet(key, out var value)
                && value.Number is { } number && double.IsFinite(number))
                values.Add(key, number);
        }
        return (values, observed, null);
    }

    bool Publish(SensorStore store, string key, double value, long observed)
    {
        var ttl = Remaining(observed);
        if (ttl <= TimeSpan.Zero) return false;
        store.Set(key, value, ttl);
        return true;
    }

    TimeSpan Remaining(long observed) => LibreHardwareMonitorProvider.Ttl - _time.GetElapsedTime(observed);

    static bool IsHardware(string key) => key.StartsWith("cpu.", StringComparison.Ordinal)
        || key.StartsWith("gpu.", StringComparison.Ordinal)
        || key.StartsWith("ram.", StringComparison.Ordinal)
        || key.StartsWith("fan.", StringComparison.Ordinal);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _primary.Dispose(); }
        finally { _fallback.Dispose(); }
    }
}
