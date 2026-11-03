namespace Marquee.Core.Tests.TestSupport;

/// A manually advanced clock for deterministic wall time and elapsed time.
sealed class ManualTime(DateTimeOffset? start = null, TimeZoneInfo? localTimeZone = null) : TimeProvider
{
    readonly DateTimeOffset _start = (start ?? DateTimeOffset.UnixEpoch).ToUniversalTime();
    long _ticks;

    public override TimeZoneInfo LocalTimeZone => localTimeZone ?? TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => _start.AddTicks(_ticks);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public void Advance(TimeSpan by) => _ticks += by.Ticks;
}
