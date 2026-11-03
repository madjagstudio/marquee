using Marquee.Core.Tests.TestSupport;

namespace Marquee.Core.Tests;

public class ManualTimeTests
{
    [Fact]
    public void Default_clock_starts_at_epoch_and_advances_wall_and_elapsed_time()
    {
        var time = new ManualTime();
        var before = time.GetTimestamp();
        Assert.Equal(0L, before);
        Assert.Equal(DateTimeOffset.UnixEpoch, time.GetUtcNow());
        Assert.Equal(TimeZoneInfo.Utc, time.LocalTimeZone);

        time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(2), time.GetUtcNow());
        Assert.Equal(TimeSpan.FromSeconds(2), time.GetElapsedTime(before));
    }

    [Fact]
    public void Fixed_start_and_zone_control_local_time_across_midnight()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "TestMinusFive", TimeSpan.FromHours(-5), "TestMinusFive", "TestMinusFive");
        var start = new DateTimeOffset(2026, 10, 16, 23, 59, 59, TimeSpan.FromHours(-5));
        var time = new ManualTime(start, zone);
        var before = time.GetTimestamp();

        Assert.Equal(0L, before);
        Assert.Equal(start.UtcDateTime, time.GetUtcNow().UtcDateTime);
        Assert.Equal(TimeSpan.Zero, time.GetUtcNow().Offset);
        Assert.Equal(start.DateTime, time.GetLocalNow().DateTime);
        Assert.Equal(start.Offset, time.GetLocalNow().Offset);

        time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(start.AddSeconds(2).UtcDateTime, time.GetUtcNow().UtcDateTime);
        Assert.Equal(new DateTime(2026, 10, 17, 0, 0, 1), time.GetLocalNow().DateTime);
        Assert.Equal(start.Offset, time.GetLocalNow().Offset);
        Assert.Equal(TimeSpan.FromSeconds(2), time.GetElapsedTime(before));
    }
}
