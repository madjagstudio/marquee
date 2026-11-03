using Marquee.Core.Sensors;
using Marquee.Host.Tests.TestSupport;
using Marquee.Providers.Hardware;

namespace Marquee.Host.Tests;

public class FallbackHardwareProviderTests
{
    readonly ManualTime _time = new(DateTimeOffset.UnixEpoch);
    readonly ListLog _log = new();
    readonly FakeProvider _primary = new();
    readonly FakeProvider _fallback = new();

    FallbackHardwareProvider Create() => new(_primary, _fallback, _log, _time);
    SensorStore Store() => new(_time.GetUtcNow);
    static double Number(SensorStore store, string key)
    {
        Assert.True(store.Snapshot().TryGet(key, out var value));
        return Assert.IsType<double>(value.Number);
    }

    [Fact]
    public void Primary_wins_and_missing_keys_fall_back_with_one_log_per_transition()
    {
        _primary.Values["gpu.load"] = 12;
        _fallback.Values["gpu.load"] = 99;
        _fallback.Values["gpu.temp"] = 61;
        using var composite = Create();
        var store = Store();

        composite.Poll(store);
        Assert.Equal(61, Number(store, "gpu.temp"));
        Assert.Equal(12, Number(store, "gpu.load"));
        composite.Poll(store);
        Assert.Single(_log.Entries, x => x.Contains("'gpu.temp'"));
        _primary.Values["gpu.temp"] = 48;
        composite.Poll(store);
        composite.Poll(store);

        Assert.Equal(48, Number(store, "gpu.temp"));
        Assert.Equal(2, _log.Entries.Count(x => x.Contains("'gpu.temp'")));
        Assert.All(_log.Entries, entry => Assert.StartsWith("info:", entry));
        Assert.Equal(new double[] { 61, 61, 48, 48 }, store.Snapshot().History("gpu.temp"));
        Assert.Equal(new double[] { 12, 12, 12, 12 }, store.Snapshot().History("gpu.load"));
        Assert.Equal(4, _primary.PollCount);
        Assert.Equal(4, _fallback.PollCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Primary_reserves_key_until_exact_ttl_after_omission_or_failure(bool fail)
    {
        _primary.Values["gpu.temp"] = 48;
        _fallback.Values["gpu.temp"] = 61;
        using var composite = Create();
        var store = Store();
        composite.Poll(store);
        _primary.Values.Clear();
        _primary.Throw = fail;
        _time.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromTicks(1));
        if (fail) Assert.Throws<InvalidOperationException>(() => composite.Poll(store));
        else composite.Poll(store);
        Assert.Equal(48, Number(store, "gpu.temp"));
        Assert.Single(store.Snapshot().History("gpu.temp"));

        _time.Advance(TimeSpan.FromTicks(1));
        composite.Poll(store);
        Assert.Equal(61, Number(store, "gpu.temp"));
        Assert.Equal(2, store.Snapshot().History("gpu.temp").Count);
    }

    [Fact]
    public void Only_finite_numeric_hardware_keys_are_selected_without_deriving_memory_figures()
    {
        _primary.Values["gpu.load"] = 0;
        _primary.Values["gpu.temp"] = double.NaN;
        _primary.Values["cpu.temp"] = double.PositiveInfinity;
        _primary.Values["ram.used"] = 3;
        _primary.Values["custom.value"] = 1;
        _primary.Values["GPU.clock"] = 1;
        _primary.AfterWrite = store => store.Set("gpu.clock", "unknown", LibreHardwareMonitorProvider.Ttl);
        _fallback.Values["gpu.load"] = 99;
        _fallback.Values["gpu.temp"] = 61;
        _fallback.Values["cpu.temp"] = 50;
        _fallback.Values["gpu.clock"] = 1000;
        _fallback.Values["ram.available"] = 5;
        _fallback.Values["fan.case"] = 900;
        _fallback.Values["fps"] = 100;
        _fallback.Values["cpu.power"] = double.NegativeInfinity;
        using var composite = Create();
        var store = Store();
        composite.Poll(store);

        Assert.Equal(0, Number(store, "gpu.load"));
        Assert.Equal(61, Number(store, "gpu.temp"));
        Assert.Equal(50, Number(store, "cpu.temp"));
        Assert.Equal(1000, Number(store, "gpu.clock"));
        Assert.Equal(900, Number(store, "fan.case"));
        Assert.Equal(3, Number(store, "ram.used"));
        Assert.Equal(5, Number(store, "ram.available"));
        Assert.Equal(new[] { "cpu.temp", "fan.case", "gpu.clock", "gpu.load", "gpu.temp", "ram.available", "ram.used" }, store.Snapshot().Keys);
        Assert.All(store.Snapshot().Keys, key => Assert.Single(store.Snapshot().History(key)));
    }

    [Fact]
    public void Partial_failed_samples_are_discarded_and_primary_recovers_on_its_next_retry()
    {
        _primary.Values["gpu.temp"] = 48;
        _primary.Throw = true;
        _fallback.Values["gpu.temp"] = 61;
        using var composite = Create();
        var store = Store();
        composite.Poll(store);
        Assert.Equal(61, Number(store, "gpu.temp"));
        _primary.Throw = false;
        _primary.Values["gpu.temp"] = 49;
        _time.Advance(TimeSpan.FromSeconds(1));
        composite.Poll(store);
        Assert.Equal(new double[] { 61, 49 }, store.Snapshot().History("gpu.temp"));
        Assert.Equal(49, Number(store, "gpu.temp"));

        _primary.Values.Clear();
        _fallback.Throw = true;
        _time.Advance(TimeSpan.FromSeconds(5));
        composite.Poll(store);
        Assert.False(store.Snapshot().TryGet("gpu.temp", out _));
        Assert.Equal(2, store.Snapshot().History("gpu.temp").Count);
    }

    [Fact]
    public void Optional_fallback_can_start_later_and_outages_do_not_refresh_or_reset_ownership()
    {
        _primary.Values["gpu.load"] = 12;
        _fallback.Throw = true;
        using var composite = Create();
        var store = Store();
        composite.Poll(store);
        Assert.Equal(12, Number(store, "gpu.load"));
        Assert.Empty(_log.Entries);
        _time.Advance(TimeSpan.FromSeconds(1));
        _fallback.Throw = false;
        _fallback.Values["gpu.temp"] = 61;
        composite.Poll(store);
        _fallback.Values.Clear();
        _time.Advance(TimeSpan.FromSeconds(4));
        composite.Poll(store);
        Assert.Equal(61, Number(store, "gpu.temp"));
        _time.Advance(TimeSpan.FromSeconds(1));
        composite.Poll(store);
        Assert.False(store.Snapshot().TryGet("gpu.temp", out _));
        Assert.Single(store.Snapshot().History("gpu.temp"));
        _fallback.Values["gpu.temp"] = 62;
        composite.Poll(store);
        Assert.Equal(62, Number(store, "gpu.temp"));
        Assert.Single(_log.Entries, x => x.Contains("'gpu.temp'"));

        _primary.Values["gpu.temp"] = 48;
        composite.Poll(store);
        _primary.Values.Remove("gpu.temp");
        _time.Advance(TimeSpan.FromSeconds(5));
        composite.Poll(store);
        Assert.Equal(3, _log.Entries.Count(x => x.Contains("'gpu.temp'")));
    }

    [Fact]
    public void Both_faults_are_logged_once_per_episode_and_neither_blocks_the_other()
    {
        _primary.Throw = _fallback.Throw = true;
        using var composite = Create();
        var store = Store();
        Assert.Throws<InvalidOperationException>(() => composite.Poll(store));
        Assert.Throws<InvalidOperationException>(() => composite.Poll(store));
        Assert.Single(_log.Entries);
        Assert.All(_log.Entries, entry => Assert.Contains("sensor read failed", entry));
        Assert.Empty(store.Snapshot().Keys);
        _time.Advance(TimeSpan.FromSeconds(1));
        _primary.Throw = false;
        _primary.Values["gpu.load"] = 12;
        composite.Poll(store);
        Assert.Equal(12, Number(store, "gpu.load"));
        _time.Advance(TimeSpan.FromSeconds(1));
        _primary.Throw = true;
        Assert.Throws<InvalidOperationException>(() => composite.Poll(store));
        Assert.Equal(2, _log.Entries.Count);
        _time.Advance(TimeSpan.FromSeconds(1));
        _fallback.Throw = false;
        _fallback.Values["gpu.temp"] = 61;
        composite.Poll(store);
        Assert.Equal(61, Number(store, "gpu.temp"));
        _time.Advance(TimeSpan.FromSeconds(1));
        _fallback.Throw = true;
        Assert.Throws<InvalidOperationException>(() => composite.Poll(store));
        Assert.Throws<InvalidOperationException>(() => composite.Poll(store));
        Assert.Equal(4, _log.Entries.Count); // primary twice, activation, then a depended-on fallback fault once
        Assert.Equal(4, _primary.PollCount);
        Assert.Equal(4, _fallback.PollCount);
        Assert.Equal(TimeSpan.FromSeconds(1), composite.Interval);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("nonhardware")]
    [InlineData("nonfinite")]
    [InlineData("expired")]
    public void Primary_failure_reaches_callers_when_fallback_has_no_publishable_sample(string sample)
    {
        var failure = new InvalidOperationException("LHM driver access denied; run elevated");
        _primary.AfterWrite = _ => throw failure;
        if (sample == "nonhardware") _fallback.Values["custom.value"] = 1;
        if (sample == "nonfinite") _fallback.Values["gpu.temp"] = double.NaN;
        if (sample == "expired")
        {
            _fallback.Values["gpu.temp"] = 61;
            _fallback.AfterWrite = _ => _time.Advance(LibreHardwareMonitorProvider.Ttl);
        }
        using var composite = Create();
        var store = Store();

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => composite.Poll(store)));
        Assert.Empty(store.Snapshot().Keys);
    }

    [Fact]
    public void Runner_exposes_primary_failure_to_tray_and_clears_it_when_fallback_recovers()
    {
        _primary.Throw = true;
        using var recover = new ManualResetEventSlim();
        _fallback.BeforeWrite = () =>
        {
            if (!recover.IsSet) throw new InvalidOperationException("shared memory unavailable");
        };
        _fallback.Values["gpu.temp"] = 61;
        using var runner = new ProviderRunner(Store(), _log, firstRetry: TimeSpan.FromMilliseconds(50));
        runner.Start(new FallbackHardwareProvider(_primary, _fallback, _log));

        Assert.True(SpinWait.SpinUntil(() => runner.Problems.Count == 1, TimeSpan.FromSeconds(5)));
        Assert.Contains("check driver access", Assert.Single(runner.Problems));
        recover.Set();
        Assert.True(SpinWait.SpinUntil(() => runner.Problems.Count == 0, TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(6)]
    public void Slow_fallback_reduces_primary_ttl_and_never_publishes_an_expired_sample(int seconds)
    {
        _primary.Values["gpu.temp"] = 48;
        _fallback.Values["gpu.temp"] = 61;
        _fallback.Values["cpu.temp"] = 50;
        _fallback.BeforeWrite = () => _time.Advance(TimeSpan.FromSeconds(seconds));
        using var composite = Create();
        var store = Store();
        composite.Poll(store);
        Assert.Equal(50, Number(store, "cpu.temp"));
        if (seconds < 5)
        {
            Assert.Equal(48, Number(store, "gpu.temp"));
            _time.Advance(TimeSpan.FromSeconds(5 - seconds));
        }
        else
        {
            Assert.Equal(61, Number(store, "gpu.temp"));
            Assert.Equal(new double[] { 61 }, store.Snapshot().History("gpu.temp"));
            _time.Advance(LibreHardwareMonitorProvider.Ttl);
        }
        Assert.False(store.Snapshot().TryGet("gpu.temp", out _));
    }

    [Fact]
    public void Only_the_failing_child_backs_off_and_success_resets_its_retry_delay()
    {
        _primary.Throw = true;
        _fallback.Values["gpu.temp"] = 61;
        using var composite = Create();
        var store = Store();
        for (var second = 0; second < 8; second++)
        {
            composite.Poll(store);
            Assert.Equal(61, Number(store, "gpu.temp"));
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.Equal(4, _primary.PollCount); // 0, 1, 3, 7 seconds
        Assert.Equal(8, _fallback.PollCount);
        _primary.Throw = false;
        _primary.Values["gpu.temp"] = 48;
        _time.Advance(TimeSpan.FromSeconds(7));
        composite.Poll(store); // retry at 15 seconds succeeds
        Assert.Equal(48, Number(store, "gpu.temp"));
        _primary.Throw = true;
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Throws<InvalidOperationException>(() => composite.Poll(store));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Throws<InvalidOperationException>(() => composite.Poll(store));
        Assert.Equal(7, _primary.PollCount); // the new episode retries after one second
        Assert.Equal(11, _fallback.PollCount);
    }

    [Fact]
    public void Runner_keeps_fallback_polling_at_hardware_interval_after_primary_failures()
    {
        var store = new SensorStore();
        _primary.Values["gpu.temp"] = 48;
        _primary.BeforeWrite = () =>
        {
            if (_primary.PollCount > 1) throw new InvalidOperationException("driver unavailable");
        };
        _fallback.Values["gpu.temp"] = 61;
        using var runner = new ProviderRunner(store, _log);
        runner.Start(new FallbackHardwareProvider(_primary, _fallback, _log));
        Assert.True(SpinWait.SpinUntil(() => store.Snapshot().TryGet("gpu.temp", out var value)
            && value.Number == 48, TimeSpan.FromSeconds(2)));
        Assert.True(SpinWait.SpinUntil(() => store.Snapshot().TryGet("gpu.temp", out var value)
            && value.Number == 61, TimeSpan.FromSeconds(6.5)), "Fallback must take over at expiry, not at the composite's next backoff.");
    }

    [Fact]
    public void Primary_observation_time_is_captured_after_its_read_finishes()
    {
        _primary.BeforeWrite = () => _time.Advance(TimeSpan.FromSeconds(3));
        _primary.Values["gpu.temp"] = 48;
        _fallback.Values["gpu.temp"] = 61;
        using var composite = Create();
        var store = Store();
        composite.Poll(store);
        _primary.BeforeWrite = null;
        _primary.Values.Clear();
        _time.Advance(TimeSpan.FromSeconds(4));
        composite.Poll(store);
        Assert.Equal(48, Number(store, "gpu.temp"));
        _time.Advance(TimeSpan.FromSeconds(1));
        composite.Poll(store);
        Assert.Equal(61, Number(store, "gpu.temp"));
    }

    [Fact]
    public void Private_store_filters_values_that_expired_during_the_child_poll()
    {
        _primary.Values["gpu.temp"] = 48;
        _primary.AfterWrite = _ => _time.Advance(TimeSpan.FromSeconds(5));
        _fallback.Values["gpu.temp"] = 61;
        using var composite = Create();
        var store = Store();
        composite.Poll(store);
        Assert.Equal(61, Number(store, "gpu.temp"));
        Assert.Single(store.Snapshot().History("gpu.temp"));
    }

    [Fact]
    public void Raw_readings_always_belong_to_primary_even_during_fallback()
    {
        _primary.LastReadings = [new(HardwareKind.Gpu, "primary", "Load", "GPU Core", 12)];
        _fallback.LastReadings = [new(HardwareKind.Gpu, "fallback", "Temperature", "GPU Temperature", 61)];
        _fallback.Values["gpu.temp"] = 61;
        using var composite = Create();
        composite.Poll(Store());
        Assert.Same(_primary.LastReadings, composite.LastReadings);
        Assert.Contains("raw: LibreHardwareMonitor", composite.Name);
        _primary.Throw = true;
        composite.Poll(Store());
        Assert.Same(_primary.LastReadings, composite.LastReadings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_children_are_disposed_once_even_if_primary_disposal_throws(bool fail)
    {
        _primary.ThrowOnDispose = fail;
        var composite = Create();
        if (fail) Assert.Throws<InvalidOperationException>(composite.Dispose);
        else composite.Dispose();
        composite.Dispose();
        Assert.Equal(1, _primary.DisposeCount);
        Assert.Equal(1, _fallback.DisposeCount);
    }

    internal sealed class FakeProvider : ISensorProvider, IRawReadings
    {
        public Dictionary<string, double> Values { get; } = new();
        public bool Throw { get; set; }
        public bool ThrowOnDispose { get; set; }
        public Action? BeforeWrite { get; set; }
        public Action<SensorStore>? AfterWrite { get; set; }
        public int PollCount { get; private set; }
        public int DisposeCount { get; private set; }
        public string Name => "Fake hardware";
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public IReadOnlyList<RawReading> LastReadings { get; set; } = [];
        public void Poll(SensorStore store)
        {
            PollCount++;
            BeforeWrite?.Invoke();
            foreach (var (key, value) in Values) store.Set(key, value, LibreHardwareMonitorProvider.Ttl);
            AfterWrite?.Invoke(store);
            if (Throw) throw new InvalidOperationException("sensor read failed; check driver access");
        }
        public void Dispose()
        {
            DisposeCount++;
            if (ThrowOnDispose) throw new InvalidOperationException("dispose failed");
        }
    }
}
