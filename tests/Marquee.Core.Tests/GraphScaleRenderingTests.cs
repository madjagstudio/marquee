using System.Text;
using Marquee.Core.Sensors;
using Marquee.Core.Tests.TestSupport;
using SkiaSharp;

namespace Marquee.Core.Tests;

public class GraphScaleRenderingTests
{
    const string Landscape = "canvas: { orientation: landscape }\n";

    // No font override: ThemeAssets uses the bundled font, independent of installed fonts.
    static SKImage Render(SensorStore store, string widgets) => Frames.Render(Landscape + "widgets:\n" + widgets, store.Snapshot());

    /// A store with each key's samples written in order, oldest first.
    static SensorStore History(params (string Key, double[] Values)[] series)
    {
        var store = TestSensors.Store();
        foreach (var (key, values) in series)
            foreach (var value in values)
                store.Set(key, value);
        return store;
    }

    static bool HasInk(SKImage image, int left, int top, int width, int height)
    {
        using var bitmap = SKBitmap.FromImage(image);
        for (var y = top; y < top + height; y++)
            for (var x = left; x < left + width; x++)
                if (bitmap.GetPixel(x, y) != SKColors.Black) return true;
        return false;
    }

    [Fact]
    public void Fixed_scales_show_percent_and_degree_endpoints()
    {
        using var frame = Render(History(("cpu.load", [25, 75])), """
              - type: graph
                at: [20, 20]
                size: [300, 120]
                source: cpu.load
                min: 0
                max: 100
                format: "{0:0}%"
                scale: {}
              - type: graph
                at: [350, 20]
                size: [300, 120]
                source: cpu.load
                min: 0
                max: 90
                format: "{0:0}°"
                scale: {}
            """);
        foreach (var x in new[] { 24, 354 })
        {
            Assert.True(HasInk(frame, x, 24, 40, 16));
            Assert.True(HasInk(frame, x, 120, 40, 16));
        }
        Snapshots.Match(frame, "graph-scale-fixed");
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(-20, false)]
    [InlineData(20, true)]
    [InlineData(-20, true)]
    public void Spaced_endpoint_ink_stays_inside_the_four_pixel_inset(int spacing, bool decorated)
    {
        using var frame = Render(TestSensors.Store(), $$"""
              - type: graph
                at: [20, 20]
                size: [100, 80]
                source: cpu.load
                min: 0
                max: 100
                scale: { gridlines: 0, label_style: { size: 100, letter_spacing: {{spacing}}, underline: {{decorated.ToString().ToLowerInvariant()}}, strike: {{decorated.ToString().ToLowerInvariant()}} } }
            """);
        Assert.True(HasInk(frame, 24, 24, 92, 30));
        Assert.True(HasInk(frame, 24, 66, 92, 30));
        using var pixels = SKBitmap.FromImage(frame);
        for (var y = 0; y < frame.Height; y++)
            for (var x = 0; x < frame.Width; x++)
                if (pixels.GetPixel(x, y) != SKColors.Black)
                {
                    Assert.InRange(x, 24, 115);
                    Assert.InRange(y, 24, 95);
                }
    }

    [Theory]
    [InlineData("bytes", 1024, "1.0 KB")]
    [InlineData("duration", 3600, "1h 0m")]
    public void Helper_formats_draw_the_expected_endpoint_text(string format, int min, string label)
    {
        string Graph(string valueFormat) => $$"""
              - type: graph
                at: [20, 20]
                size: [300, 120]
                source: cpu.load
                min: {{min}}
                max: {{min + 0.1}}
                format: '{{valueFormat}}'
                scale: { gridlines: 0 }
            """;
        using var actual = Render(TestSensors.Store(), Graph(format));
        using var expected = Render(TestSensors.Store(), Graph("{0:\"" + label + "\"}"));
        // A composite format can emit literal text while still consuming the endpoint value.
        Assert.True(HasInk(actual, 24, 24, 100, 16));
        EqualPixels(expected, actual);
    }

    [Theory]
    [InlineData(0, 420)]
    [InlineData(1, 420)]
    [InlineData(20, 420)]
    [InlineData(3, 120)]
    public void Grid_has_exactly_the_requested_interior_rows_and_alpha(int count, int height)
    {
        using var frame = Render(TestSensors.Store(), $$"""
              - type: graph
                at: [20, 20]
                size: [300, {{height}}]
                source: cpu.load
                min: 0
                max: 100
                scale: { labels: false, gridlines: {{count}}, color: "#FFFFFF26" }
            """);
        var rows = Enumerable.Range(1, count)
            .Select(i => (int)MathF.Round(20 + height * (float)i / (count + 1) - 0.5f)).ToHashSet();
        Assert.Equal(count, rows.Count);
        // Scan every row, including both edges: no additional or smeared lines are allowed.
        for (var y = 19; y <= 20 + height; y++)
            Pixels.AssertNear(rows.Contains(y) ? new SKColor(38, 38, 38) : SKColors.Black,
                Images.PixelAt(frame, 200, y), 0);
    }

