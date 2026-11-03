using Marquee.Core.Sensors;
using Marquee.Core.Themes;
using Marquee.Core.Themes.Parsing;
using Marquee.Core.Tests.TestSupport;
using SkiaSharp;

namespace Marquee.Core.Tests;

/// A graph's chart kinds, gridlines and series, and their limits.
public class GraphParsingTests
{
    const string Header = """
        canvas: { orientation: landscape }
        styles:
          cpu: { stroke: { color: "#36D1DC" }, size: 11, color: "#ABCDEF", padding: 4, wrap: true }
          gpu: { stroke: { color: "#FF5A36" } }
        widgets:

        """;

    static GraphWidget Graph(string widget) => Assert.IsType<GraphWidget>(Assert.Single(Layouts.Parse(Header + widget).Widgets));

    /// Line numbers in errors count from the top of the file; the header is 5 lines long.
    static ThemeException Error(string widgets) => Layouts.Error(Header + widgets);

    [Fact]
    public void Complete_scale_example_parses()
    {
        var graph = Graph("""
            - type: graph
              at: [20, 20]
              size: [300, 120]
              source: cpu.load
              min: 0
              max: 100
              format: "{0:0}%"
              scale:
                enabled: true
                labels: true
                gridlines: 3
                color: "#FFFFFF26"
                label_style: { size: 12, color: "#FFFFFF" }
            """);
        Assert.Equal("{0:0}%", graph.Format);
        Assert.Equal(12, graph.Scale!.LabelStyle.Size);
        Assert.Equal(SKColors.White, graph.Scale.LabelStyle.Color);
    }

    [Fact]
    public void Empty_scale_enables_labels_and_three_faint_gridlines()
    {
        var graph = Graph("- { type: graph, at: [0, 0], size: [300, 120], source: cpu.load, scale: {} }");
        var scale = Assert.IsType<GraphScale>(graph.Scale);
        Assert.True(scale.Enabled);
        Assert.True(scale.Labels);
        Assert.Equal(3, scale.Gridlines);
        Assert.Equal(new SKColor(255, 255, 255, 38), scale.Color);
        Assert.Same(StyleSpec.Empty, scale.LabelStyle);
        Assert.Null(graph.Format);
    }

    [Theory]
    [InlineData(true, true, 0)]
    [InlineData(true, false, 20)]
    [InlineData(false, true, 3)]
    public void Scale_settings_are_independent_and_keep_the_legacy_grid(bool enabled, bool labels, int gridlines)
    {
        var graph = Graph($$"""
            - type: graph
              at: [0, 0]
              size: [300, 120]
              source: cpu.load
              grid: { lines: 7, color: "#123456", width: 2 }
              scale: { enabled: {{enabled.ToString().ToLowerInvariant()}}, labels: {{labels.ToString().ToLowerInvariant()}}, gridlines: {{gridlines}}, color: transparent }
            """);
        Assert.Equal(new GraphScale(enabled, labels, gridlines, new SKColor(0, 0, 0, 0), StyleSpec.Empty), graph.Scale);
        Assert.Equal(new GraphGrid(7, new SKColor(0x12, 0x34, 0x56), 2), graph.Grid);
    }

    [Theory]
    [InlineData("cpu")]
    [InlineData("{ extends: cpu, size: 14 }")]
    public void Label_styles_strip_inherited_box_keys(string style)
    {
        // The named cpu style contains a stroke, which belongs to the graph's box.
        var graph = Graph($"- {{ type: graph, at: [0, 0], size: [300, 120], source: cpu.load, scale: {{ label_style: {style} }} }}");
        Assert.Null(graph.Scale!.LabelStyle.Stroke);
        Assert.Null(graph.Scale.LabelStyle.Padding);
        Assert.Null(graph.Scale.LabelStyle.Wrap);
        Assert.Equal(style == "cpu" ? 11 : 14, graph.Scale.LabelStyle.Size);
        Assert.Equal(new SKColor(0xAB, 0xCD, 0xEF), graph.Scale.LabelStyle.Color);
    }

    [Theory]
    [InlineData("{0:0}%")]
    [InlineData("{0:0}°")]
    [InlineData("bytes")]
    [InlineData("duration")]
    [InlineData("time:HH:mm")]
    public void Graph_format_uses_existing_value_formats(string format)
    {
        var graph = Graph($"- {{ type: graph, at: [0, 0], size: [300, 120], series: [{{ source: cpu.load }}, {{ source: gpu.load }}], format: '{format}' }}");
        Assert.Equal(format, graph.Format);
        Assert.Null(graph.Scale);
    }

