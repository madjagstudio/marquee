using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Marquee.Editor.Model;
using Marquee.Editor.Model.Values;
using Marquee.Editor.Properties;
using Marquee.Editor.Resources;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

public class NumericDisplayViewTests
{
    const string Layout = "canvas: { orientation: landscape }\nwidgets:\n"
        + "  - { type: value, at: [0, 0], size: [300, 60], source: gpu.clock, format: '{0:0} MHz' }\n";

    static void WithPanel(string layout, Action<OpenEditor, PropertiesView, PropertyRowViewModel> check)
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("numbers", layout));
        editor.Workspace.Values.TestValues.Pin("gpu.clock", TestPin.Of(2345));
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var view = new PropertiesView { DataContext = editor.Model.Properties };
        var window = new Window { Content = view, Width = 460, Height = 1000, Left = -10000, Top = -10000,
            ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        Sta.Pump();
        try { check(editor, view, editor.Model.Properties.Row("format")!); }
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

    static T Control<T>(PropertiesView view, string name) where T : FrameworkElement =>
        Walk(view).OfType<T>().Single(c => c.Name == name && !PropertiesView.GetRawLabels(c));

    static void Click(Button button)
    {
        Assert.True(button.IsEnabled);
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        Sta.Pump();
    }

    static void PressKey(TextBox box, Key key)
    {
        box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, key)
            { RoutedEvent = Keyboard.KeyDownEvent });
        Sta.Pump();
    }

    [Theory]
    [InlineData("{0:0}%", "{0:0.0}%")]
    [InlineData("{0:0} GHz", "{0:0.0} GHz")]
    public void Stock_suffix_spacing_survives_a_decimal_edit(string original, string expected) => Sta.Run(() =>
        WithPanel(Layout.Replace("{0:0} MHz", original), (editor, view, row) =>
        {
            Assert.False(row.IsCustomDisplayFormat);
            Control<ComboBox>(view, "DisplayDecimalsControl").SelectedValue = 1;
            Click(Control<Button>(view, "ApplyNumericDisplayControl"));
            Assert.Equal(expected, row.Text);
        }));

    [Theory]
    [InlineData("{0:0.00} MHz", "{0:0.##} MHz")]
    [InlineData("{0:0,.00} GHz", "{0:0,.##} GHz")]
    public void Default_decimals_can_be_selected_after_a_fixed_count(string original, string expected) => Sta.Run(() =>
        WithPanel(Layout.Replace("{0:0} MHz", original), (editor, view, row) =>
        {
            var combo = Control<ComboBox>(view, "DisplayDecimalsControl");
            Assert.Contains(combo.Items.Cast<DisplayDecimalOption>(), o => o.Label == Strings.DisplayDefaultDecimals);
            combo.SelectedValue = -1;
            Click(Control<Button>(view, "ApplyNumericDisplayControl"));
            Assert.Equal(expected, row.Text);
            Assert.Null(row.DisplayDecimals);
            Assert.Equal(-1, combo.SelectedValue);
        }));

    [Fact]
    public void Unrelated_document_edits_keep_staged_choices_but_selection_reloads_them() => Sta.Run(() =>
        WithPanel(Layout + "  - { type: value, at: [0, 60], size: [300, 60], source: gpu.clock, format: '{0:0} MHz' }\n", (editor, view, row) =>
        {
            Control<ComboBox>(view, "DisplayDecimalsControl").SelectedValue = 3;
            Control<ComboBox>(view, "DisplayScaleControl").SelectedValue = DisplayScale.DivideBy1000;
            Control<TextBox>(view, "DisplaySuffixControl").Text = "GHz";
            var changed = editor.Session.Document.Text.Replace("[0, 0]", "[10, 0]");
            editor.Session.Apply(new ReplaceDocument(changed, ExternalChangeWatcher.Label)); Sta.Pump();
            Assert.Same(row, editor.Model.Properties.Row("format"));
            Assert.Equal(3, row.DisplayDecimals);
            Assert.Equal("GHz", row.DisplaySuffix);
            Assert.Equal(DisplayScale.DivideBy1000, row.SelectedDisplayScale);
            Assert.True(Control<Button>(view, "ApplyNumericDisplayControl").IsEnabled);
            editor.Session.Undo(); Sta.Pump();
            Assert.Equal("GHz", row.DisplaySuffix);
            editor.Session.Select([OpenEditor.P("widgets[1]")]); Sta.Pump();
            row = editor.Model.Properties.Row("format")!;
            Assert.Equal(0, row.DisplayDecimals);
            Assert.Equal("MHz", row.DisplaySuffix);
            Assert.Equal(DisplayScale.None, row.SelectedDisplayScale);
        }));

    [Fact]
    public void Raw_number_row_has_the_shared_hint_and_hides_an_invalid_preview() => Sta.Run(() =>
        WithPanel(Layout, (editor, view, row) =>
        {
            var hint = Control<TextBlock>(view, "RawNumericFormatHint");
            Assert.Same(view.Resources["Hint"], hint.Style);
            Assert.Equal(row.Placeholder, hint.Text);
            var preview = Control<TextBlock>(view, "NumericFormatPreview");
            Assert.Equal(System.Windows.Visibility.Visible, preview.Visibility);
            Control<TextBox>(view, "RawNumericFormatControl").Text = "{0:"; Sta.Pump();
            Assert.Null(row.Preview);
            Assert.Equal(System.Windows.Visibility.Collapsed, preview.Visibility);
            Control<TextBox>(view, "RawNumericFormatControl").Text = "{0:0}%"; Sta.Pump();
            Assert.Equal(System.Windows.Visibility.Visible, preview.Visibility);
        }));

    [Fact]
    public void Real_controls_stage_one_format_write_and_follow_undo_redo_and_source_picker() => Sta.Run(() =>
        WithPanel(Layout, (editor, view, row) =>
        {
            var decimals = Control<ComboBox>(view, "DisplayDecimalsControl");
            var suffix = Control<TextBox>(view, "DisplaySuffixControl");
            var scale = Control<ComboBox>(view, "DisplayScaleControl");
            var apply = Control<Button>(view, "ApplyNumericDisplayControl");
            Assert.Equal(new[] { -1, 0, 1, 2, 3 }, decimals.Items.Cast<DisplayDecimalOption>().Select(o => o.Decimals));
            Assert.Equal(2, scale.Items.Count);
            Assert.False(apply.IsEnabled);
            Assert.Equal(Layout, editor.Session.Document.Text);
            Assert.Equal(0, editor.Session.History.Count);
            suffix.Text = "GHz";
            decimals.SelectedValue = 2;
            scale.SelectedValue = DisplayScale.DivideBy1000;
            Sta.Pump();
            Assert.Equal(Layout, editor.Session.Document.Text);
            editor.Workspace.Values.TestValues.Pin("gpu.clock", TestPin.Of(2400));
            Sta.Pump();
            Assert.Equal("GHz", suffix.Text);
            Assert.Equal(2, row.DisplayDecimals);
            editor.Workspace.Values.TestValues.Pin("gpu.clock", TestPin.Of(2345));
            Click(apply);
            Assert.Equal(Layout.Replace("{0:0} MHz", "{0:0,.00} GHz"), editor.Session.Document.Text);
            Assert.Equal(1, editor.Session.History.Count);
            Assert.Equal("2.35 GHz", row.Preview);
            Assert.False(apply.IsEnabled);
            editor.Session.Undo(); Sta.Pump();
            Assert.Equal(Layout, editor.Session.Document.Text);
            Assert.Equal(DisplayScale.None, row.SelectedDisplayScale);
            Assert.Equal("2345 MHz", row.Preview);
            editor.Session.Redo(); Sta.Pump();
            Assert.Equal(DisplayScale.DivideBy1000, row.SelectedDisplayScale);
            Assert.Equal("2.35 GHz", row.Preview);
            var picker = editor.Model.Properties.Row("source")!.Picker!;
            picker.SelectedKey = "cpu.temp";
            picker.Commit(); Sta.Pump();
            Assert.Equal(DisplayScale.DivideBy1000, row.SelectedDisplayScale);
            Assert.Contains("source: cpu.temp", editor.Session.Document.Text);
            Assert.Equal("{0:0,.00} GHz", row.Text);
            suffix.Text = "";
            Click(apply);
            Assert.Equal("{0:0,.00}", row.Text);
            Assert.Equal("", row.DisplaySuffix);
            Assert.True(editor.Workspace.Flush(), editor.Workspace.Autosaver!.State.Reason);
        }));

    [Theory]
    [InlineData("duration")]
    [InlineData("bytes")]
    [InlineData("time")]
    [InlineData("{0:N3} MHz")]
    [InlineData(null)]
    public void Opening_keeps_custom_helpers_and_absent_formats_until_explicit_apply(string? format) => Sta.Run(() =>
    {
        var original = format is null ? Layout.Replace(", format: '{0:0} MHz'", "") : Layout.Replace("{0:0} MHz", format);
        WithPanel(original, (editor, view, row) =>
        {
            Assert.Equal(original, editor.Session.Document.Text);
            Assert.Equal(0, editor.Session.History.Count);
            Assert.Equal(format is not null, row.IsCustomDisplayFormat);
            Assert.Equal(format is null ? (int?)null : 2, row.DisplayDecimals);
            var apply = Control<Button>(view, "ApplyNumericDisplayControl");
            Assert.Equal(format is null ? Strings.ApplyNumberSettings : Strings.UseNumberSettings, apply.Content);
            if (format is null)
            {
                Assert.False(apply.IsEnabled);
                Control<ComboBox>(view, "DisplayDecimalsControl").SelectedValue = 2;
            }
            else
            {
                Assert.Equal(format, Control<TextBox>(view, "RawNumericFormatControl").Text);
                Assert.Contains(Walk(view).OfType<TextBlock>(), b => b.Text == Strings.CustomDisplayFormatHelp && b.IsVisible);
            }
            Click(apply);
            Assert.Equal("{0:0.00}", row.Text);
            Assert.Equal(1, editor.Session.History.Count);
        });
    });

    [Fact]
    public void Raw_entry_validation_enter_focus_and_reset_keep_the_existing_behavior() => Sta.Run(() =>
        WithPanel(Layout, (editor, view, row) =>
        {
            var raw = Control<TextBox>(view, "RawNumericFormatControl");
            var apply = Control<Button>(view, "ApplyNumericDisplayControl");
            Control<TextBox>(view, "DisplaySuffixControl").Text = "GHz";
            raw.Text = "{0:";
            Sta.Pump();
            Assert.True(row.HasError);
            Assert.False(apply.IsEnabled);
            PressKey(raw, Key.Enter);
            Assert.Equal(Layout, editor.Session.Document.Text);
            raw.Text = "{0:0.000} kW";
            Assert.False(apply.IsEnabled);
            PressKey(raw, Key.Enter);
            Assert.Equal(3, row.DisplayDecimals);
            Assert.Equal("kW", row.DisplaySuffix);
            raw.Text = "{0:0,.0} GHz";
            raw.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, raw, apply)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Sta.Pump();
            Assert.Equal(DisplayScale.DivideBy1000, row.SelectedDisplayScale);
            Assert.Equal(1, row.DisplayDecimals);
            var reset = Walk(view).OfType<Button>().First(b => ReferenceEquals(b.Command, row.ResetCommand) && b.IsVisible);
            Click(reset);
            Assert.Null(row.DisplayDecimals);
            Assert.Equal(DisplayScale.None, row.SelectedDisplayScale);
            Assert.DoesNotContain("format:", editor.Session.Document.Text);
        }));

    [Fact]
    public void Raw_mode_and_multiple_values_keep_the_original_editor() => Sta.Run(() =>
        WithPanel(Layout + "  - { type: value, at: [0, 60], size: [300, 60], source: cpu.temp, format: '{0:0.00}' }\n",
            (editor, view, row) =>
        {
            var selector = new PropertyTemplateSelector();
            var container = new ContentControl();
            view.Content = container;
            PropertiesView.SetRawLabels(container, true);
            Assert.Same(view.Resources["RawTemplateRow"], selector.SelectTemplate(row, container));
            // Restore a full panel to exercise selection-driven template replacement.
            var replacement = new PropertiesView { DataContext = editor.Model.Properties };
            ((Window)Window.GetWindow(view)).Content = replacement;
            editor.Session.Select([OpenEditor.P("widgets[0]"), OpenEditor.P("widgets[1]")]); Sta.Pump();
            row = editor.Model.Properties.Row("format")!;
            Assert.False(row.SupportsNumericDisplay);
            Assert.True(row.IsMixed);
            Assert.DoesNotContain(Walk(replacement).OfType<ComboBox>(), c => c.Name == "DisplayDecimalsControl");
            Assert.Contains(Walk(replacement).OfType<TextBlock>(), b => b.Text == Strings.NumericDisplaySelectionHint && b.IsVisible);
        }));

    [Theory]
    [InlineData("&f '{0:0} MHz'")]
    [InlineData("*f")]
    public void Read_only_format_disables_apply(string format) => Sta.Run(() =>
    {
        var layout = Layout.Replace("widgets:\n", "styles: {}\nwidgets:\n")
            .Replace("format: '{0:0} MHz'", "format: &f '{0:0} MHz'")
            + "  - { type: value, at: [0, 60], size: [300, 60], source: gpu.clock, format: *f }\n";
        WithPanel(layout, (editor, view, row) =>
        {
            if (format == "*f")
            {
                editor.Session.Select([OpenEditor.P("widgets[1]")]); Sta.Pump();
                row = editor.Model.Properties.Row("format")!;
            }
            Assert.False(row.IsEditable);
            Assert.False(Control<Button>(view, "ApplyNumericDisplayControl").IsEnabled);
            Assert.False(Control<ComboBox>(view, "DisplayScaleControl").IsEnabled);
            Assert.False(Control<ComboBox>(view, "DisplayDecimalsControl").IsEnabled);
            Assert.False(Control<TextBox>(view, "DisplaySuffixControl").IsEnabled);
            Assert.True(Control<TextBox>(view, "RawNumericFormatControl").IsReadOnly);
            Assert.Equal(layout, editor.Session.Document.Text);
        });
    });

    [Fact]
    public void Expression_source_does_not_imply_display_scale() => Sta.Run(() =>
        WithPanel(Layout.Replace("gpu.clock", "(gpu.clock + 10) / 1000"), (editor, view, row) =>
        {
            Assert.Equal(DisplayScale.None, row.SelectedDisplayScale);
            Control<ComboBox>(view, "DisplayScaleControl").SelectedValue = DisplayScale.DivideBy1000;
            Click(Control<Button>(view, "ApplyNumericDisplayControl"));
            Assert.Contains("source: (gpu.clock + 10) / 1000", editor.Session.Document.Text);
        }));

    [Fact]
    public void External_reload_refreshes_staged_values_without_writing_them() => Sta.Run(() =>
        WithPanel(Layout, (editor, view, row) =>
        {
            Control<TextBox>(view, "DisplaySuffixControl").Text = "unsaved";
            var external = Layout.Replace("{0:0} MHz", "{0:0,.000} GHz");
            editor.Session.Apply(new ReplaceDocument(external, ExternalChangeWatcher.Label));
            Sta.Pump();
            Assert.Same(row, editor.Model.Properties.Row("format"));
            Assert.Equal(3, Control<ComboBox>(view, "DisplayDecimalsControl").SelectedValue);
            Assert.Equal("GHz", Control<TextBox>(view, "DisplaySuffixControl").Text);
            Assert.Equal(DisplayScale.DivideBy1000, row.SelectedDisplayScale);
            Assert.False(Control<Button>(view, "ApplyNumericDisplayControl").IsEnabled);
            Assert.Equal(external, editor.Session.Document.Text);
            Assert.Equal(1, editor.Session.History.Count);
        }));

    [Fact]
    public void Spans_are_not_converted_and_donut_formats_keep_the_raw_editor() => Sta.Run(() =>
        WithPanel(Layout, (editor, view, row) =>
        {
            editor.Model.Properties.SplitIntoSpansCommand.Execute(null); Sta.Pump();
            Assert.Null(editor.Model.Properties.Row("format"));
            Assert.DoesNotContain(Walk(view).OfType<ComboBox>(), c => c.Name == "DisplayDecimalsControl");
            var spans = editor.Session.Document.Text;
            Assert.Contains("spans:", spans);
            editor.Session.Apply(new ReplaceDocument(
                "canvas: { orientation: landscape }\nwidgets:\n"
                + "  - { type: donut, at: [0, 0], size: [100, 100], format: '{0:0}', slices: [{ source: cpu.load }, { source: 100 - cpu.load }] }\n",
                ExternalChangeWatcher.Label));
            Sta.Pump();
            row = editor.Model.Properties.Row("format")!;
            Assert.False(row.SupportsNumericDisplay);
            Assert.DoesNotContain(Walk(view).OfType<ComboBox>(), c => c.Name == "DisplayDecimalsControl");
            var container = new ContentControl();
            view.Content = container;
            Assert.Same(view.Resources["RawTemplateRow"], new PropertyTemplateSelector().SelectTemplate(row, container));
        }));

    [Fact]
    public void Tick_labels_keep_the_raw_editor() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("ticks",
            "canvas: { orientation: landscape }\nwidgets:\n"
            + "  - { type: gauge, at: [0, 0], size: [200, 200], source: gpu.clock, ticks: { labels: '{0:0}' } }\n"));
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var row = editor.Model.Properties.Row("ticks.labels")!;
        Assert.False(row.SupportsNumericDisplay);
        var container = new ContentControl();
        var view = new PropertiesView { Content = container };
        Assert.Same(view.Resources["RawTemplateRow"], new PropertyTemplateSelector().SelectTemplate(row, container));
    });
}
