using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Marquee.Editor.Controls;
using Marquee.Editor.Gradients;
using Marquee.Editor.Properties;
using Marquee.Editor.Resources;
using Marquee.Editor.Tests.TestSupport;
using BackgroundLibrary = Marquee.Editor.Model.BackgroundLibrary;
using Rectangle = System.Windows.Shapes.Rectangle;
using WpfCanvas = System.Windows.Controls.Canvas;

namespace Marquee.Editor.Tests;

public class ColorPickerTests
{
    [Fact]
    public void Fifty_percent_commits_alpha_last_once() => Sta.Run(() =>
        WithPicker("#FF0000", picker =>
        {
            var box = Named<TextBox>(picker, "OpacityBox");
            var commits = new List<string>();
            var previews = 0;
            picker.ColorCommitted += (_, e) => commits.Add(e.Hex);
            picker.ColorChanging += (_, _) => previews++;
            box.Text = "50";
            Blur(box, picker);
            Blur(box, picker);
            AssertDisplays(picker, "#FF000080", "50");
            Assert.Equal(["#FF000080"], commits);
            Assert.Equal(0, previews);
        }));

    [Theory]
    [InlineData("0", "#FF000000")]
    [InlineData("50", "#FF000080")]
    [InlineData("100", "#FF0000")]
    public void Enter_then_focus_loss_commits_once(string text, string expected) => Sta.Run(() =>
        WithPicker("#FF000040", picker =>
        {
            var box = Named<TextBox>(picker, "OpacityBox");
            var commits = new List<string>();
            var previews = 0;
            picker.ColorCommitted += (_, e) => commits.Add(e.Hex);
            picker.ColorChanging += (_, _) => previews++;
            Focus(box);
            box.Text = text;
            Press(box, Key.Enter);
            Focus(Named<TextBox>(picker, "HexBox"));
            Blur(box, picker);
            AssertDisplays(picker, expected, text);
            Assert.Equal([expected], commits);
            Assert.Equal(0, previews);
        }));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("50.5")]
    [InlineData("50,5")]
    [InlineData("NaN")]
    [InlineData("2147483648")]
    public void Invalid_input_restores_the_percentage_without_events(string text) => Sta.Run(() =>
        WithPicker("#FF00007F", picker =>
        {
            var box = Named<TextBox>(picker, "OpacityBox");
            picker.ColorCommitted += (_, _) => Assert.Fail("Invalid input committed a colour.");
            picker.ColorChanging += (_, _) => Assert.Fail("Invalid input previewed a colour.");
            Focus(box);
            box.Text = text;
            Press(box, Key.Enter);
            AssertDisplays(picker, "#FF00007F", "50");
            box.Text = text;
            Focus(Named<TextBox>(picker, "HexBox"));
            AssertDisplays(picker, "#FF00007F", "50");
        }));

    [Fact]
    public void Escape_cancels_without_events() => Sta.Run(() =>
        WithPicker("#FF000040", picker =>
        {
            var box = Named<TextBox>(picker, "OpacityBox");
            picker.ColorCommitted += (_, _) => Assert.Fail("Cancelled input committed.");
            picker.ColorChanging += (_, _) => Assert.Fail("Cancelled input previewed.");
            Focus(box);
            box.Text = "50";
            Press(box, Key.Escape);
            Focus(Named<TextBox>(picker, "HexBox"));
            AssertDisplays(picker, "#FF000040", "25");
        }));

    [Theory]
    [InlineData("#FF00007F", "50", "#FF000080")]
    [InlineData("#FF0000FE", "100", "#FF0000")]
    public void Only_an_intentional_edit_quantizes_the_existing_alpha(string original, string text, string expected) => Sta.Run(() =>
        WithPicker(original, picker =>
        {
            var box = Named<TextBox>(picker, "OpacityBox");
            var hex = Named<TextBox>(picker, "HexBox");
            var commits = new List<string>();
            picker.ColorCommitted += (_, e) => commits.Add(e.Hex);
            picker.ColorChanging += (_, _) => Assert.Fail("Numeric input previewed.");
            Focus(box);
            Press(box, Key.Enter);
            Focus(hex);
            AssertDisplays(picker, original, text);
            Assert.Empty(commits);

            Focus(box);
            box.Clear();
            box.Text = text;
            Focus(hex);
            AssertDisplays(picker, expected, text);
            Focus(box);
            AssertDisplays(picker, expected, text);
            Assert.Equal([expected], commits);
        }));

    [Fact]
    public void External_colours_and_hex_commits_update_opacity() => Sta.Run(() =>
        WithPicker("#FF0000", picker =>
        {
            var commits = new List<string>();
            picker.ColorCommitted += (_, e) => commits.Add(e.Hex);
            picker.ColorChanging += (_, _) => Assert.Fail("Hex or external colour previewed.");
            picker.Color = "#12345640";
            AssertDisplays(picker, "#12345640", "25");
            Assert.Empty(commits);
            var hex = Named<TextBox>(picker, "HexBox");
            Focus(hex);
            hex.Text = "#00FF0080";
            Assert.Equal("25", Named<TextBox>(picker, "OpacityBox").Text);
            Press(hex, Key.Enter);
            Focus(Named<TextBox>(picker, "OpacityBox"));
            AssertDisplays(picker, "#00FF0080", "50");
            hex.Text = "#0000FF00";
            Blur(hex, picker);
            Focus(hex);
            AssertDisplays(picker, "#0000FF00", "0");
            Assert.Equal(["#00FF0080", "#0000FF00"], commits);
        }));

    [Fact]
    public void Alpha_edit_preserves_rgb_and_remembered_hue_and_saturation() => Sta.Run(() =>
        WithPicker("#369", picker =>
        {
            var remembered = picker.Current;
            picker.Color = "#000000";
            var box = Named<TextBox>(picker, "OpacityBox");
            box.Text = "50";
            Blur(box, picker);
            Assert.Equal(remembered.H, picker.Current.H);
            Assert.Equal(remembered.S, picker.Current.S);
            AssertDisplays(picker, "#00000080", "50");
            picker.Color = "#336699";
            box.Text = "25";
            Blur(box, picker);
            AssertDisplays(picker, "#33669940", "25");
        }));

    [Fact]
    public void Opacity_uses_invariant_input_and_display() => Sta.Run(() =>
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            WithPicker("#FF0000", picker =>
            {
                var box = Named<TextBox>(picker, "OpacityBox");
                box.Text = "50";
                Blur(box, picker);
                AssertDisplays(picker, "#FF000080", "50");
            });
        }
        finally { CultureInfo.CurrentCulture = previous; }
    });

    [Fact]
    public void Complete_opacity_row_is_localized_fits_and_hides_for_rgb_pickers() => Sta.Run(() =>
        WithPicker("#FF0000", picker =>
        {
            var row = Named<Grid>(picker, "AlphaControls");
            var strip = Named<Grid>(picker, "AlphaStrip");
            var box = Named<TextBox>(picker, "OpacityBox");
            var label = Assert.Single(row.Children.OfType<TextBlock>(), t => Grid.GetColumn(t) == 1);
            var unit = Assert.Single(row.Children.OfType<TextBlock>(), t => Grid.GetColumn(t) == 3);
            Assert.Equal(Strings.ResourceManager.GetString("Opacity"), label.Text);
            Assert.Equal(label.Text, AutomationProperties.GetName(box));
            Assert.Equal(Strings.ResourceManager.GetString("OpacityTip"), box.ToolTip);
            Assert.Equal(Strings.PercentUnit, unit.Text);
            Assert.Equal(232, picker.ActualWidth);
            Assert.True(strip.ActualWidth >= 60);
            Assert.Equal(40, box.ActualWidth);
            foreach (FrameworkElement child in row.Children)
            {
                var bounds = child.TransformToAncestor(row).TransformBounds(new Rect(child.RenderSize));
                Assert.True(bounds.Left >= 0 && bounds.Right <= row.ActualWidth + 0.1);
                Assert.True(child.IsVisible);
            }

            picker.ShowAlpha = false;
            Sta.Pump();
            Assert.False(picker.ShowAlpha);
            Assert.Equal(Visibility.Collapsed, row.Visibility);
            Assert.Equal(Visibility.Collapsed, strip.Visibility);
            Assert.All(row.Children.Cast<UIElement>(), child => Assert.False(child.IsVisible));
            foreach (var name in new[] { "Square", "HueStrip", "HexBox", "Swatch" })
                Assert.True(Named<FrameworkElement>(picker, name).IsVisible);
            box.Text = "50";
            Blur(box, picker);
            Assert.Equal("#FF0000", picker.Color);
            var hex = Named<TextBox>(picker, "HexBox");
            hex.Text = "#336699";
            Press(hex, Key.Enter);
            Assert.Equal("#336699", picker.Color);

            picker.ShowAlpha = true;
            Sta.Pump();
            Assert.True(picker.ShowAlpha);
            Assert.Equal(Visibility.Visible, strip.Visibility);
            Assert.All(row.Children.Cast<UIElement>(), child => Assert.True(child.IsVisible));
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Strip_drag_previews_then_commits_and_recent_colour_updates_every_display(bool extraMove) => Sta.Run(() =>
        WithPicker("#FF000080", picker =>
        {
            var strip = Named<Grid>(picker, "AlphaStrip");
            var commits = new List<string>();
            var previews = new List<string>();
            picker.ColorCommitted += (_, e) => commits.Add(e.Hex);
            picker.ColorChanging += (_, e) =>
            {
                previews.Add(e.Hex);
                Assert.Empty(commits);
                AssertDisplays(picker, e.Hex, ColorText.OpacityPercent(picker.Current.ToColor()).ToString(CultureInfo.InvariantCulture));
            };
            Focus(Named<TextBox>(picker, "OpacityBox"));
            strip.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            // WPF can generate an extra move while synchronizing mouse capture. Exercise an additional
            // preview even on test desktops where native mouse capture is unavailable.
            if (extraMove)
                strip.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent });
            Assert.NotEmpty(previews);
            var beforeMove = previews.Count;
            strip.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent });
            Assert.Equal(beforeMove + 1, previews.Count);
            Assert.Empty(commits);
            AssertDisplays(picker, previews[^1], ColorText.OpacityPercent(picker.Current.ToColor()).ToString(CultureInfo.InvariantCulture));
            var dragPreviews = previews.Count;
            strip.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            var draggedColor = picker.Color;
            Assert.Equal([draggedColor], commits);

            RecentColors.Shared.Add("#12345640");
            Sta.Pump();
            var recent = Named<ItemsControl>(picker, "Recent");
            var button = Walk(recent).OfType<Button>().First();
            Focus(button);
            Assert.Equal([draggedColor], commits);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            AssertDisplays(picker, "#12345640", "25");
            Assert.Equal([draggedColor, "#12345640"], commits);
            Assert.Equal(dragPreviews, previews.Count);
        }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shader_colour_popup_hides_all_alpha_controls_and_keeps_rgb_editing(bool closePopup) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("shader-opacity"));
        BackgroundLibrary.Use(editor.Session, Path.Combine(BackgroundGalleryTests.Folder(), "aurora.sksl"), null);
        var panel = editor.Model.Properties.Shader!;
        var view = new ShaderControlsView { DataContext = panel };
        WithWindow(view, () =>
        {
            Walk(view).OfType<Button>().Single(b => b.Name == "ColourSwatch").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Sta.Pump();
            var picker = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Where(source => source.RootVisual is not null).SelectMany(source => Walk(source.RootVisual))
                .OfType<ColorPicker>().Single(p => p.IsVisible);
            Assert.False(Named<Grid>(picker, "AlphaControls").IsVisible);
            Assert.False(Named<Grid>(picker, "AlphaStrip").IsVisible);
            Assert.False(Named<TextBox>(picker, "OpacityBox").IsVisible);
            Assert.All(Named<Grid>(picker, "AlphaControls").Children.Cast<UIElement>(), child => Assert.False(child.IsVisible));
            var hex = Named<TextBox>(picker, "HexBox");
            Assert.True(hex.IsVisible);
            hex.Text = "#FF0000";
            if (closePopup)
            {
                var popup = Assert.IsAssignableFrom<Popup>(LogicalTreeHelper.GetParent(LogicalTreeHelper.GetParent(picker)));
                popup.IsOpen = false;
            }
            Blur(hex, picker);
            Assert.Equal(new[] { "1", "0", "0" }, panel.Uniforms.Single(row => row.Name == "tint").Components.Select(c => c.Text));
        });
    });

    [Fact]
    public void Properties_opacity_input_is_one_undoable_document_change() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = PropertiesPanelTests.Open(environment);
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var row = editor.Model.Properties.Row("style.color")!;
        var before = editor.Session.Document.Text;
        WithPicker(row.Text, picker =>
        {
            picker.ColorChanging += (_, e) => row.PreviewColor(e.Hex);
            picker.ColorCommitted += (_, e) => row.CommitColor(e.Hex);
            var box = Named<TextBox>(picker, "OpacityBox");
            Focus(box);
            box.Text = "50";
            Press(box, Key.Enter);
            Focus(Named<TextBox>(picker, "HexBox"));
            Assert.Contains("color: \"#FF000080\"", editor.Session.Document.Text);
            Assert.Equal(1, editor.Session.History.Count);
            Assert.True(editor.Session.Undo());
            Assert.Equal(before, editor.Session.Document.Text);
        });
    });

    [Fact]
    public void Gradient_stop_opacity_input_is_one_undoable_document_change() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = PropertiesPanelTests.Open(environment);
        editor.Session.Select([OpenEditor.P("widgets[3]")]);
        var row = editor.Model.Properties.Row("style.fill")!;
        row.IsGradientOpen = true;
        var gradient = row.Gradient!;
        gradient.Selected = 1;
        var view = new GradientEditor { DataContext = gradient };
        var picker = Named<ColorPicker>(view, "StopColor");
        var before = editor.Session.Document.Text;
        WithWindow(view, () =>
        {
            var box = Named<TextBox>(picker, "OpacityBox");
            Focus(box);
            box.Text = "50";
            Press(box, Key.Enter);
            Focus(Named<TextBox>(picker, "HexBox"));
            Assert.Contains("linear: [\"#000000\", \"#80808080\", \"#FFFFFF\"]", editor.Session.Document.Text);
            Assert.Equal(1, editor.Session.History.Count);
            Assert.True(editor.Session.Undo());
            Assert.Equal(before, editor.Session.Document.Text);
        });
    });

    [Theory]
    [InlineData("AlphaStrip", "OpacityBox")]
    [InlineData("HueStrip", "OpacityBox")]
    [InlineData("Square", "OpacityBox")]
    [InlineData("AlphaStrip", "HexBox")]
    [InlineData("HueStrip", "HexBox")]
    [InlineData("Square", "HexBox")]
    public void Drag_discards_pending_text_before_preview_and_later_focus_loss(string areaName, string boxName) => Sta.Run(() =>
        WithPicker("#FF0000", picker =>
        {
            var box = Named<TextBox>(picker, boxName);
            Focus(box);
            box.Text = boxName == "OpacityBox" ? "30" : "#00FF004D";
            var commits = new List<string>();
            picker.ColorCommitted += (_, e) => commits.Add(e.Hex);
            var area = Named<Grid>(picker, areaName);
            area.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            // Supply a deterministic position without moving the desktop cursor.
            typeof(ColorPicker).GetMethod("Pick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(picker, [area, new Point(area.ActualWidth * 0.8, area.ActualHeight * 0.2)]);
            area.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            var dragged = picker.Color;
            var percent = areaName == "AlphaStrip" ? "80" : "100";
            if (areaName == "AlphaStrip") Assert.Equal("#FF0000CC", dragged);
            Focus(Named<TextBox>(picker, boxName == "OpacityBox" ? "HexBox" : "OpacityBox"));
            Blur(box, picker);
            Assert.Equal([dragged], commits);
            AssertDisplays(picker, dragged, percent);
        }));

    [Theory]
    [InlineData("OpacityBox", "30")]
    [InlineData("HexBox", "#00FF004D")]
    public void Recent_mouse_click_discards_pending_text_before_button_focus(string boxName, string text) => Sta.Run(() =>
        WithPicker("#FF0000", picker =>
        {
            RecentColors.Shared.Add("#12345640");
            Sta.Pump();
            var button = Walk(Named<ItemsControl>(picker, "Recent")).OfType<Button>().First();
            var box = Named<TextBox>(picker, boxName);
            var commits = new List<string>();
            picker.ColorCommitted += (_, e) => commits.Add(e.Hex);
            Focus(box);
            box.Text = text;
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            button.Focus();
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Blur(box, picker);
            Assert.Equal(["#12345640"], commits);
            AssertDisplays(picker, "#12345640", "25");
        }));

    [Theory]
    [InlineData("OpacityBox", "30", "#FF00004D")]
    [InlineData("HexBox", "#00FF004D", "#00FF004D")]
    public void Cancelled_recent_press_preserves_text_for_later_commit(string boxName, string text, string expected) => Sta.Run(() =>
        WithPicker("#FF0000", picker =>
        {
            RecentColors.Shared.Add("#12345640");
            Sta.Pump();
            var button = Walk(Named<ItemsControl>(picker, "Recent")).OfType<Button>().First();
            var box = Named<TextBox>(picker, boxName);
            var commits = new List<string>();
            picker.ColorCommitted += (_, e) => commits.Add(e.Hex);
            Focus(box);
            box.Text = text;
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            button.Focus();
            button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
                { RoutedEvent = Mouse.LostMouseCaptureEvent });
            Assert.Equal(text, box.Text);
            Assert.True(box.IsKeyboardFocused);
            Assert.Empty(commits);
            Focus(Named<TextBox>(picker, boxName == "OpacityBox" ? "HexBox" : "OpacityBox"));
            Assert.Equal([expected], commits);
        }));

    [Theory]
    [InlineData("OpacityBox", "30", false)]
    [InlineData("HexBox", "#00FF004D", false)]
    [InlineData("OpacityBox", "30", true)]
    [InlineData("HexBox", "#00FF004D", true)]
    public void Replacement_colour_or_target_discards_pending_text(string boxName, string text, bool sameColour) => Sta.Run(() =>
        WithPicker("#FF0000", picker =>
        {
            var box = Named<TextBox>(picker, boxName);
            Focus(box);
            box.Text = text;
            picker.ColorCommitted += (_, _) => Assert.Fail("The old edit committed after the target changed.");
            if (sameColour) picker.DataContext = new object();
            else picker.Color = "#12345640";
            Focus(Named<TextBox>(picker, boxName == "OpacityBox" ? "HexBox" : "OpacityBox"));
            Blur(box, picker);
            AssertDisplays(picker, sameColour ? "#FF0000" : "#12345640", sameColour ? "100" : "25");
        }));

    [Theory]
    [InlineData("OpacityBox", "30")]
    [InlineData("HexBox", "#00FF004D")]
    public void Popup_close_applies_pending_text_once_before_late_focus_loss_and_reopen(string boxName, string text) => Sta.Run(() =>
    {
        var picker = new ColorPicker { Color = "#FF0000" };
        var popup = new ColorPickerPopup { Child = picker, StaysOpen = true };
        WithWindow(new Grid(), () =>
        {
            popup.IsOpen = true;
            Sta.Pump();
            var box = Named<TextBox>(picker, boxName);
            Focus(box);
            box.Text = text;
            var commits = new List<string>();
            picker.ColorCommitted += (_, e) =>
            {
                Assert.True(popup.IsOpen);
                commits.Add(e.Hex);
            };
            popup.IsOpen = false;
            Blur(box, picker);
            popup.IsOpen = true;
            Sta.Pump();
            Blur(box, picker);
            var expected = boxName == "OpacityBox" ? "#FF00004D" : text;
            Assert.Equal([expected], commits);
            AssertDisplays(picker, expected, "30");
            popup.IsOpen = false;
        });
    });

    [Theory]
    [InlineData("OpacityBox", "30", false)]
    [InlineData("HexBox", "#00FF004D", false)]
    [InlineData("OpacityBox", "30", true)]
    [InlineData("HexBox", "#00FF004D", true)]
    public void Closing_or_changing_selection_applies_text_once_to_the_original_property(string boxName, string text, bool selectFirst) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = PropertiesPanelTests.Open(environment);
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var row = editor.Model.Properties.Row("style.color")!;
        var view = new PropertiesView { DataContext = editor.Model.Properties };
        WithWindow(view, () =>
        {
            var toggle = Walk(view).OfType<ToggleButton>().First(b => b.Name == "SwatchButton" && ReferenceEquals(b.DataContext, row));
            toggle.IsChecked = true;
            Sta.Pump();
            var popup = Walk(view).OfType<Popup>().Single(p => p.IsOpen);
            var picker = Walk(popup.Child).OfType<ColorPicker>().Single();
            var box = Named<TextBox>(picker, boxName);
            Focus(box);
            box.Text = text;
            var before = editor.Session.Document.Text;
            if (selectFirst) editor.Session.Select([OpenEditor.P("widgets[1]")]);
            popup.IsOpen = false;
            if (!selectFirst) editor.Session.Select([OpenEditor.P("widgets[1]")]);
            Blur(box, view);
            Sta.Pump();
            var expected = boxName == "OpacityBox" ? "#FF00004D" : text;
            Assert.Equal(before.Replace("#FF0000", expected), editor.Session.Document.Text);
            Assert.Equal(1, editor.Session.History.Count);
            Assert.True(editor.Session.Undo());
            Assert.Equal(before, editor.Session.Document.Text);
        });
    });

    [Theory]
    [InlineData("OpacityBox", "30", false)]
    [InlineData("HexBox", "#00FF004D", false)]
    [InlineData("OpacityBox", "30", true)]
    [InlineData("HexBox", "#00FF004D", true)]
    public void Deleting_the_original_property_target_does_not_apply_text_to_its_replacement(string boxName, string text, bool pumpFirst) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = PropertiesPanelTests.Open(environment);
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var row = editor.Model.Properties.Row("style.color")!;
        var view = new PropertiesView { DataContext = editor.Model.Properties };
        WithWindow(view, () =>
        {
            var toggle = Walk(view).OfType<ToggleButton>().First(b => b.Name == "SwatchButton" && ReferenceEquals(b.DataContext, row));
            toggle.IsChecked = true;
            Sta.Pump();
            var popup = Walk(view).OfType<Popup>().Single(p => p.IsOpen);
            var picker = Walk(popup.Child).OfType<ColorPicker>().Single();
            var box = Named<TextBox>(picker, boxName);
            Focus(box);
            box.Text = text;
            editor.Session.Apply(new Marquee.Editor.Model.DeleteWidgets([OpenEditor.P("widgets[0]")]));
            var afterDelete = editor.Session.Document.Text;
            if (pumpFirst) Sta.Pump();
            popup.IsOpen = false;
            Blur(box, view);
            Assert.Equal(afterDelete, editor.Session.Document.Text);
            Assert.Equal(1, editor.Session.History.Count);
        });
    });

    [Theory]
    [InlineData("OpacityBox", "30", false)]
    [InlineData("HexBox", "#00FF004D", false)]
    [InlineData("OpacityBox", "30", true)]
    [InlineData("HexBox", "#00FF004D", true)]
    public void Changing_gradient_stops_applies_to_the_original_stop_and_removal_cannot_retarget_text(string boxName, string text, bool removeSelected) => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = PropertiesPanelTests.Open(environment);
        editor.Session.Select([OpenEditor.P("widgets[3]")]);
        var row = editor.Model.Properties.Row("style.fill")!;
        row.IsGradientOpen = true;
        var gradient = row.Gradient!;
        gradient.SetColor(1, "#000000", final: true);
        gradient.SetColor(2, "#000000", final: true);
        gradient.Selected = removeSelected ? 2 : 0;
        var view = new GradientEditor { DataContext = gradient };
        var picker = Named<ColorPicker>(view, "StopColor");
        WithWindow(view, () =>
        {
            var box = Named<TextBox>(picker, boxName);
            Focus(box);
            box.Text = text;
            var originalHistory = editor.Session.History.Count;
            var commits = new List<(int Stop, string Hex)>();
            picker.ColorCommitted += (_, e) => commits.Add((gradient.Selected, e.Hex));
            if (removeSelected) Assert.True(gradient.RemoveSelected());
            else
            {
                gradient.Selected = 1;
                Assert.Equal(new[] { boxName == "OpacityBox" ? "#0000004D" : text, "#000000", "#000000" }, gradient.Gradient.Colors);
                Assert.Equal(originalHistory + 1, editor.Session.History.Count);
            }
            Assert.Equal([(removeSelected ? 2 : 0, boxName == "OpacityBox" ? "#0000004D" : text)], commits);
            var before = editor.Session.Document.Text;
            var history = editor.Session.History.Count;
            Blur(box, view);
            Assert.Equal(before, editor.Session.Document.Text);
            Assert.Equal(history, editor.Session.History.Count);
        });
    });

    static T Named<T>(FrameworkElement owner, string name) where T : class => Assert.IsAssignableFrom<T>(owner.FindName(name));

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Walk(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    static void AssertDisplays(ColorPicker picker, string hex, string percent)
    {
        Assert.Equal(hex, picker.Color);
        Assert.Equal(hex, Named<TextBox>(picker, "HexBox").Text);
        Assert.Equal(percent, Named<TextBox>(picker, "OpacityBox").Text);
        Assert.True(ColorText.TryParse(hex, out var color));
        Assert.Equal(color, Assert.IsType<SolidColorBrush>(Named<Rectangle>(picker, "Swatch").Fill).Color);
        Assert.Equal(picker.Current.A * Named<Grid>(picker, "AlphaStrip").ActualWidth - 3,
            WpfCanvas.GetLeft(Named<Rectangle>(picker, "AlphaThumb")), 6);
    }

    static void Focus(UIElement element)
    {
        element.Focus();
        Sta.Pump();
        Assert.True(element.IsKeyboardFocused);
    }

    static void Press(UIElement element, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(element), 0, key)
            { RoutedEvent = Keyboard.KeyDownEvent };
        element.RaiseEvent(e);
        Assert.True(e.Handled);
    }

    static void Blur(TextBox box, IInputElement next) => box.RaiseEvent(new KeyboardFocusChangedEventArgs(
        Keyboard.PrimaryDevice, 0, box, next) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });

    static void WithPicker(string color, Action<ColorPicker> test)
    {
        var picker = new ColorPicker { Color = color };
        WithWindow(picker, () => test(picker));
    }

    static void WithWindow(FrameworkElement content, Action test)
    {
        var window = new Window
        {
            Content = content, Width = 350, Height = 650,
            Left = -10000, Top = -10000, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        try
        {
            window.Show();
            Sta.Pump();
            test();
        }
        finally { window.Close(); Sta.Pump(); }
    }
}