    [Theory]
    [InlineData("gridlines: -1", "scale.gridlines must be between 0 and 20")]
    [InlineData("gridlines: 21", "scale.gridlines must be between 0 and 20")]
    [InlineData("gridlines: 2.5", "scale.gridlines must be a whole number")]
    [InlineData("enabled: 1", "scale.enabled must be true or false")]
    [InlineData("enabled: null", "scale.enabled must be true or false")]
    [InlineData("enabled: []", "scale.enabled must be a single value")]
    [InlineData("enabled: {}", "scale.enabled must be a single value")]
    [InlineData("enabled: yes", "scale.enabled must be true or false")]
    [InlineData("labels: 1", "scale.labels must be true or false")]
    [InlineData("colour: transparent", "Unknown key 'colour' in scale")]
    [InlineData("color: red", "scale.color: 'red' is not a color")]
    [InlineData("label_style: missing", "Unknown style 'missing'")]
    [InlineData("label_style: { fill: transparent }", "can't set 'fill'")]
    [InlineData("label_style: { extends: cpu, padding: 3 }", "can't set 'padding'")]
    public void Invalid_scale_fields_name_their_line_even_when_hidden_or_disabled(string field, string reason)
    {
        foreach (var hidden in new[] { false, true })
        foreach (var disabled in new[] { false, true })
        {
            // Don't duplicate enabled when testing that field itself.
            var enabled = disabled && !field.StartsWith("enabled:", StringComparison.Ordinal) ? "enabled: false" : "";
            var ex = Error($$"""
                - type: graph
                  at: [0, 0]
                  size: [300, 120]
                  source: cpu.load
                  hidden: {{hidden.ToString().ToLowerInvariant()}}
                  scale:
                    {{field}}
                    {{enabled}}
                """);
            Assert.Equal(12, ex.Line);
            Assert.Contains(reason, ex.Reason);
        }
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("3")]
    [InlineData("null")]
    [InlineData("~")]
    [InlineData("''")]
    [InlineData("[]")]
    public void Scale_requires_a_mapping(string scale)
    {
        var ex = Error($"- {{ type: graph, at: [0, 0], size: [300, 120], source: cpu.load, scale: {scale} }}");
        Assert.Equal(6, ex.Line);
        Assert.Equal("scale must be a mapping of keys to values", ex.Reason);
    }

    [Theory]
    [InlineData("{0", "not a valid .NET format string")]
    [InlineData("percent", "never shows the value")]
    [InlineData("{0:F999999999}", "too many digits")]
    [InlineData("{0,1000000}", "pads the value")]
    [InlineData("{0,-1000000}", "pads the value")]
    [InlineData("{0:0.000000000000000000000000000000000}", "too long")]
    public void Invalid_graph_formats_use_the_shared_limits_and_source_line(string format, string reason)
    {
        var ex = Error($$"""
            - type: graph
              at: [0, 0]
              size: [300, 120]
              source: cpu.load
              hidden: true
              scale: { enabled: false }
              format: '{{format}}'
            """);
        Assert.Equal(12, ex.Line);
        Assert.Contains(reason, ex.Reason);
    }

    [Fact]
    public void Single_source_is_one_series_drawn_as_a_line_with_the_graphs_own_style()
    {
        var graph = Graph("- { type: graph, at: [0, 0], size: [400, 100], source: gpu.load }");

        var series = Assert.Single(graph.Series);
        Assert.Equal("gpu.load", series.Key);
        Assert.Same(StyleSpec.Empty, series.Style);
        Assert.Equal(GraphKind.Line, graph.Kind);
        Assert.Null(graph.Grid);
        Assert.Null(graph.Scale);
        Assert.Null(graph.Format);
        Assert.NotNull(graph.Source);
    }

    [Fact]
    public void Series_each_have_a_key_and_a_named_or_inline_style()
    {
        var graph = Graph("""
            - type: graph
              at: [0, 0]
              size: [400, 100]
              kind: area
              series:
                - { source: cpu.load, style: cpu }
                - { source: gpu.load, style: { fill: "#FF5A3640" } }
                - { source: ram.used_pct }
            """);

        Assert.Equal(["cpu.load", "gpu.load", "ram.used_pct"], graph.Series.Select(s => s.Key));
        Assert.Equal(new SolidPaint(new SKColor(0x36, 0xD1, 0xDC)), graph.Series[0].Style.Stroke!.Paint);
        Assert.Equal(new SolidPaint(new SKColor(0xFF, 0x5A, 0x36, 0x40)), graph.Series[1].Style.Fill);
        Assert.Same(StyleSpec.Empty, graph.Series[2].Style);
        Assert.Equal(GraphKind.Area, graph.Kind);
        // Only `source` gives a graph a subject for its `when` rules.
        Assert.Null(graph.Source);
    }