    static void EqualPixels(SKImage expected, SKImage actual)
    {
        using var a = SKBitmap.FromImage(expected);
        using var b = SKBitmap.FromImage(actual);
        Assert.True(a.Pixels.SequenceEqual(b.Pixels), "Frames must match pixel for pixel.");
    }

    [Theory]
    [InlineData("line", "10,30", "40,90", "", 10, 90)]
    [InlineData("area", "10,30", "40,90", "", 10, 90)]
    [InlineData("columns", "10,30", "40,90", "", 0, 90)]
    [InlineData("line", "-50,-10", "-30,-20", "", -50, -10)]
    [InlineData("columns", "-50,-10", "-30,-20", "", -50, 0)]
    [InlineData("line", "33,33", "33,33", "", 32, 34)]
    [InlineData("area", "33,33", "33,33", "", 32, 34)]
    [InlineData("columns", "33,33", "33,33", "", 0, 33)]
    [InlineData("line", "10,30", "40,90", "min: 20", 20, 90)]
    [InlineData("line", "10,30", "40,90", "max: 80", 10, 80)]
    [InlineData("line", "33,33", "33,33", "min: 50", 50, 51)]
    [InlineData("line", "33,33", "33,33", "max: 20", 19, 20)]
    [InlineData("columns", "33", "33", "", 0, 33)]
    public void Auto_labels_and_traces_match_the_resolved_fixed_range(string kind, string cpu, string gpu,
        string bound, int min, int max)
    {
        static double[] Values(string values) => values.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var store = History(("cpu.load", Values(cpu)), ("gpu.load", Values(gpu)));
        string Graph(string limits) => $$"""
              - type: graph
                at: [20, 20]
                size: [300, 120]
                points: 2
                kind: {{kind}}
                {{limits}}
                scale: {}
                series:
                  - { source: cpu.load, style: { color: "#315FA0" } }
                  - { source: gpu.load, style: { color: "#904070" } }
            """;
        using var automatic = Render(store, Graph(bound));
        using var fixedRange = Render(store, Graph($"min: {min}\n    max: {max}"));
        EqualPixels(fixedRange, automatic);
    }

    [Theory]
    [InlineData("line")]
    [InlineData("area")]
    [InlineData("columns")]
    public void Excluded_old_extrema_change_neither_labels_nor_trace(string kind)
    {
        var graph = $$"""
              - type: graph
                at: [20, 20]
                size: [300, 120]
                source: cpu.load
                points: 2
                kind: {{kind}}
                scale: {}
            """;
        using var recent = Render(History(("cpu.load", [10, 30])), graph);
        using var old = Render(History(("cpu.load", [-1000, 1000, 10, 30])), graph);
        EqualPixels(recent, old);
    }

    [Theory]
    [InlineData("", false, false)]
    [InlineData("min: 0", false, false)]
    [InlineData("max: 100", false, false)]
    [InlineData("min: 0\n    max: 100", false, true)]
    [InlineData("", true, false)]
    [InlineData("min: 0", true, false)]
    [InlineData("max: 100", true, false)]
    [InlineData("min: 0\n    max: 100", true, true)]
    public void Insufficient_line_history_only_labels_two_fixed_bounds(string bounds, bool single, bool labels)
    {
        foreach (var kind in new[] { "line", "area" })
        {
            using var frame = Render(single ? History(("cpu.load", [50])) : TestSensors.Store(), $$"""
                  - type: graph
                    at: [20, 20]
                    size: [300, 120]
                    source: cpu.load
                    kind: {{kind}}
                    {{bounds}}
                    scale: {}
                """);
            Assert.Equal(labels, HasInk(frame, 24, 24, 40, 16));
            Assert.Equal(labels, HasInk(frame, 24, 120, 40, 16));
            Pixels.AssertNear(new SKColor(38, 38, 38), Images.PixelAt(frame, 200, 50), 0);
        }
    }

