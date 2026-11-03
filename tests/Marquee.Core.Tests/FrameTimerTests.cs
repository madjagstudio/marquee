using System.Diagnostics;
using Marquee.Core.Rendering;

namespace Marquee.Core.Tests;

/// FrameTimer paces frames to about a millisecond without asking Windows for 1 ms ticks.
[Collection("Real-time render loop")]
public class FrameTimerTests
{
    static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / 30);

    [Fact]
    public void Windows_has_a_high_resolution_timer()
    {
        using var timer = new FrameTimer();

        Assert.True(timer.HighResolution);
    }

    [Fact]
    public void A_frame_long_wait_lasts_a_frame()
    {
        // Average 30 real one-frame waits to check that frame pacing does not return early.
        // Allow scheduler oversleep such as the 39.28 ms seen on CI, but keep the average under 45 ms:
        // rounding up to Windows' default 15.6 ms tick averages about 46.9 ms (30 fps drops to about 21 fps).
        // No other test catches that pacing regression.
        using var timer = new FrameTimer();
        var clock = Stopwatch.StartNew();

        for (var i = 0; i < 30; i++) Assert.True(timer.Wait(Frame, CancellationToken.None));

        var averageMilliseconds = clock.Elapsed.TotalMilliseconds / 30;
        Assert.True(averageMilliseconds >= Frame.TotalMilliseconds - 2,
            $"the average one-frame wait took {averageMilliseconds:0.00} ms; expected at least {Frame.TotalMilliseconds - 2:0.00} ms");
        Assert.True(averageMilliseconds < 45,
            $"the average one-frame wait took {averageMilliseconds:0.00} ms; expected under 45 ms");
    }

    [Fact]
    public void Cancelling_ends_the_wait_at_once()
    {
        using var timer = new FrameTimer();
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var clock = Stopwatch.StartNew();

        Assert.False(timer.Wait(TimeSpan.FromSeconds(10), stop.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"the wait took {clock.Elapsed.TotalMilliseconds:0} ms");
    }

    [Fact]
    public void Nothing_to_wait_for_returns_straight_away()
    {
        using var timer = new FrameTimer();

        Assert.True(timer.Wait(TimeSpan.Zero, CancellationToken.None));
        Assert.True(timer.Wait(TimeSpan.FromMilliseconds(-5), CancellationToken.None));
        Assert.False(timer.Wait(TimeSpan.Zero, new CancellationToken(canceled: true)));
    }
}