    [Theory]
    [InlineData("line", GraphKind.Line)]
    [InlineData("area", GraphKind.Area)]
    [InlineData("columns", GraphKind.Columns)]
    public void Kind_takes_line_area_or_columns(string kind, GraphKind expected) =>
        Assert.Equal(expected, Graph($"- {{ type: graph, at: [0, 0], size: [400, 100], source: gpu.load, kind: {kind} }}").Kind);

    [Fact]
    public void Grid_has_four_faint_one_pixel_lines_by_default()
    {
        var graph = Graph("- { type: graph, at: [0, 0], size: [400, 100], source: gpu.load, grid: {} }");

        Assert.Equal(new GraphGrid(4, new SKColor(0xFF, 0xFF, 0xFF, 0x26), 1), graph.Grid);
        Assert.Null(graph.Scale);
    }

    [Fact]
    public void Grid_reads_its_lines_color_and_width()
    {
        var graph = Graph("""
            - type: graph
              at: [0, 0]
              size: [400, 100]
              source: gpu.load
              grid: { lines: 3, color: "#202020", width: 2 }
            """);

        Assert.Equal(new GraphGrid(3, new SKColor(0x20, 0x20, 0x20), 2), graph.Grid);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Grid_lines_go_from_1_to_20(int lines) =>
        Assert.Equal(lines, Graph($"- {{ type: graph, at: [0, 0], size: [400, 100], source: gpu.load, grid: {{ lines: {lines} }} }}").Grid!.Lines);

    [Fact]
    public void Eight_series_and_600_points_are_the_most()
    {
        var series = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"    - {{ source: s{i} }}"));
        var graph = Graph($"""
            - type: graph
              at: [0, 0]
              size: [400, 100]
              points: 600
              series:
            {series}
            """);

