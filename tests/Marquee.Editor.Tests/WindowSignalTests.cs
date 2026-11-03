using Marquee.Editor.Model;
using Marquee.Editor.Startup;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class WindowSignalTests
{
    [Fact]
    public void Sending_to_one_theme_does_not_set_another_themes_event()
    {
        using var one = new TestEnvironment();
        using var two = new TestEnvironment();
        var firstFolder = one.AddTheme("mine");
        var secondFolder = two.AddTheme("mine");
        Assert.NotEqual(ThemeIdentity.MutexName(firstFolder), ThemeIdentity.MutexName(secondFolder));
        Assert.NotEqual(WindowSignal.NameFor(firstFolder), WindowSignal.NameFor(secondFolder));
        using var first = new EventWaitHandle(false, EventResetMode.AutoReset,
            WindowSignal.NameFor(firstFolder));
        using var second = new EventWaitHandle(false, EventResetMode.AutoReset,
            WindowSignal.NameFor(secondFolder));

        Assert.True(WindowSignal.Send(firstFolder, TimeSpan.Zero));
        Assert.True(first.WaitOne(TimeSpan.Zero));
        Assert.False(second.WaitOne(TimeSpan.Zero));
        Assert.True(WindowSignal.Send(secondFolder, TimeSpan.Zero));
        Assert.True(second.WaitOne(TimeSpan.Zero));
    }

    [Fact]
    public void Temporary_roots_use_a_full_guid()
    {
        using var root = new TempFolder();
        Assert.True(Guid.TryParseExact(Path.GetFileName(root.Path)["marquee-shell-".Length..], "N", out _));
    }
}
