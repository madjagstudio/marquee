using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Marquee.Editor.Controls;
using Marquee.Editor.Properties;
using Marquee.Editor.Shell;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

/// The Properties panel for a value widget with a rule, in the real window: every section in Properties, Rules and
/// the value picker draws its chevron, pointing right while closed and down while open. When the snapshot variable is
/// set, the panel is saved closed, open, and with the picker's Advanced part closed and open, for a person to look at.
public class ChevronSnapshotTests
{
    /// Where the pictures go, when set: a folder outside the repository.
    const string SnapshotFolderVariable = "MARQUEE_EDITOR_SNAPSHOT_DIR";

    const string Layout = "canvas: { orientation: landscape }\nstyles: { hot: { color: '#FF0000' } }\n" +
        "widgets:\n  - { type: value, at: [0, 0], size: [200, 60], source: cpu.temp }\n";

    [Fact]
    public void Every_section_in_properties_rules_and_the_value_picker_shows_its_chevron() => Sta.Run(() =>
    {
        using var environment = new TestEnvironment();
        using var editor = new OpenEditor(environment, environment.AddTheme("mine", Layout));
        editor.Session.Select([OpenEditor.P("widgets[0]")]);
        var rules = editor.Model.Properties.RulesList!;
        rules.AddCommand.Execute(null);
        // A rule with its own custom style shows that style's sections in Rules; a named style shows none.
        var rule = rules.Rows[0];
        rule.SelectedStyle = rule.StyleOptions.Single(option => option.Name is null);
        var window = new MainWindow(editor.Model)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 1400, Height = 1400,
            ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            window.Show();
            Sta.Pump();
            var panel = (PropertiesView)((ContentControl)window.FindName("PropertiesPanel")).Content;

            AssertChevronsMatch(panel);
            Save(window, panel, "chevrons-closed");

            for (var pass = 0; pass < 10; pass++)
            {
                var closed = Sections(panel).Where(section => !section.IsExpanded).ToList();
                if (closed.Count == 0) break;
                foreach (var section in closed) section.IsExpanded = true;
                Sta.Pump();
            }

            var sections = Sections(panel).ToList();
            Assert.All(sections, section => Assert.True(section.IsExpanded));
            Assert.Contains(sections, section => Ancestors(section).OfType<RulesView>().Any());
            Assert.Contains(sections, section => Ancestors(section).OfType<ValuePickerControl>().Any());
            AssertChevronsMatch(panel);
            Save(window, panel, "chevrons-open");

            // The picker's Advanced part only shows in Advanced mode, so check its chevron there, closed and open.
            var picker = editor.Model.Properties.Row("source")!.Picker!;
            picker.Mode = ValuePickerMode.Advanced;
            Sta.Pump();
            // The source setting shows its picker twice: under "What it shows" and inside the Raw section.
            var advanced = Sections(panel)
                .Where(section => section.Name == "RawExpression" && ReferenceEquals(section.DataContext, picker)).ToList();
            Assert.Equal(2, advanced.Count);
            Assert.All(advanced, section => Assert.Contains(Ancestors(section), node => node is ValuePickerControl));
            foreach (var section in advanced) section.IsExpanded = false;
            Sta.Pump();
            Assert.All(advanced, section => Assert.False(section.IsExpanded));
            AssertChevronsMatch(panel);
            Save(window, panel, "chevrons-advanced-closed");
            foreach (var section in advanced) section.IsExpanded = true;
            Sta.Pump();
            Assert.All(advanced, section => Assert.True(section.IsExpanded));
            AssertChevronsMatch(panel);
            Save(window, panel, "chevrons-advanced-open");
        }
        finally { window.Close(); }
    });

    static void AssertChevronsMatch(PropertiesView panel)
    {
        var sections = Sections(panel).ToList();
        Assert.NotEmpty(sections);
        foreach (var section in sections)
        {
            var header = (ToggleButton)section.Template.FindName("Header", section);
            var arrow = (System.Windows.Shapes.Path)header.Template.FindName("Arrow", header);
            // Each view merges its own copy of the palette, so compare with the copy this section sees.
            Assert.Same(section.FindResource("ChevronArrow"), arrow.Style);
            Assert.True(arrow.IsVisible, $"The chevron on '{section.Header}' is not visible.");
            var angle = arrow.RenderTransform is RotateTransform rotate ? rotate.Angle : 0;
            Assert.Equal(section.IsExpanded ? 90 : 0, angle);
        }
    }

    /// The sections a user can see, in Properties and in the Rules and value picker views inside it.
    static IEnumerable<Expander> Sections(DependencyObject root) =>
        Descendants(root).OfType<Expander>().Where(section => section.IsVisible);

    /// Saves the panel as name-01.png, name-02.png and so on: a page per screenful of each scrolling area in it (the
    /// panel itself and lists such as the sensor groups), so every section header shows in some picture.
    static void Save(Window window, FrameworkElement panel, string name)
    {
        if (Environment.GetEnvironmentVariable(SnapshotFolderVariable) is not { Length: > 0 } folder) return;
        window.UpdateLayout();
        var page = 0;
        var scrollers = Descendants(panel).OfType<ScrollViewer>()
            .Where(scroll => scroll.IsVisible && scroll.ScrollableHeight > 0 && scroll.TemplatedParent is not TextBoxBase).ToList();
        if (scrollers.Count == 0) SavePage(window, panel, folder, $"{name}-{++page:00}.png");
        foreach (var scroll in scrollers)
        {
            scroll.BringIntoView();
            window.UpdateLayout();
            // Pages overlap a little, so a header cut by one page's edge shows whole on the next.
            for (var offset = 0.0; page < 60; offset += scroll.ViewportHeight * 0.85)
            {
                scroll.ScrollToVerticalOffset(offset);
                window.UpdateLayout();
                SavePage(window, panel, folder, $"{name}-{++page:00}.png");
                if (offset + scroll.ViewportHeight >= scroll.ExtentHeight) break;
            }
            scroll.ScrollToVerticalOffset(0);
            window.UpdateLayout();
        }
    }

    static void SavePage(Window window, FrameworkElement panel, string folder, string name)
    {
        var root = (FrameworkElement)window.Content;
        var picture = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(root);
        var origin = panel.TranslatePoint(new Point(), root);
        var area = new Int32Rect((int)origin.X, (int)origin.Y,
            Math.Min((int)panel.ActualWidth, picture.PixelWidth - (int)origin.X),
            Math.Min((int)panel.ActualHeight, picture.PixelHeight - (int)origin.Y));
        Directory.CreateDirectory(folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(picture, area)));
        using var file = File.Create(Path.Combine(folder, name));
        encoder.Save(file);
    }

    static IEnumerable<DependencyObject> Ancestors(DependencyObject node)
    {
        for (var parent = VisualTreeHelper.GetParent(node); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            yield return parent;
    }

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
