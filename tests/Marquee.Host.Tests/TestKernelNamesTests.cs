using Marquee.Tests.TestSupport;

namespace Marquee.Host.Tests;

public class TestKernelNamesTests
{
    [Fact]
    public void Names_are_stable_only_within_their_scope_and_purpose()
    {
        var one = new TestKernelNames();
        var two = new TestKernelNames();
        Assert.Equal(one.Local("Quit"), one.Local("Quit"));
        Assert.NotEqual(one.Local("Quit"), two.Local("Quit"));
        Assert.NotEqual(one.Local("Quit"), one.Local("Show"));
        Assert.StartsWith(@"Local\Marquee.Tests.", one.Local("Quit"));
        Assert.Equal($@"Session\17\{one.Id("Quit")}", one.InSession(17, "Quit"));
    }

    [Fact]
    public void Session_addressing_signals_only_the_selected_scope()
    {
        var one = new TestKernelNames();
        var two = new TestKernelNames();
        using var first = new EventWaitHandle(false, EventResetMode.AutoReset, one.Local("Quit"));
        using var second = new EventWaitHandle(false, EventResetMode.AutoReset, two.Local("Quit"));
        var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        Assert.True(TrayStopper.AskToQuit(one.InSession(session, "Quit")));
        Assert.True(first.WaitOne(TimeSpan.Zero));
        Assert.False(second.WaitOne(TimeSpan.Zero));
        Assert.True(TrayStopper.AskToQuit(two.InSession(session, "Quit")));
        Assert.True(second.WaitOne(TimeSpan.Zero));
    }
}