    [Theory]
    [InlineData("{ gridlines: 0 }", 0, true)]
    [InlineData("{ labels: false, gridlines: 1 }", 1, false)]
    [InlineData("{ enabled: false }", 3, false)]
    public void Enabled_scale_replaces_legacy_grid_even_when_zero(string scale, int lines, bool labels)
    {
        using var frame = Render(TestSensors.Store(), $$"""
              - type: graph
                at: [20, 20]
                size: [300, 120]
                source: cpu.load
                min: 0
                max: 100
                grid: { lines: 3, color: "#FF0000", width: 1 }
                scale: {{scale}}
            """);
        Assert.Equal(labels, HasInk(frame, 24, 24, 40, 16));
        var color = lines == 3 ? SKColors.Red : new SKColor(38, 38, 38);
        foreach (var y in new[] { 50, 80, 110 })
            Pixels.AssertNear(lines == 3 || lines == 1 && y == 80 ? color : SKColors.Black,
                Images.PixelAt(frame, 200, y), 0);
    }

    [Theory]
    [InlineData(100, 40, true)]
    [InlineData(30, 80, true)]
    [InlineData(20, 12, false)]
    [InlineData(10, 80, false)]
    public void Oversized_labels_fit_as_a_pair_or_are_suppressed(int width, int height, bool visible)
    {
        // Use the same text at both ends so their measured height must be identical after uniform fitting.
        using var frame = Render(TestSensors.Store(), $$"""
              - type: graph
                at: [20, 20]
                size: [{{width}}, {{height}}]
                source: cpu.load
                min: 100
                max: 100.1
                format: "{0:0}Égy"
                scale: { gridlines: 0, label_style: { size: 120, italic: true } }
            """);
        Assert.Equal(visible, HasInk(frame, 20, 20, width, height));
        using var pixels = SKBitmap.FromImage(frame);
        var rows = new HashSet<int>();
        for (var y = 0; y < frame.Height; y++)
            for (var x = 0; x < frame.Width; x++)
                if (pixels.GetPixel(x, y) != SKColors.Black)
                {
                    Assert.InRange(x, 24, 20 + width - 5);
                    Assert.InRange(y, 24, 20 + height - 5);
                    rows.Add(y);
                }
        if (!visible) return;
        var runs = new List<int>();
        var previous = -2;
        foreach (var y in rows.Order())
        {
            if (y != previous + 1) runs.Add(0);
            runs[^1]++;
            previous = y;
        }
        Assert.Equal(2, runs.Count);
        Assert.InRange(Math.Abs(runs[0] - runs[1]), 0, 1);
    }

    [Fact]
    public void Rounded_data_clip_does_not_cut_labels()
    {
        string Graph(int radius) => $$"""
              - type: graph
                at: [20, 20]
                size: [120, 80]
                source: cpu.load
                min: 0
                max: 100
                style: { radius: {{radius}} }
                scale: { gridlines: 0 }
            """;
        using var square = Render(TestSensors.Store(), Graph(0));
        using var round = Render(TestSensors.Store(), Graph(40));
        Assert.True(HasInk(round, 24, 24, 30, 12));
        EqualPixels(square, round);
    }

    [Fact]
    public void Label_effects_stay_in_widget_bounds_and_restore_the_clip_for_siblings()
    {
        using var frame = Render(TestSensors.Store(), """
              - type: graph
                at: [20, 20]
                size: [120, 80]
                source: cpu.load
                min: 0
                max: 100
                scale:
                  gridlines: 0
                  label_style:
                    glow: { color: "#FF0000", radius: 30 }
                    shadow: { color: "#00FF00", x: -20, y: 20, blur: 20 }
              - { type: text, at: [150, 20], size: [30, 80], text: " ", style: { fill: "#0000FF" } }
            """);
        Assert.True(HasInk(frame, 20, 20, 120, 80));
        using var pixels = SKBitmap.FromImage(frame);
        for (var y = 0; y < 130; y++)
            for (var x = 0; x < 200; x++)
            {
                if (x >= 20 && x < 140 && y >= 20 && y < 100) continue;
                var sibling = x >= 150 && x < 180 && y >= 20 && y < 100;
                Assert.Equal(sibling ? SKColors.Blue : SKColors.Black, pixels.GetPixel(x, y));
            }
    }

