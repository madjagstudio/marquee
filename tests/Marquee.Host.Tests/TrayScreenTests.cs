using Marquee.Tests.TestSupport;

namespace Marquee.Host.Tests;

/// The marker the tray holds while it wants the screen. Each test uses a name of its own, so they never meet the real
/// tray's marker or each other's.
public class TrayScreenTests
{
    static string UniqueName() => new TestKernelNames().Local("Screen");

    [Fact]
    public void The_marker_is_held_until_it_is_let_go()
    {
        var name = UniqueName();

        using (TrayScreen.Hold(name))
            Assert.True(TrayScreen.IsHeld(name));

        Assert.False(TrayScreen.IsHeld(name));
    }

    [Fact]
    public void Releasing_one_scope_leaves_the_other_marker_held()
    {
        var firstName = UniqueName();
        var secondName = UniqueName();
        using var second = TrayScreen.Hold(secondName);
        using (TrayScreen.Hold(firstName))
        {
            Assert.True(TrayScreen.IsHeld(firstName));
            Assert.True(TrayScreen.IsHeld(secondName));
        }

        Assert.False(TrayScreen.IsHeld(firstName));
        Assert.True(TrayScreen.IsHeld(secondName));
    }

    [Fact]
    public void A_duplicate_name_keeps_the_marker_until_the_last_handle_closes()
    {
        var name = UniqueName();
        using (TrayScreen.Hold(name))
        {
            using (TrayScreen.Hold(name))
                Assert.True(TrayScreen.IsHeld(name));

            Assert.True(TrayScreen.IsHeld(name));
        }

        Assert.False(TrayScreen.IsHeld(name));
    }

    [Fact]
    public void Nobody_holds_a_marker_that_was_never_made()
    {
        Assert.False(TrayScreen.IsHeld(UniqueName()));
    }

    [Fact]
    public void Looking_does_not_keep_the_marker_alive()
    {
        var name = UniqueName();
        var held = TrayScreen.Hold(name);
        Assert.True(TrayScreen.IsHeld(name));

        held.Dispose();

        Assert.False(TrayScreen.IsHeld(name));
    }

    [Fact]
    public void The_names_are_per_user_and_session()
    {
        Assert.StartsWith(@"Local\Marquee-Tray-S-1-", TrayNames.Instance);
        Assert.StartsWith(@"Local\Marquee-Tray-Show-S-1-", TrayNames.ShowMenu);
        Assert.StartsWith(@"Local\Marquee-Screen-S-1-", TrayNames.Screen);
    }
}
