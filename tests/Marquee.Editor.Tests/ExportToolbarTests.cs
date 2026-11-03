using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Dialogs;
using Marquee.Editor.Resources;
using Marquee.Editor.Session;
using Marquee.Editor.Shell;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class ExportToolbarTests
{
    [Theory]
    [InlineData(960, false)]
    [InlineData(1400, false)]
    [InlineData(960, true)]
    [InlineData(1400, true)]
    public void Export_is_visible_accessible_and_uses_existing_availability(
        double width, bool readOnly) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        using var editor = new OpenEditor(environment,
            environment.AddTheme(new string('x', 80), installed: readOnly));
        var window = Show(editor, width);
        try
        {
            var button = Assert.IsType<Button>(window.FindName("ExportThemeButton"));
            Assert.True(button.IsVisible);
            Assert.Equal(Strings.ExportThemeMenu, button.Content);
            Assert.Equal(readOnly ? Strings.ExportThemeReadOnlyTip : Strings.ExportThemeTip, button.ToolTip);
            Assert.True(ToolTipService.GetShowOnDisabled(button));
            Assert.Same(editor.Model.ExportThemeCommand, button.Command);
            Assert.Equal(!readOnly, button.IsEnabled);
            Assert.True(button.Focusable);
            Assert.True(KeyboardNavigation.GetIsTabStop(button));
            Assert.NotNull(button.FocusVisualStyle);
            var peer = new ButtonAutomationPeer(button);
            Assert.Equal(Strings.ExportThemeMenu, peer.GetName());
            Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
            Assert.NotNull(peer.GetPattern(PatternInterface.Invoke));

            var bar = Assert.IsType<Grid>(button.Parent);
            var layers = (UIElement)window.FindName("LayersToggle");
            Assert.Equal(bar.Children.IndexOf(layers) + 1, bar.Children.IndexOf(button));
            var root = (FrameworkElement)window.Content;
            foreach (var control in bar.Children.OfType<FrameworkElement>())
            {
                Assert.True(control.IsVisible);
                var bounds = control.TransformToAncestor(root).TransformBounds(
                    new Rect(0, 0, control.ActualWidth, control.ActualHeight));
                Assert.True(bounds.Width > 0 && bounds.Height > 0);
                Assert.True(bounds.Left >= -1 && bounds.Top >= -1);
                Assert.True(bounds.Right <= root.ActualWidth + 1);
                Assert.True(bounds.Bottom <= root.ActualHeight + 1);
                var center = control.TranslatePoint(new Point(0, control.ActualHeight / 2), bar).Y;
                Assert.True(Math.Abs(center - bar.ActualHeight / 2) <= 1,
                    $"Window bar wraps at {width}: available {bar.ActualWidth}; " +
                    string.Join("; ", bar.Children.OfType<FrameworkElement>().Select(c =>
                        $"{c.GetType().Name} {c.Name}: width {c.ActualWidth}, margin {c.Margin}")));
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Toolbar_and_retained_menu_both_open_the_export_dialog() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        var window = Show(editor, 1400);
        try
        {
            var before = editor.Session.Document.Text;
            var history = editor.Session.History.Count;
            var button = Assert.IsType<Button>(window.FindName("ExportThemeButton"));
            var invoke = (IInvokeProvider)new ButtonAutomationPeer(button)
                .GetPattern(PatternInterface.Invoke);
            invoke.Invoke();
            Assert.True(Sta.PumpUntil(() => environment.Dialogs.ExportSuggestions.Count == 1));

            var menu = Assert.IsType<MenuItem>(window.FindName("ThemeMenu"));
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, menu));
            var item = Assert.Single(menu.Items.OfType<MenuItem>(),
                entry => ReferenceEquals(entry.Command, editor.Model.ExportThemeCommand));
            Assert.Equal(Strings.ExportThemeMenu, Assert.IsType<TextBlock>(item.Header).Text);
            Assert.True(item.IsEnabled);
            ((IInvokeProvider)new MenuItemAutomationPeer(item)
                .GetPattern(PatternInterface.Invoke)).Invoke();
            Assert.True(Sta.PumpUntil(() => environment.Dialogs.ExportSuggestions.Count == 2));
            Assert.Equal(new[] { "mine.zip", "mine.zip" }, environment.Dialogs.ExportSuggestions);
            Assert.Equal(before, editor.Session.Document.Text);
            Assert.Equal(history, editor.Session.History.Count);
            Assert.True(button.IsEnabled);
            Assert.Empty(environment.Dialogs.Errors);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Export_explains_a_paused_theme_and_recovers_when_the_file_is_fixed() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        var folder = environment.AddTheme("mine");
        using var editor = new OpenEditor(environment, folder);
        var window = Show(editor, 960);
        try
        {
            var button = Assert.IsType<Button>(window.FindName("ExportThemeButton"));
            var layout = Path.Combine(folder, "layout.yaml");
            File.WriteAllText(layout, "canvas: [\n");
            Assert.True(Sta.PumpUntil(() => !button.IsEnabled &&
                Equals(button.ToolTip, Strings.ExportThemePausedTip)));
            Assert.True(ToolTipService.GetShowOnDisabled(button));
            File.WriteAllText(layout, TestEnvironment.Layout);
            Assert.True(Sta.PumpUntil(() => button.IsEnabled &&
                Equals(button.ToolTip, Strings.ExportThemeTip)));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Export_button_is_disabled_during_export_and_enabled_afterwards() => Sta.Run(() =>
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var validator = new ThemeValidator((_, _, _) =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var environment = new TestEnvironment(themeValidator: validator);
        var folder = environment.AddTheme("mine",
            "canvas: { orientation: landscape }\nbackground: [{ shader: glow.sksl }]\n");
        File.WriteAllText(Path.Combine(folder, "glow.sksl"),
            "half4 main(float2 p) { return half4(0, 0, 0, 1); }");
        environment.Dialogs.ThemeExportAnswer = Path.Combine(environment.Root, "out.zip");
        using var editor = new OpenEditor(environment, folder);
        var window = Show(editor, 960);
        Task? export = null;
        try
        {
            var button = Assert.IsType<Button>(window.FindName("ExportThemeButton"));
            Assert.True(button.IsEnabled);
            export = editor.Model.ExportThemeAsync();
            Assert.True(Sta.PumpUntil(() => entered.IsSet));
            Assert.False(export.IsCompleted);
            Assert.False(button.IsEnabled);
            Assert.Equal(Strings.ExportThemeBusyTip, button.ToolTip);
            release.Set();
            Assert.True(Sta.PumpUntil(() => export.IsCompleted));
            export.GetAwaiter().GetResult();
            Sta.Pump();
            Assert.True(button.IsEnabled);
            Assert.Equal(Strings.ExportThemeTip, button.ToolTip);
            Assert.True(File.Exists(environment.Dialogs.ThemeExportAnswer));
            Assert.Empty(environment.Dialogs.Errors);
        }
        finally
        {
            release.Set();
            if (export is not null) Assert.True(Sta.PumpUntil(() => export.IsCompleted));
            window.Close();
        }
    });

    [Fact]
    public void Tab_order_runs_from_layers_through_export_to_show_on_screen() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
        var window = Show(editor, 960);
        try
        {
            var layers = (UIElement)window.FindName("LayersToggle");
            var export = Assert.IsType<Button>(window.FindName("ExportThemeButton"));
            var bar = Assert.IsType<Grid>(export.Parent);
            var show = Assert.Single(bar.Children.OfType<Button>(),
                button => ReferenceEquals(button.Command, editor.Model.ShowOnScreenCommand));
            window.Activate();
            Assert.True(layers.Focus());
            Assert.True(layers.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.Same(export, Keyboard.FocusedElement);
            Assert.True(export.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.Same(show, Keyboard.FocusedElement);
            Assert.True(show.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
            Assert.Same(export, Keyboard.FocusedElement);
            Assert.True(export.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
            Assert.Same(layers, Keyboard.FocusedElement);
        }
        finally { window.Close(); }
    });

    static MainWindow Show(OpenEditor editor, double width)
    {
        var window = new MainWindow(editor.Model)
        {
            Width = width,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        Sta.Pump();
        return window;
    }
}