    [Fact]
    public void Rotation_and_parent_clip_apply_to_scale_ink()
    {
        using var frame = Render(TestSensors.Store(), """
              - type: group
                at: [200, 100]
                size: [100, 100]
                rotate: 90
                children:
                  - type: graph
                    at: [-20, 0]
                    size: [120, 80]
                    source: cpu.load
                    min: 0
                    max: 100
                    rotate: 90
                    scale:
                      gridlines: 0
                      label_style: { size: 20, glow: { color: "#FF0000", radius: 20 } }
            """);
        Assert.True(HasInk(frame, 200, 100, 100, 100));
        using var pixels = SKBitmap.FromImage(frame);
        for (var y = 0; y < frame.Height; y++)
            for (var x = 0; x < frame.Width; x++)
                if (pixels.GetPixel(x, y) != SKColors.Black)
                {
                    Assert.InRange(x, 200, 299);
                    Assert.InRange(y, 100, 199);
                }
        // The twice-rotated labels are on the right, not at their original top-left position.
        Assert.True(HasInk(frame, 280, 100, 20, 100));
        Assert.False(HasInk(frame, 200, 100, 20, 100));
    }

    [Fact]
    public void Widget_opacity_applies_to_labels_and_grid_together()
    {
        string Graph(double opacity) => $$"""
              - type: graph
                at: [20, 20]
                size: [120, 80]
                source: cpu.load
                min: 0
                max: 100
                style: { opacity: {{opacity.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }
                scale: {}
            """;
        using var full = Render(TestSensors.Store(), Graph(1));
        using var half = Render(TestSensors.Store(), Graph(0.5));
        Assert.True(HasInk(half, 24, 24, 30, 12));
        using var a = SKBitmap.FromImage(full);
        using var b = SKBitmap.FromImage(half);
        for (var y = 20; y < 100; y++)
            for (var x = 20; x < 140; x++)
                Assert.InRange(Math.Abs(a.GetPixel(x, y).Red / 2.0 - b.GetPixel(x, y).Red), 0, 1);
    }

    [Fact]
    public void Labels_do_not_inherit_box_paints_or_paint_the_track_twice()
    {
        using var frame = Render(TestSensors.Store(), """
              - type: graph
                at: [20, 20]
                size: [120, 80]
                source: cpu.load
                min: 0
                max: 100
                style: { color: "#FF0000", fill: "#FF0000", stroke: { color: "#FF0000", width: 20 }, track: "#0000FF80", size: 80 }
                scale: { gridlines: 0 }
            """);
        Pixels.AssertNear(new SKColor(0, 0, 128), Images.PixelAt(frame, 100, 60), 0);
        using var pixels = SKBitmap.FromImage(frame);
        Assert.Contains(pixels.Pixels, c => c.Red > 200 && c.Green == c.Red && c.Blue >= c.Red);
    }

    [Theory]
    [InlineData("area")]
    [InlineData("columns")]
    public void Scale_grid_is_under_series_and_labels_are_over_them(string kind)
    {
        using var frame = Render(History(("cpu.load", [100, 100])), $$"""
              - type: graph
                at: [20, 20]
                size: [300, 120]
                source: cpu.load
                points: 2
                kind: {{kind}}
                min: 0
                max: 100
                style: { track: "#00FF00", fill: "#0000FF", stroke: { width: 0 } }
                scale: { color: "#FF0000", label_style: { size: 24 } }
            """);
        Pixels.AssertNear(SKColors.Blue, Images.PixelAt(frame, 200, 50), 0);
        using var pixels = SKBitmap.FromImage(frame);
        // x >= 35 is inside the first column as well as the area, so bright neutral ink is on top of the fill.
        Assert.Contains(Enumerable.Range(24, 25).SelectMany(y => Enumerable.Range(35, 30).Select(x => pixels.GetPixel(x, y))),
            c => c.Red > 200 && c.Green == c.Red && c.Blue >= c.Red);
    }

    [Fact]
    public void Scale_grid_keeps_the_rounded_graph_clip()
    {
        using var frame = Render(TestSensors.Store(), """
              - type: graph
                at: [20, 20]
                size: [120, 80]
                source: cpu.load
                style: { radius: 40 }
                scale: { labels: false, color: "#FF0000" }
            """);
        Pixels.AssertNear(SKColors.Black, Images.PixelAt(frame, 21, 40), 0);
        Pixels.AssertNear(SKColors.Red, Images.PixelAt(frame, 60, 40), 0);
    }

