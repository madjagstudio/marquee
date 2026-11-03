using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Marquee.Editor.Canvas;
using Marquee.Editor.Session;
using Marquee.Editor.Shell;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class CanvasZoomKeyboardTests
{
    static RoutedCommand Command(string name) => name switch
    {
        nameof(MainWindow.CanvasZoomInCommand) => MainWindow.CanvasZoomInCommand,
        nameof(MainWindow.CanvasZoomOutCommand) => MainWindow.CanvasZoomOutCommand,
        nameof(MainWindow.CanvasFitCommand) => MainWindow.CanvasFitCommand,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [InlineData(Key.OemPlus, ModifierKeys.Control, "CanvasZoomInCommand")]
    [InlineData(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Shift, "CanvasZoomInCommand")]
    [InlineData(Key.Add, ModifierKeys.Control, "CanvasZoomInCommand")]
    [InlineData(Key.OemMinus, ModifierKeys.Control, "CanvasZoomOutCommand")]
    [InlineData(Key.Subtract, ModifierKeys.Control, "CanvasZoomOutCommand")]
    [InlineData(Key.D0, ModifierKeys.Control, "CanvasFitCommand")]
    [InlineData(Key.NumPad0, ModifierKeys.Control, "CanvasFitCommand")]
    public void Modified_keys_bind_to_the_expected_routed_command(Key key, ModifierKeys modifiers, string name) => Hosted(window =>
    {
        var binding = Assert.Single(window.InputBindings.OfType<KeyBinding>(), b => b.Key == key && b.Modifiers == modifiers);
        Assert.Same(Command(name), binding.Command);
        Assert.Single(window.CommandBindings.Cast<CommandBinding>(), b => b.Command == binding.Command);
        Assert.DoesNotContain(window.InputBindings.OfType<KeyBinding>(), b =>
            b.Modifiers == ModifierKeys.None && b.Key is Key.OemPlus or Key.OemMinus or Key.Add or Key.Subtract or Key.D0 or Key.NumPad0);
        window.Model.Canvas.Zoom = 1;
        Execute(window, name);
        if (name == "CanvasFitCommand") Assert.True(window.Model.Canvas.IsFitZoom);
        else AssertZoom(window, name == "CanvasZoomInCommand" ? 1.2 : 1 / 1.2, null);
    });

    [Fact]
    public void Commands_update_status_and_presets_and_fit_remains_responsive() => Hosted(window =>
    {
        window.Model.Canvas.Zoom = 1;
        Execute(window, "CanvasZoomInCommand");
        AssertZoom(window, 1.2, null);
        Execute(window, "CanvasZoomOutCommand");
        AssertZoom(window, 1, "Actual");
        Execute(window, "CanvasFitCommand");
        Assert.True(window.Model.Canvas.IsFitZoom);
        AssertWidthLimited();
        var fit = window.Model.Canvas.Transform.Zoom;
        // Shrinking also works when the virtual screen prevents Windows from widening the window.
        window.Width -= 400;
        window.UpdateLayout();
        Sta.Pump();
        AssertWidthLimited();
        Assert.True(window.Model.Canvas.Transform.Zoom < fit);
        AssertZoom(window, window.Model.Canvas.Transform.Zoom, "Fit");

        void AssertWidthLimited()
        {
            var scroller = (ScrollViewer)View(window).FindName("Scroller");
            var canvas = window.Model.Canvas.Session!.CanvasSize;
            var spare = 2 * CanvasView.Gutter + 1;
            Assert.True(canvas.Width > canvas.Height);
            Assert.True((scroller.ActualWidth - spare) / canvas.Width <
                (scroller.ActualHeight - spare) / canvas.Height);
        }
    });

    [Theory]
    [InlineData("CanvasZoomInCommand", 2.4)]
    [InlineData("CanvasZoomOutCommand", 2 / 1.2)]
    public void Commands_anchor_the_measured_viewport_center(string name, double expected) => Hosted(window =>
    {
        window.Model.Canvas.Zoom = 2;
        window.UpdateLayout();
        var view = View(window);
        var surface = (FrameworkElement)view.FindName("Surface");
        var scroller = (ScrollViewer)view.FindName("Scroller");
        scroller.ScrollToHorizontalOffset(scroller.ScrollableWidth / 2);
        scroller.ScrollToVerticalOffset(scroller.ScrollableHeight / 2);
        Sta.Pump();
        Assert.True(scroller.HorizontalOffset > 0 && scroller.VerticalOffset > 0);
        var center = new Point(scroller.ViewportWidth / 2, scroller.ViewportHeight / 2);
        var local = scroller.TranslatePoint(center, surface);
        var scale = window.Model.Canvas.Transform.Scale;
        var theme = new Point(local.X / scale, local.Y / scale);
        Execute(window, name);
        Assert.Equal(expected, window.Model.Canvas.Transform.Zoom, 9);
        scale = window.Model.Canvas.Transform.Scale;
        var actual = surface.TranslatePoint(new Point(theme.X * scale, theme.Y * scale), scroller);
        Assert.InRange(Math.Abs(actual.X - center.X), 0, 1);
        Assert.InRange(Math.Abs(actual.Y - center.Y), 0, 1);
    });

    [Theory]
    [InlineData(0.05, "CanvasZoomOutCommand", 0.05)]
    [InlineData(0.055, "CanvasZoomOutCommand", 0.05)]
    [InlineData(8, "CanvasZoomInCommand", 8)]
    [InlineData(7, "CanvasZoomInCommand", 8)]
    public void Commands_clamp_at_the_limits(double initial, string name, double expected) => Hosted(window =>
    {
        window.Model.Canvas.Zoom = initial;
        Execute(window, name);
        Execute(window, name);
        AssertZoom(window, expected, null);
        var scroller = (ScrollViewer)View(window).FindName("Scroller");
        Assert.InRange(scroller.HorizontalOffset, 0, scroller.ScrollableWidth);
        Assert.InRange(scroller.VerticalOffset, 0, scroller.ScrollableHeight);
    });

    [Fact]
    public void Canvas_and_non_editable_toolbar_focus_allow_navigation() => Hosted(window =>
    {
        Focus(window, View(window));
        window.Model.Canvas.Zoom = 1;
        Execute(window, "CanvasZoomInCommand");
        Focus(window, Presets(window)["Actual"]);
        Execute(window, "CanvasZoomOutCommand");
        AssertZoom(window, 1, "Actual");
    });

    [Fact]
    public void Property_text_entry_disables_all_zoom_commands() => Hosted(window =>
    {
        window.Model.Canvas.Session!.Select([OpenEditor.P("widgets[0]")]);
        Sta.Pump();
        var properties = (ContentControl)window.FindName("PropertiesPanel");
        var box = Descendants(properties).OfType<TextBox>().First(b => b.IsVisible && b.IsEnabled);
        Focus(window, box);
        AssertCommandsDisabled(window);
        Assert.Equal(TestEnvironment.Layout, window.Model.Canvas.Session.Document.Text);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Typing_control_descendants_are_guarded(bool editableCombo) => Hosted(window =>
    {
        // Focusable template content exercises the ancestor guard, rather than a TextBox focused directly.
        Control control = editableCombo ? new ComboBox { IsEditable = true } : new PasswordBox();
        control.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Border Focusable='True' Width='100' Height='30' /></ControlTemplate>");
        ((ContentControl)window.FindName("PropertiesPanel")).Content = control;
        window.UpdateLayout();
        Focus(window, Descendants(control).OfType<Border>().First());
        AssertCommandsDisabled(window);
        // The same guard protects existing editing keys when the source is template content.
        var session = window.Model.Canvas.Session!;
        session.Select([OpenEditor.P("widgets[0]")]);
        var focused = (UIElement)Keyboard.FocusedElement;
        focused.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Delete)
            { RoutedEvent = Keyboard.KeyDownEvent });
        Assert.Equal(TestEnvironment.Layout, session.Document.Text);
    });

    [Fact]
    public void Detached_canvas_disables_navigation() => Hosted(window =>
    {
        window.Model.Canvas.Detach();
        AssertCommandsDisabled(window);
    });

    [Fact]
    public void Selection_and_drag_after_keyboard_zoom_move_the_same_widget() => Hosted(window =>
    {
        var canvas = window.Model.Canvas;
        var session = canvas.Session!;
        canvas.Zoom = 1;
        Execute(window, "CanvasZoomInCommand");
        Point At(double x, double y) => new(x * canvas.Transform.Scale, y * canvas.Transform.Scale);
        canvas.PointerDown(At(200, 150), ModifierKeys.None, 1);
        Assert.Equal([OpenEditor.P("widgets[0]")], session.Selection);
        canvas.PointerMove(At(500, 300), ModifierKeys.Alt);
        canvas.PointerUp(At(500, 300), ModifierKeys.Alt);
        Assert.Contains("at: [400, 250], size: [200, 100]", session.Document.Text);
        Assert.Equal(1, session.History.Count);
        window.Model.Undo();
        Assert.Equal(TestEnvironment.Layout, session.Document.Text);
    });

    [Theory]
    [InlineData("CanvasZoomInCommand")]
    [InlineData("CanvasZoomOutCommand")]
    [InlineData("CanvasFitCommand")]
    public void Keyboard_zoom_cancels_an_active_preview_without_editing(string name) => Hosted(window =>
    {
        var canvas = window.Model.Canvas;
        var session = canvas.Session!;
        var autosaver = window.Model.Workspace!.Autosaver!;
        var saveState = autosaver.State;
        canvas.Zoom = 1;
        Point At(double x, double y) => new(x * canvas.Transform.Scale, y * canvas.Transform.Scale);
        canvas.PointerDown(At(200, 150), ModifierKeys.None, 1);
        canvas.PointerMove(At(500, 300), ModifierKeys.Alt);
        Assert.True(session.IsPreviewing);

        Execute(window, name);

        Assert.False(canvas.IsDragging);
        Assert.False(session.IsPreviewing);
        Assert.Empty(session.PreviewPlacements);
        canvas.PointerMove(At(600, 350), ModifierKeys.Alt);
        canvas.PointerUp(At(600, 350), ModifierKeys.Alt);
        Assert.Equal(TestEnvironment.Layout, session.Document.Text);
        Assert.False(session.CanUndo);
        Assert.Equal(0, session.History.Count);
        Assert.Equal(saveState, autosaver.State);
        Assert.Equal(TestEnvironment.Layout, File.ReadAllText(session.LayoutPath));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Toolbar_wheel_keyboard_and_fit_stay_synchronized(bool readOnly) => Hosted(window =>
    {
        Assert.Equal(readOnly, window.Model.IsReadOnly);
        var session = window.Model.Canvas.Session!;
        var document = session.Document;
        var saveState = window.Model.Workspace!.Autosaver?.State;
        var button = Presets(window)["Double"];
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        Sta.Pump();
        AssertZoom(window, 2, "Double");
        var scroller = (ScrollViewer)View(window).FindName("Scroller");
        Assert.True(View(window).HandleWheel(-120, ModifierKeys.Control, new Point(scroller.ViewportWidth / 2, scroller.ViewportHeight / 2)));
        AssertZoom(window, 2 / 1.2, null);
        Execute(window, "CanvasZoomInCommand");
        AssertZoom(window, 2, "Double");
        Execute(window, "CanvasFitCommand");
        AssertZoom(window, window.Model.Canvas.Transform.Zoom, "Fit");
        Assert.Same(document, session.Document);
        Assert.False(session.CanUndo);
        Assert.Equal(0, session.History.Count);
        Assert.Equal(saveState, window.Model.Workspace.Autosaver?.State);
        Assert.Equal(TestEnvironment.Layout, File.ReadAllText(session.LayoutPath));
    }, readOnly);

    static void AssertCommandsDisabled(MainWindow window)
    {
        var zoom = window.Model.Canvas.Zoom;
        foreach (var name in new[] { "CanvasZoomInCommand", "CanvasZoomOutCommand", "CanvasFitCommand" })
        {
            var command = Command(name);
            Assert.False(command.CanExecute(null, window));
            command.Execute(null, window);
        }
        Assert.Equal(zoom, window.Model.Canvas.Zoom);
    }

    static void Focus(MainWindow window, IInputElement element)
    {
        window.Activate();
        Keyboard.Focus(element);
        Sta.Pump();
        Assert.Same(element, Keyboard.FocusedElement);
    }

    static void Execute(MainWindow window, string name)
    {
        var command = Command(name);
        Assert.True(command.CanExecute(null, window));
        command.Execute(null, window);
        Sta.Pump();
    }

    static void AssertZoom(MainWindow window, double zoom, string? preset)
    {
        window.UpdateLayout();
        Sta.Pump();
        var canvas = window.Model.Canvas;
        Assert.Equal(zoom, canvas.Transform.Zoom, 9);
        Assert.Equal($"{zoom * 100:0}%", canvas.ZoomText);
        Assert.Equal(preset == "Fit", canvas.IsFitZoom);
        Assert.Equal(preset == "Actual", canvas.IsActualZoom);
        Assert.Equal(preset == "Double", canvas.IsDoubleZoom);
        foreach (var (name, button) in Presets(window))
        {
            Assert.Same(window.FindResource(name == preset ? "Red" : "Clear"), button.BorderBrush);
            Assert.Same(window.FindResource(name == preset ? "SelectionFill" : "Clear"), button.Background);
        }
        var status = Assert.Single(Descendants(window).OfType<TextBlock>(), text =>
            BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path.Path == "Canvas.ZoomText");
        Assert.Equal(canvas.ZoomText, status.Text);
    }

    static Dictionary<string, Button> Presets(MainWindow window) => Descendants(window).OfType<Button>()
        .Where(button => button.Command == window.Model.ZoomCommand)
        .ToDictionary(button => (string)button.CommandParameter);

    static CanvasView View(MainWindow window) => (CanvasView)window.FindName("CanvasArea");

    static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    static void Hosted(Action<MainWindow> test, bool readOnly = false) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        var ui = SynchronizationContext.Current!;
        var workspace = EditorWorkspace.Open(environment.AddTheme("mine", installed: readOnly), environment.Environment, ui)!;
        var window = new MainWindow(new MainViewModel(environment.Environment, workspace, ui))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000,
            Width = 1400, Height = 600, ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            window.Show();
            Sta.Pump();
            test(window);
        }
        finally { window.Close(); }
    });
}
