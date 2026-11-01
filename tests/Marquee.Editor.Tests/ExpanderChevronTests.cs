using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Marquee.Editor.Properties;
using Marquee.Editor.Shell;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

/// Every Expander header draws the editor's chevron: right when closed, down when open, in the palette's muted text
/// colour. The header text, Space and Enter still work, and the chevron adds nothing for a screen reader to read.
public class ExpanderChevronTests
{
    const string Layout = "canvas: { orientation: landscape }\n" +
        "widgets:\n  - { type: value, at: [0, 0], size: [200, 60], source: cpu.temp }\n";

    [Fact]
    public void A_closed_section_points_right_and_an_open_one_points_down() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Layout));
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var window = Show(editor);
        try
        {
            var raw = RawSection(window);
            raw.IsExpanded = false;
            Sta.Pump();
            var arrow = Arrow(Header(raw));
            Assert.Same(raw.FindResource("ChevronArrow"), arrow.Style);
            Assert.True(arrow.IsVisible);
            Assert.False(arrow.IsHitTestVisible);
            Assert.Equal(0, Angle(arrow));

            raw.IsExpanded = true;
            Sta.Pump();
            Assert.Equal(90, Angle(arrow));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void The_chevron_takes_its_colour_from_the_palette() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Layout));
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var window = Show(editor);
        try
        {
            var panel = (PropertiesView)((ContentControl)window.FindName("PropertiesPanel")).Content;
            // A key in the view's own dictionary wins over the merged MadJag palette, as a swapped palette would.
            panel.Resources["TextMuted"] = new SolidColorBrush(Colors.Lime);
            Sta.Pump();
            var arrow = Arrow(Header(RawSection(window)));
            Assert.Equal(Colors.Lime, Assert.IsType<SolidColorBrush>(arrow.Stroke).Color);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void The_header_keeps_its_text_toggles_with_space_and_enter_and_reads_as_its_text() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Layout));
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var window = Show(editor);
        try
        {
            var raw = RawSection(window);
            raw.IsExpanded = false;
            Sta.Pump();
            var header = Header(raw);
            Assert.Contains(Descendants(header).OfType<TextBlock>(), text => text.Text == Resources.Strings.RawSection);

            Press(window, header, Key.Space);
            Assert.True(raw.IsExpanded);
            Press(window, header, Key.Space);
            Assert.False(raw.IsExpanded);
            Press(window, header, Key.Enter);
            Assert.True(raw.IsExpanded);

            var peer = UIElementAutomationPeer.CreatePeerForElement(header);
            Assert.Equal(Resources.Strings.RawSection, peer.GetName());
            Assert.DoesNotContain(peer.GetChildren() ?? [],
                child => child is UIElementAutomationPeer element && element.Owner is System.Windows.Shapes.Shape);
        }
        finally { window.Close(); }
    });

    static MainWindow Show(OpenEditor editor)
    {
        var window = new MainWindow(editor.Model)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 1400, Height = 1100,
            ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        Sta.Pump();
        return window;
    }

    static Expander RawSection(Window window) => Descendants(window).OfType<Expander>().First(expander => expander.Name == "RawSection");

    static ToggleButton Header(Expander expander) => (ToggleButton)expander.Template.FindName("Header", expander);

    static System.Windows.Shapes.Path Arrow(ToggleButton header) => (System.Windows.Shapes.Path)header.Template.FindName("Arrow", header);

    static double Angle(UIElement element) => element.RenderTransform is RotateTransform rotate ? rotate.Angle : 0;

    /// Presses and releases a key on the header, as the keyboard would while it has focus. Space goes through
    /// ButtonBase: it captures the mouse on key down, and once it holds the capture it reads the left mouse button and
    /// Alt from this thread's key table, which follows the real mouse and keyboard while the window is active (the
    /// canvas takes focus on load, so it often is). A button the person holds, or one left down after they switch
    /// away, skips the click and leaves the capture held. So the table is first set to "nothing held"; it only
    /// changes when this thread reads input messages, and none are read until the key is released.
    static void Press(Window window, ButtonBase header, Key key)
    {
        Assert.False(header.IsMouseCaptured, "The header still holds the mouse capture from an earlier press.");
        Assert.True(SetKeyboardState(new byte[256]), "This thread's key table could not be cleared.");
        var source = PresentationSource.FromVisual(window)!;
        var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
        header.RaiseEvent(down);
        Assert.True(down.Handled, $"The header did not take {key}.");
        header.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyUpEvent });
        Assert.False(header.IsMouseCaptured, $"The header kept the mouse capture after {key} was released.");
        Sta.Pump();
    }

    /// Sets this thread's key table, the one GetKeyState reads; other threads and the real keyboard are unaffected.
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetKeyboardState(byte[] keys);

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }
}