    [Fact]
    public void Missing_format_uses_plain_decimals_and_inline_styles_match_named_styles()
    {
        const string letters = "{ size: 18, weight: bold, italic: true, letter_spacing: 1, color: '#FF000080' }";
        string Layout(string format, string style) => Landscape + $$"""
            styles:
              letters: {{letters}}
            widgets:
              - type: graph
                at: [20, 20]
                size: [300, 120]
                source: cpu.load
                min: -1.234
                max: 9.876
                {{format}}
                scale: { gridlines: 0, label_style: {{style}} }
            """;
        using var named = Frames.Render(Layout("", "letters"), TestSensors.Of());
        using var inline = Frames.Render(Layout("format: '{0:0.##}'", letters), TestSensors.Of());
        EqualPixels(named, inline);
        using var pixels = SKBitmap.FromImage(named);
        Assert.Contains(pixels.Pixels, c => c.Red > 100);
        Assert.All(pixels.Pixels, c =>
        {
            Assert.InRange(c.Red, 0, 128);
            Assert.Equal(0, c.Green);
            Assert.Equal(0, c.Blue);
        });
    }

    [Fact]
    public void Automatic_ranges_snapshot()
    {
        var store = History(("cpu.load", [10, 30]), ("gpu.load", [40, 90]),
            ("negative", [-50, -10]), ("constant", [33, 33]));
        var widgets = new StringBuilder();
        string[] kinds = ["line", "area", "columns"];
        for (var col = 0; col < 3; col++)
            for (var row = 0; row < 3; row++)
            {
                var sources = row == 0
                    ? "series: [{ source: cpu.load, style: { color: '#36D1DC70' } }, { source: gpu.load, style: { color: '#A770EFB0' } }]"
                    : $"source: {(row == 1 ? "negative" : "constant")}";
                widgets.AppendLine($$"""
                      - type: graph
                        at: [{{20 + col * 330}}, {{20 + row * 150}}]
                        size: [300, 120]
                        kind: {{kinds[col]}}
                        points: 2
                        {{sources}}
                        style: { color: "#36D1DC70", track: "#101828" }
                        scale: {}
                    """);
            }
        foreach (var (bound, y) in new[] { ("min: 50", 20), ("max: 20", 170) })
            widgets.AppendLine($$"""
                  - type: graph
                    at: [1010, {{y}}]
                    size: [300, 120]
                    source: constant
                    points: 2
                    {{bound}}
                    style: { color: "#36D1DC", track: "#101828" }
                    scale: {}
                """);
        using var frame = Render(store, widgets.ToString());
        Snapshots.Match(frame, "graph-scale-auto");
    }

    [Fact]
    public void Styling_fitting_and_transforms_snapshot()
    {
        using var frame = Frames.Render(Landscape + """
            styles:
              letters:
                size: 24
                weight: bold
                color: "#FFD070"
                italic: true
                underline: true
                letter_spacing: 1
                text_stroke: { color: "#402010", width: 1 }
                shadow: { color: "#FF000080", x: 2, y: 2, blur: 2 }
                glow: { color: "#FFAA0040", radius: 4 }
            widgets:
              - type: graph
                at: [20, 20]
                size: [300, 160]
                source: cpu.load
                points: 2
                kind: area
                min: 0
                max: 100
                format: "{0:0.0} degré"
                style: { fill: "#203A70", track: "#101828", radius: 30 }
                scale: { label_style: letters, color: "#FFFFFF80" }
              - type: graph
                at: [350, 20]
                size: [300, 160]
                source: cpu.load
                points: 2
                kind: columns
                min: 0
                max: 100
                format: "{0:0}% load"
                style: { fill: "#402870", track: "#101828" }
                scale:
                  gridlines: 1
                  color: "#FF000080"
                  label_style: { size: 22, color: "#FFFFFF80", case: upper, strike: true, text_fill: { linear: ["#FFFFFF", "#70D0FF80"] } }
              - type: graph
                at: [680, 20]
                size: [100, 40]
                source: cpu.load
                min: 0
                max: 100
                format: "{0:0}°"
                style: { track: "#101828", radius: 20 }
                scale: { gridlines: 0, label_style: { size: 120 } }
              - type: graph
                at: [810, 20]
                size: [20, 12]
                source: cpu.load
                min: 0
                max: 100
                style: { track: "#101828" }
                scale: { gridlines: 0, label_style: { size: 120 } }
              - type: group
                at: [900, 60]
                size: [260, 180]
                rotate: 12
                style: { radius: 24, fill: "#101828" }
                children:
                  - type: graph
                    at: [-10, 10]
                    size: [250, 160]
                    source: cpu.load
                    min: 0
                    max: 100
                    rotate: -20
                    style: { opacity: 0.7 }
                    scale: { label_style: letters }
            """, History(("cpu.load", [25, 75])).Snapshot());
        Snapshots.Match(frame, "graph-scale-styling");
    }
}
