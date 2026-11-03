using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Marquee.Core.Themes;
using Marquee.Editor.Controls;
using Marquee.Editor.Model;
using Marquee.Editor.Model.Values;
using Marquee.Editor.Properties;
using Marquee.Editor.Session;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class GraphScaleViewTests
{
    const string Layout = "canvas: { orientation: landscape }\nstyles: { caption: { size: 18, color: '#ffffff' } }\nwidgets:\n"
        + "  - { type: graph, at: [0, 0], size: [300, 120], source: cpu.load, min: 0, max: 100 }\n";

    static void WithPanel(string layout, Action<OpenEditor, PropertiesView> check, bool readOnly = false)
    {
        using var environment = new TestEnvironment();
        environment.Dialogs.CopyAnswer = CopyChoice.ViewOnly;
        using var editor = new OpenEditor(environment, environment.AddTheme("scale", layout, installed: readOnly));
        Assert.Null(editor.Session.LoadError);
        editor.Workspace.Values.TestValues.Pin("cpu.load", TestPin.Of(50));
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var view = new PropertiesView { DataContext = editor.Model.Properties };
        var window = new Window { Content = view, Width = 520, Height = 1000, Left = -10000, Top = -10000,
            ShowActivated = false, ShowInTaskbar = false };
        window.Show(); Sta.Pump();
        try { check(editor, view); }
        finally { window.Close(); }
    }

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Walk(child)) yield return inner;
        }
    }
    static CheckBox Toggle(PropertiesView view) => Assert.IsType<CheckBox>(view.FindName("ShowScaleControl"));
    static T RowControl<T>(PropertiesView view, string row) where T : FrameworkElement =>
        Walk(view).OfType<T>().First(c => c.IsVisible && !PropertiesView.GetRawLabels(c)
            && c.DataContext is PropertyRowViewModel model && model.Name == row);
    static void Click(CheckBox checkbox)
    {
        Assert.True(checkbox.IsEnabled);
        ((IToggleProvider)new CheckBoxAutomationPeer(checkbox).GetPattern(PatternInterface.Toggle)).Toggle();
        Sta.Pump();
    }
    static void Enter(TextBox box, string value)
    {
        box.Text = value;
        box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, Key.Enter)
            { RoutedEvent = Keyboard.KeyDownEvent });
        Sta.Pump();
    }
    static void Expand(PropertiesView view)
    {
        var section = Walk(view).OfType<Expander>().Single(e => Equals(e.Header, "Scale and gridlines"));
        section.IsExpanded = true; Sta.Pump();
        RowControl<Expander>(view, "scale").IsExpanded = true; Sta.Pump();
        RowControl<Expander>(view, "scale.label_style").IsExpanded = true; Sta.Pump();
    }
    static GraphWidget Graph(OpenEditor editor) => Assert.IsType<GraphWidget>(editor.Session.Theme!.Spec.Widgets[0]);
    static byte[] Frame(OpenEditor editor)
    {
        using var image = editor.Session.RenderFrame(TimeSpan.Zero)!;
        using var png = image.Encode();
        return png.ToArray();
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(", scale: {}", true)]
    [InlineData(", scale: { enabled: false }", false)]
    public void Initial_selection_and_expansion_show_effective_state_without_writing(string suffix, bool enabled) => Sta.Run(() =>
        WithPanel(Layout.Replace("max: 100", "max: 100" + suffix), (editor, view) =>
        {
            var before = editor.Session.Document.Text;
            Assert.Equal("Show scale", Toggle(view).Content);
            Assert.Equal((bool?)enabled, Toggle(view).IsChecked);
            Assert.True(Toggle(view).IsVisible);
            Expand(view);
            Assert.Contains("replace the grid", editor.Model.Properties.Row("scale")!.Help);
            Assert.Null(editor.Model.Properties.Row("scale.enabled"));
            Assert.True(RowControl<TextBox>(view, "format").IsVisible);
            Assert.Equal(before, editor.Session.Document.Text);
            Assert.False(editor.Session.CanUndo);
        }));

    [Fact]
    public void Real_controls_edit_scale_and_preview_with_toggle_and_undo_redo() => Sta.Run(() =>
        WithPanel(Layout, (editor, view) =>
        {
            var originalFrame = Frame(editor);
            Click(Toggle(view));
            Assert.True(Graph(editor).Scale!.Enabled);
            Assert.False(originalFrame.SequenceEqual(Frame(editor)));
            Assert.Equal(1, editor.Session.History.Count);
            editor.Session.Undo(); Sta.Pump();
            Assert.False(Toggle(view).IsChecked);
            Assert.Equal(Layout, editor.Session.Document.Text);
            editor.Session.Redo(); Sta.Pump();
            Assert.True(Toggle(view).IsChecked);
            Expand(view);
            Enter(RowControl<TextBox>(view, "scale.gridlines"), "5");
            Assert.Equal(5, Graph(editor).Scale!.Gridlines);
            var swatch = RowControl<ToggleButton>(view, "scale.color");
            swatch.IsChecked = true; Sta.Pump();
            var popup = Walk(view).OfType<ColorPickerPopup>().Single(p => p.IsOpen);
            var picker = Walk(popup.Child).OfType<ColorPicker>().Single();
            Enter((TextBox)picker.FindName("HexBox"), "#12345680");
            popup.IsOpen = false; Sta.Pump();
            Assert.Equal((byte)128, Graph(editor).Scale!.Color.Alpha);
            Assert.Equal((byte)0x12, Graph(editor).Scale!.Color.Red);
            RowControl<ComboBox>(view, "scale.label_style").SelectedItem = "caption"; Sta.Pump();
            Enter(RowControl<TextBox>(view, "scale.label_style.size"), "24");
            Assert.Equal(24, Graph(editor).Scale!.LabelStyle.Size);
            Assert.Contains("extends: caption", editor.Session.Document.Text);
            Enter(RowControl<TextBox>(view, "format"), "{0:0}%");
            Assert.Equal("{0:0}%", Graph(editor).Format);
            Click(RowControl<CheckBox>(view, "scale.labels"));
            Assert.False(Graph(editor).Scale!.Labels);
            Enter(RowControl<TextBox>(view, "scale.gridlines"), "0");
            Assert.Equal(0, Graph(editor).Scale!.Gridlines);
            var settings = Graph(editor).Scale!;
            Click(Toggle(view));
            Assert.Equal(settings with { Enabled = false }, Graph(editor).Scale);
            Enter(RowControl<TextBox>(view, "scale.gridlines"), "2");
            Assert.False(Toggle(view).IsChecked);
            Click(Toggle(view));
            Assert.Equal(settings with { Gridlines = 2 }, Graph(editor).Scale);
            Assert.Null(editor.Session.LoadError);
            Assert.True(editor.Workspace.Flush(), editor.Workspace.Autosaver!.State.Reason);
        }));

    [Fact]
    public void Editing_absent_scale_refreshes_toggle_and_reset_removes_it() => Sta.Run(() =>
        WithPanel(Layout, (editor, view) =>
        {
            Expand(view);
            Enter(RowControl<TextBox>(view, "scale.gridlines"), "0");
            Assert.True(Toggle(view).IsChecked);
            Assert.True(Graph(editor).Scale!.Labels); // label-only is supported
            var reset = Walk(view).OfType<Button>().First(b => b.IsVisible
                && b.Command == editor.Model.Properties.Row("scale")!.ResetCommand);
            ((IInvokeProvider)new ButtonAutomationPeer(reset).GetPattern(PatternInterface.Invoke)).Invoke(); Sta.Pump();
            Assert.False(Toggle(view).IsChecked);
            Assert.Null(Graph(editor).Scale);
            editor.Session.Undo(); Sta.Pump();
            Assert.True(Toggle(view).IsChecked);
            editor.Session.Apply(new ReplaceDocument(Layout.Replace("max: 100", "max: 100, scale: { enabled: false }"), ExternalChangeWatcher.Label));
            Sta.Pump();
            Assert.False(Toggle(view).IsChecked);
            Assert.Equal(2, editor.Session.History.Count);
        }));

    [Fact]
    public void Mixed_selection_click_is_one_step_and_non_graph_selection_hides_toggle() => Sta.Run(() =>
        WithPanel(Layout + "  - { type: graph, at: [0, 120], size: [300, 120], source: cpu.load, scale: {} }\n"
            + "  - { type: text, at: [0, 240], size: [300, 40], text: hello }\n", (editor, view) =>
        {
            var before = editor.Session.Document.Text;
            editor.Session.Select([OpenEditor.P("widgets[0]"), OpenEditor.P("widgets[1]")]); Sta.Pump();
            Assert.Null(Toggle(view).IsChecked);
            // WPF resolves an indeterminate checkbox to off on the first click.
            Click(Toggle(view));
            Assert.False(Toggle(view).IsChecked);
            Assert.All(editor.Session.Theme!.Spec.Widgets.OfType<GraphWidget>(), graph => Assert.False(graph.Scale?.Enabled ?? false));
            Assert.Equal(1, editor.Session.History.Count);
            editor.Session.Undo(); Sta.Pump();
            Assert.Null(Toggle(view).IsChecked);
            Assert.Equal(before, editor.Session.Document.Text);
            editor.Session.Redo(); Sta.Pump();
            Assert.False(Toggle(view).IsChecked);
            Assert.All(editor.Session.Theme!.Spec.Widgets.OfType<GraphWidget>(), graph => Assert.False(graph.Scale?.Enabled ?? false));
            editor.Session.Select([OpenEditor.P("widgets[0]"), OpenEditor.P("widgets[2]")]); Sta.Pump();
            Assert.False(Toggle(view).IsVisible);
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_only_workspace_or_anchored_scale_disables_all_writes(bool workspace) => Sta.Run(() =>
        WithPanel(workspace ? Layout : Layout.Replace("max: 100", "max: 100, scale: &scale { enabled: false }"), (editor, view) =>
        {
            var before = editor.Session.Document.Text;
            Assert.False(Toggle(view).IsEnabled);
            Expand(view);
            Assert.True(RowControl<TextBox>(view, "scale.gridlines").IsReadOnly);
            Assert.False(RowControl<ToggleButton>(view, "scale.color").IsEnabled);
            Assert.True(RowControl<TextBox>(view, "scale.label_style.size").IsReadOnly);
            Assert.Equal(before, editor.Session.Document.Text);
            Assert.False(editor.Session.CanUndo);
        }, readOnly: workspace));

    [Fact]
    public void Existing_graph_fixture_renders_scale_without_live_hardware() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = PropertiesPanelTests.Open(environment);
        editor.Workspace.Values.TestValues.Pin("cpu.load", TestPin.Of(50));
        editor.Session.Select([OpenEditor.P("widgets[2]")]);
        var before = Frame(editor);
        editor.Session.Apply(editor.Model.Properties.Model!.SetGraphScaleEnabled(true));
        Assert.False(before.SequenceEqual(Frame(editor)));
    });
}