        Assert.Equal(8, graph.Series.Count);
        Assert.Equal(600, graph.Points);
    }

    /// The store keeps enough history for the longest graph.
    [Fact]
    public void Sensor_history_covers_the_most_points_a_graph_takes() =>
        Assert.True(SensorStore.DefaultHistoryLength >= GraphParser.MaxPoints);

    [Theory]
    [InlineData("- { type: graph, at: [0, 0], size: [10, 10], source: x, points: 601 }", 6, "points must be between 2 and 600")]
    [InlineData("- { type: graph, at: [0, 0], size: [10, 10] }", 6, "graph widget needs one of: source, series")]
    [InlineData("- { type: graph, at: [0, 0], size: [10, 10], source: x, series: [{ source: y }] }", 6,
        "graph widget can only have one of: source, series")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  source: x\n  kind: bars", 10,
        "kind must be one of: line, area, columns; not 'bars'")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  source: x\n  grid: { lines: 0 }", 10, "grid.lines must be between 1 and 20")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  source: x\n  grid: { lines: 21 }", 10, "grid.lines must be between 1 and 20")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  source: x\n  grid: { lines: 2.5 }", 10, "grid.lines must be a whole number")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  source: x\n  grid: { width: -1 }", 10, "grid.width must be at least 0")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  source: x\n  grid: { color: red }", 10,
        "grid.color: 'red' is not a color. Use \"#RRGGBB\", \"#RRGGBBAA\" or \"transparent\"")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  source: x\n  grid: { step: 10 }", 10,
        "Unknown key 'step' in grid. Expected one of: lines, color, width")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  source: x\n  grid: 4", 10, "grid must be a mapping of keys to values")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  series: cpu.load", 9, "series must be a list")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  series: []", 9, "series must have between 1 and 8 entries, not 0")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  series:\n    - { style: cpu }", 10, "graph series is missing 'source'")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  series:\n    - { source: cpu.load * 2 }", 10,
        "A graph's source must be a single sensor key, such as gpu.load")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  series:\n    - { source: cpu.load, color: \"#FF0000\" }", 10,
        "Unknown key 'color' in graph series. Expected one of: source, style")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  series:\n    - { source: cpu.load, style: hot }", 10,
        "Unknown style 'hot'. Defined styles: cpu, gpu")]
    [InlineData("- type: graph\n  at: [0, 0]\n  size: [10, 10]\n  series:\n    - { source: cpu.load }\n  when:\n    - { above: 80, style: gpu }", 12,
        SeriesWhen)]
    public void Graph_errors(string widgets, int line, string reason)
    {
        var ex = Error(widgets);

        Assert.Equal(reason, ex.Reason);
        Assert.Equal(line, ex.Line);
    }

    [Fact]
    public void Nine_series_is_an_error_at_the_list()
    {
        var series = string.Join("\n", Enumerable.Range(1, 9).Select(i => $"    - {{ source: s{i} }}"));
        var ex = Error($"""
            - type: graph
              at: [0, 0]
              size: [400, 100]
              series:
            {series}
            """);

        Assert.Equal("series must have between 1 and 8 entries, not 9", ex.Reason);
        Assert.Equal(10, ex.Line);
    }

    [Fact]
    public void A_broken_graph_is_reported_and_its_siblings_still_checked()
    {
        var (spec, errors) = Layouts.Collect(Header + """
              - type: graph
                at: [0, 0]
                size: [10, 10]
                kind: pie
                series: [{ source: cpu.load }]
              - { type: graph, at: [0, 0], size: [10, 10], source: gpu.load, grid: { lines: 99 } }
              - { type: graph, at: [0, 0], size: [10, 10], series: [{ source: gpu.load }] }
            """);

        Assert.Equal(
            ["9: kind must be one of: line, area, columns; not 'pie'", "11: grid.lines must be between 1 and 20"],
            Layouts.Lines(errors));
        Assert.Single(spec.Widgets);
    }

    /// As a donut's slices are: every bad series is listed, then the graph is left out.
    [Fact]
    public void Validate_reports_every_bad_series()
    {
        var (spec, errors) = Layouts.Collect(Header + """
            - type: graph
              at: [0, 0]
              size: [100, 100]
              series:
                - { source: a, colour: red }
                - { style: cpu }
                - { source: "cpu.load +" }
                - { source: c }
            - { type: text, at: [0, 0], size: [10, 10], text: ok, nope: 1 }
            """);

        Assert.Equal(
        [
            "10: Unknown key 'colour' in graph series. Expected one of: source, style",
            "11: graph series is missing 'source'",
            "12: source: Expression ended unexpectedly at character 11",
            "14: Unknown key 'nope' in text widget. Expected one of: type, at, size, source, style, when, smooth, rotate, hidden, locked, name, text, spans",
        ], Layouts.Lines(errors));
        Assert.Empty(spec.Widgets);
    }

    /// An expression that doesn't parse, where a series needs one sensor key, is a mistake with its line for both
    /// `marquee validate` and the parser `marquee run` uses, and the theme's other mistakes are still listed.
    [Fact]
    public void A_series_source_that_does_not_parse_is_an_error_at_its_line()
    {
        const string layout = """
            canvas: { orientation: landscape }
            widgets:
              - type: graph
                at: [0, 0]
                size: [10, 10]
                series: [{ source: "cpu.load +" }]
              - { type: bar, at: [0, 0], size: [10, 10] }
            """;
        using var theme = new TempTheme(layout);

        Assert.Equal(
            ["layout.yaml:6: error: source: Expression ended unexpectedly at character 11", "layout.yaml:7: error: bar widget is missing 'source'"],
            Validations.Lines(Validations.Validate(theme.Folder)));
        var ex = Layouts.Error(layout);
        Assert.Equal((6, "source: Expression ended unexpectedly at character 11"), (ex.Line, ex.Reason));
    }

    /// A series graph has no source, so a stale rule could never match and nothing would say why; any `when` rule on
    /// one is a mistake with its line, for `marquee validate` and for the parser `marquee run` uses.
    [Fact]
    public void When_rules_on_a_series_graph_are_an_error_at_their_line()
    {
        const string layout = """
            canvas: { orientation: landscape }
            widgets:
              - type: graph
                at: [0, 0]
                size: [10, 10]
                series: [{ source: cpu.load }, { source: gpu.load }]
                when:
                  - { stale: true, style: { track: "#FF0000" } }
              - { type: bar, at: [0, 0], size: [10, 10] }
            """;
        using var theme = new TempTheme(layout);

        Assert.Equal(
            ["layout.yaml:8: error: " + SeriesWhen, "layout.yaml:9: error: bar widget is missing 'source'"],
            Validations.Lines(Validations.Validate(theme.Folder)));
        var ex = Layouts.Error(layout);
        Assert.Equal((8, SeriesWhen), (ex.Line, ex.Reason));
    }

    const string SeriesWhen = "when rules need a source, and a graph with series has none; give each series its own style instead";
}
