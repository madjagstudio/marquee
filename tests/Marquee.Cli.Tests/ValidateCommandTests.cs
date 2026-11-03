using System.IO.Compression;
using Marquee.Cli.Tests.TestSupport;
using Marquee.Core.Themes;
using Marquee.Core.Themes.Validation;
using Marquee.Core.Video;
using Marquee.Host;
using SkiaSharp;

namespace Marquee.Cli.Tests;

/// `marquee validate`: one line per problem, sorted by file then line, a summary naming the theme's orientation and
/// size, and the exit code a script or the gallery can act on. These capture the console, so they run in its collection.
[Collection(nameof(ConsoleCapture))]
public class ValidateCommandTests
{
    const string Shader = "half4 main(float2 p) { return half4(0, 0, 1, 1); }";

    /// Without the shader and video cost checks, which depend on the machine; ValidateCommand passes them through.
    static readonly ThemeValidator Free = Validator(shaderMs: 0);

    static ThemeValidator Validator(double shaderMs) => new(
        (_, _, _) => TimeSpan.FromMilliseconds(shaderMs),
        (_, _) => new DecodeCost(TimeSpan.Zero, TimeSpan.Zero),
        ThemeLimits.Default);

    static (int? Exit, string[] Lines) Run(ThemeValidator validator, params string[] args)
    {
        using var console = new ConsoleCapture();
        var exit = ValidateCommand.Run(args, validator, new ThemeLocator([], Environment.CurrentDirectory));
        Assert.Equal("", console.Error);
        return (exit, console.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void A_boxed_fill_passes_validation()
    {
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - { fill: "#123456", at: [-10, 20], size: [120, 80], rotate: 30 }
            """);
        var (exit, _) = Run(Free, theme.Folder);
        Assert.Equal(0, exit);
    }

    [Fact]
    public void A_complete_graph_scale_passes_validation()
    {
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            widgets:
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
        var (exit, _) = Run(Free, theme.Folder);
        Assert.Equal(0, exit);
    }

    [Theory]
    [InlineData("scale: { gridlines: 21 }", "scale.gridlines")]
    [InlineData("scale: { labels: yes }", "scale.labels")]
    [InlineData("scale: { enabled: 1 }", "scale.enabled")]
    [InlineData("scale: { color: red }", "scale.color")]
    [InlineData("scale: { label_style: missing }", "Unknown style")]
    [InlineData("scale: { label_style: { padding: 3 } }", "padding")]
    [InlineData("format: '{0'", "format")]
    [InlineData("format: '{0:F999999999}'", "too many digits")]
    public void Invalid_graph_scale_reports_the_layout_line_including_hidden_graphs(string field, string reason)
    {
        foreach (var hidden in new[] { false, true })
        {
            using var theme = new TempTheme($$"""
                canvas: { orientation: landscape }
                widgets:
                  - type: graph
                    at: [0, 0]
                    size: [300, 120]
                    source: cpu.load
                    hidden: {{hidden.ToString().ToLowerInvariant()}}
                    {{field}}
                """);
            var (exit, lines) = Run(Free, theme.Folder);
            Assert.NotEqual(0, exit);
            Assert.Contains(lines, line => line.StartsWith("layout.yaml:8: error:", StringComparison.Ordinal) && line.Contains(reason, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Invalid_hidden_layer_geometry_is_still_reported()
    {
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - { fill: "#123456", hidden: true, size: [0, 80] }
            """);
        var (exit, lines) = Run(Free, theme.Folder);
        Assert.NotEqual(0, exit);
        Assert.Contains(lines, line => line.Contains("width", StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith("layout.yaml:3: error:", lines[0]);
    }

    [Fact]
    public void Boxed_media_and_shader_validate_with_fractional_geometry_and_scaled_shader_cost()
    {
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - { image: picture.png, at: [-10.5, 20.25], size: [120.5, 80], rotate: -360, fit: contain }
              - { video: clip.gif, at: [120, 80], size: [640, 360], rotate: -8, fit: cover }
              - { shader: s.sksl, at: [20, 30], size: [120, 80], rotate: 360, scale: 0.5 }
              - { fill: "#123456", size: [1, 8192] }
            """);
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(SKColors.Red);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(theme.Folder, "picture.png"), png.ToArray());
        // A one-pixel red GIF with a 100 ms frame, decoded by Skia without Media Foundation.
        File.WriteAllBytes(Path.Combine(theme.Folder, "clip.gif"),
            Convert.FromBase64String("R0lGODlhAQABAIAAAP8AAAAAACH5BAAKAAAALAAAAAABAAEAAAICRAEAOw=="));
        theme.AddFile("s.sksl", Shader);
        var probes = new List<(ShaderLayer Layer, SKSizeI Canvas)>();
        var videos = 0;
        var validator = new ThemeValidator((_, layer, canvas) =>
        {
            probes.Add((layer, canvas));
            return TimeSpan.Zero;
        }, (_, _) =>
        {
            videos++;
            return new DecodeCost(TimeSpan.Zero, TimeSpan.Zero);
        }, ThemeLimits.Default);

        var (exit, lines) = Run(validator, theme.Folder);

        Assert.Equal(0, exit);
        Assert.EndsWith(": no problems found.", Assert.Single(lines));
        var probe = Assert.Single(probes);
        Assert.Equal(new SKSize(120, 80), probe.Layer.Size);
        Assert.Equal(0.5f, probe.Layer.Scale);
        Assert.Equal(new SKSizeI(1920, 480), probe.Canvas);
        Assert.Equal(1, videos);
    }

    [Fact]
    public void Independent_invalid_layers_collect_geometry_diagnostics_with_source_lines()
    {
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - { fill: "#123456", at: [10] }
              - { fill: "#123456", size: [10, 20, 30] }
              - { fill: "#123456", rotate: 361 }
              - { fill: "#123456", size: [8193, 80] }
              - { fill: "#123456", hidden: true, size: [80, 8193] }
              - { fill: "#123456", rotate: -361 }
            """);

        var (exit, lines) = Run(Free, theme.Folder);

        Assert.Equal(1, exit);
        var diagnostics = new[] { "at must be a pair", "size must have two numbers", "rotate", "width", "height", "rotate" };
        Assert.Equal(diagnostics.Length + 1, lines.Length);
        for (var i = 0; i < diagnostics.Length; i++)
        {
            Assert.StartsWith($"layout.yaml:{i + 3}: error:", lines[i]);
            Assert.Contains(diagnostics[i], lines[i]);
        }
        Assert.Contains("360", lines[2]);
        Assert.Contains("8192", lines[3]);
        Assert.Contains("8192", lines[4]);
        Assert.EndsWith(": 6 errors.", lines[^1]);
    }

    [Fact]
    public void Hidden_boxed_layers_still_report_each_missing_asset()
    {
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - { image: missing.png, hidden: true, at: [-10, 20], size: [120, 80], rotate: 30 }
              - { video: missing.gif, hidden: true, size: [120, 80] }
              - { shader: missing.sksl, hidden: true, size: [120, 80] }
            """);

        var (exit, lines) = Run(Free, theme.Folder);

        Assert.Equal(1, exit);
        foreach (var asset in new[] { "missing.png", "missing.gif", "missing.sksl" })
            Assert.Contains(lines, line => line.StartsWith($"{asset}: error:") && line.Contains("not found"));
        Assert.EndsWith(": 3 errors.", lines[^1]);
    }

    [Fact]
    public void A_clean_theme_prints_its_summary_and_exits_0()
    {
        using var resources = SwappedResources.Pseudo();
        using var theme = new TempTheme("canvas: { orientation: portrait }\n");

        var (exit, lines) = Run(Free, theme.Folder);

        Assert.Equal(0, exit);
        Assert.Equal(Strings.ValidateSummary(theme.Name, "portrait", 480, 1920,
            Strings.NoProblemsFound), Assert.Single(lines));
    }

    [Fact]
    public void Problems_are_printed_one_a_line_by_file_then_line_and_errors_exit_1()
    {
        using var resources = SwappedResources.Pseudo();
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            widget: []
            background:
              - image: b.png
              - fill: nope
              - image: a.png
            widgets:
              - { type: text, at: [0, 0], size: [10, 10], text: hi, style: { font: NoSuchFamily123 } }
            """);

        var (exit, lines) = Run(Free, theme.Folder);

        Assert.Equal(1, exit);
        var report = Free.Validate(theme.Folder);
        Assert.Equal(4, report.Errors);
        Assert.Equal(1, report.Warnings);
        Assert.Equal(
            [
                (IssueSeverity.Error, "a.png", 0),
                (IssueSeverity.Error, "b.png", 0),
                (IssueSeverity.Error, "layout.yaml", 2),
                (IssueSeverity.Error, "layout.yaml", 5),
                (IssueSeverity.Warning, "layout.yaml", 0),
            ], report.Issues.Select(issue => (issue.Severity, issue.File, issue.Line)));
        Assert.Equal(
            [
                Strings.ValidateError("a.png", report.Issues[0].Message),
                Strings.ValidateError("b.png", report.Issues[1].Message),
                Strings.ValidateErrorOnLine("layout.yaml", 2, report.Issues[2].Message),
                Strings.ValidateErrorOnLine("layout.yaml", 5, report.Issues[3].Message),
                Strings.ValidateWarning("layout.yaml", report.Issues[4].Message),
                Strings.ValidateSummary(theme.Name, "landscape", 1920, 480,
                    Strings.ErrorsAndWarnings(Strings.ManyErrors(4), Strings.OneWarning)),
            ],
            lines);
    }

    [Fact]
    public void Warnings_alone_exit_0()
    {
        using var resources = SwappedResources.Pseudo();
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            widgets:
              - { type: text, at: [0, 0], size: [10, 10], text: hi, style: { font: NoSuchFamily123 } }
            """);

        var (exit, lines) = Run(Free, theme.Folder);

        Assert.Equal(0, exit);
        var issue = Assert.Single(Free.Validate(theme.Folder).Issues);
        Assert.Equal((IssueSeverity.Warning, "layout.yaml", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Equal([
            Strings.ValidateWarning("layout.yaml", issue.Message),
            Strings.ValidateSummary(theme.Name, "landscape", 1920, 480, Strings.OneWarning),
        ], lines);
    }

    [Fact]
    public void One_error_and_several_warnings_are_counted_in_words()
    {
        using var resources = SwappedResources.Pseudo();
        using var theme = new TempTheme("""
            canvas: { orientation: landscape }
            background:
              - image: gone.png
            widgets:
              - { type: text, at: [0, 0], size: [10, 10], text: a, style: { font: NoSuchFamily123 } }
              - { type: text, at: [0, 0], size: [10, 10], text: b, style: { font: NoSuchFamily456 } }
            """);

        var report = Free.Validate(theme.Folder);
        Assert.Equal(1, report.Errors);
        Assert.Equal(2, report.Warnings);
        Assert.Equal([
            (IssueSeverity.Error, "gone.png", 0),
            (IssueSeverity.Warning, "layout.yaml", 0),
            (IssueSeverity.Warning, "layout.yaml", 0),
        ], report.Issues.Select(issue => (issue.Severity, issue.File, issue.Line)));
        var (exit, lines) = Run(Free, theme.Folder);
        Assert.Equal(1, exit);
        Assert.Equal([
            Strings.ValidateError("gone.png", report.Issues[0].Message),
            Strings.ValidateWarning("layout.yaml", report.Issues[1].Message),
            Strings.ValidateWarning("layout.yaml", report.Issues[2].Message),
            Strings.ValidateSummary(theme.Name, "landscape", 1920, 480,
                Strings.ErrorsAndWarnings(Strings.OneError, Strings.ManyWarnings(2))),
        ], lines);
    }

    [Fact]
    public void Fps_sets_the_shader_budget()
    {
        using var theme = new TempTheme("canvas: { orientation: landscape }\nbackground:\n  - shader: s.sksl\n");
        theme.AddFile("s.sksl", Shader);
        var twentyMs = Validator(shaderMs: 20);

        Assert.Equal(0, Run(twentyMs, theme.Folder, "--fps", "30").Exit);

        var (exit, lines) = Run(twentyMs, theme.Folder, "--fps", "60");
        Assert.Equal(1, exit);
        var issue = Assert.Single(twentyMs.Validate(theme.Folder, fpsOverride: 60).Issues);
        Assert.Equal((IssueSeverity.Error, "s.sksl", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Equal(Strings.ValidateError("s.sksl", issue.Message), lines[0]);
    }

    [Fact]
    public void A_problem_with_the_theme_as_a_whole_is_shown_on_the_path_given()
    {
        using var resources = SwappedResources.Pseudo();
        var missing = Path.Combine(Path.GetTempPath(), "marquee-missing-" + Guid.NewGuid().ToString("N"));

        var (exit, lines) = Run(Free, missing);

        Assert.Equal(1, exit);
        var issue = Assert.Single(Free.Validate(missing).Issues);
        Assert.Equal((IssueSeverity.Error, "", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Equal([
            Strings.ValidateError(missing, issue.Message),
            Strings.ValidateSummaryNoCanvas(Path.GetFileName(missing), Strings.OneError),
        ], lines);
    }

    [Fact]
    public void A_zipped_theme_validates_like_a_folder()
    {
        using var folder = new TempTheme("canvas: { orientation: landscape }\n");
        var zip = Path.Combine(folder.Folder, "neon.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var layout = new StreamWriter(archive.CreateEntry("neon/layout.yaml").Open()))
            layout.Write("canvas: { orientation: portrait }\nbackground:\n  - image: logo.png\n");

        var (exit, lines) = Run(Free, zip);

        Assert.Equal(1, exit);
        using var prepared = Free.OpenZip(zip);
        var issue = Assert.Single(prepared.Report.Issues);
        Assert.Equal((IssueSeverity.Error, "logo.png", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Equal([
            Strings.ValidateError("logo.png", issue.Message),
            Strings.ValidateSummary("neon", "portrait", 480, 1920, Strings.OneError),
        ], lines);
    }

    /// A theme is someone else's text. Printed as it is, an escape sequence in a key or in a zip entry's name could
    /// rewrite the terminal, erasing the error lines above it, say. Control characters (C0, DEL, C1) and the
    /// bidirectional overrides, which reorder what is shown, are printed as \uXXXX instead.
    [Fact]
    public void Control_characters_in_layout_yaml_are_printed_as_codes()
    {
        using var theme = new TempTheme("canvas: { orientation: landscape }\n\"\\e[1A\\e[2K\\u009B2K\\x7F\\u202Eok\\t\": 1\n");

        var (exit, lines) = Run(Free, theme.Folder);

        Assert.Equal(1, exit);
        var issue = Assert.Single(Free.Validate(theme.Folder).Issues);
        Assert.Equal((IssueSeverity.Error, "layout.yaml", 2), (issue.Severity, issue.File, issue.Line));
        var escaped = issue.Message.Replace("\u001B", "\\u001B").Replace("\u009B", "\\u009B")
            .Replace("\u007F", "\\u007F").Replace("\u202E", "\\u202E").Replace("\t", "\\u0009");
        Assert.Equal(Strings.ValidateErrorOnLine("layout.yaml", 2, escaped), lines[0]);
        Assert.Contains("\\u001B[1A\\u001B[2K\\u009B2K\\u007F\\u202Eok\\u0009", lines[0]);
        Assert.DoesNotContain(lines[0], c => char.IsControl(c) || c == '\u202E');
    }

    [Fact]
    public void Shared_report_output_preserves_line_numbers_escaping_and_invariant_dimensions()
    {
        using var culture = new CultureScope("de-DE");
        using var theme = new TempTheme("canvas: { orientation: landscape }\n\"\\e[2K\\u202Ebad\": 1\n");
        var report = Free.Validate(theme.Folder);
        var (_, lines) = Run(Free, theme.Folder);
        var issue = Assert.Single(report.Issues);
        Assert.Equal((IssueSeverity.Error, "layout.yaml", 2), (issue.Severity, issue.File, issue.Line));
        Assert.Equal(Strings.ValidateErrorOnLine("layout.yaml", 2,
            issue.Message.Replace("\u001B", "\\u001B").Replace("\u202E", "\\u202E")), lines[0]);
        Assert.Contains("\\u001B[2K\\u202Ebad", lines[0]);
        Assert.DoesNotContain(lines[0], c => char.IsControl(c) || c == '\u202E');
        Assert.Equal(2, lines.Length);
        Assert.Equal(Strings.ValidateSummary(theme.Name, "landscape", 1920, 480, Strings.OneError), lines[1]);
    }

    [Fact]
    public void Control_characters_in_a_zips_entry_names_are_printed_as_codes()
    {
        using var folder = new TempTheme("canvas: { orientation: landscape }\n");
        var zip = Path.Combine(folder.Folder, "evil.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var layout = new StreamWriter(archive.CreateEntry("neon/layout.yaml").Open()))
                layout.Write("canvas: { orientation: portrait }\n");
            archive.CreateEntry("neon/\u001b]0;title\u0007\u001b[2Klogo.png").Open().Dispose();
        }

        var (exit, lines) = Run(Free, zip);

        Assert.Equal(1, exit);
        using var prepared = Free.OpenZip(zip);
        var issue = Assert.Single(prepared.Report.Issues);
        Assert.Equal((IssueSeverity.Error, "", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Equal(
            [
                Strings.ValidateError(zip, issue.Message.Replace("\u001B", "\\u001B").Replace("\u0007", "\\u0007")),
                Strings.ValidateSummaryNoCanvas("evil", Strings.OneError),
            ],
            lines);
        Assert.Contains("neon/\\u001B]0;title\\u0007\\u001B[2Klogo.png", lines[0]);
        Assert.DoesNotContain(lines[0], char.IsControl);
    }

    [Theory]
    [InlineData("example-landscape", "landscape", 1920, 480)]
    [InlineData("example-portrait", "portrait", 480, 1920)]
    [InlineData("example-agents", "landscape", 1920, 480)]
    [InlineData("example-showcase", "landscape", 1920, 480)]
    public void The_example_themes_are_clean(string name, string orientation, int width, int height)
    {
        // With the free cost probes: whether example-agents' aurora fits the frame budget depends on the machine.
        if (name == "example-showcase" && !MediaFoundation.IsAvailable) return; // Its clip can't play there.
        var (exit, lines) = Run(Free, SourceTree.Path("themes", name));

        Assert.Equal(0, exit);
        Assert.Equal(Strings.ValidateSummary(name, orientation, width, height, Strings.NoProblemsFound), Assert.Single(lines));
    }

    [Theory]
    [InlineData]
    [InlineData("--fps", "30")]
    [InlineData("theme", "--fps")]
    [InlineData("theme", "--fps", "0")]
    [InlineData("theme", "--fps", "61")]
    [InlineData("theme", "--fps", "ten")]
    [InlineData("theme", "other")]
    [InlineData("theme", "--sink", "out")]
    public void Wrong_arguments_mean_usage(params string[] args)
    {
        var (exit, lines) = Run(Free, args);

        Assert.Null(exit);
        Assert.Empty(lines);
    }

    [Fact]
    public void Usage_shows_the_command()
    {
        Assert.Contains("marquee validate <theme-folder|zip> [--fps 1-60]", Strings.Usage);
    }

    [Fact]
    public void Its_words_come_from_the_resources()
    {
        using var theme = new TempTheme("canvas: { orientation: landscape }\nbackground:\n  - image: a.png\n");
        using var resources = SwappedResources.Pseudo();

        var (_, lines) = Run(Free, theme.Folder);

        var issue = Assert.Single(Free.Validate(theme.Folder).Issues);
        Assert.Equal((IssueSeverity.Error, "a.png", 0), (issue.Severity, issue.File, issue.Line));
        Assert.Equal(
            [
                Strings.ValidateError("a.png", issue.Message),
                Strings.ValidateSummary(theme.Name, "landscape", 1920, 480, Strings.OneError),
            ],
            lines);
    }

    [Fact]
    public void A_theme_name_is_found_where_marquee_run_finds_it()
    {
        using var root = new TempTheme("");
        const string name = "portrait";
        root.AddFile($"{name}/layout.yaml", "canvas: { orientation: portrait }\n");
        // TryLocate runs import recovery on every root, so even the parent must belong to this test.
        var locator = new ThemeLocator([root.Folder], root.Folder);

        using var console = new ConsoleCapture();
        var exit = ValidateCommand.Run([name], Free, locator);

        Assert.Equal(0, exit);
        Assert.Equal(Strings.ValidateSummary(name, "portrait", 480, 1920,
            Strings.NoProblemsFound) + Environment.NewLine, console.Out);
    }

    [Fact]
    public void A_name_found_nowhere_says_where_it_looked()
    {
        using var root = new TempTheme("");
        var locator = new ThemeLocator([Path.Combine(root.Folder, "marquee-no-themes-here")], root.Folder);

        using var console = new ConsoleCapture();
        var exit = ValidateCommand.Run(["no-such-theme-4f2a"], Free, locator);

        Assert.Equal(1, exit);
        Assert.Contains("marquee-no-themes-here", console.Out);
    }

    /// Elevated, extracting a zip into %TEMP%, a folder the user's unelevated programs control, would let a junction
    /// placed there mid-extraction send an administrator's writes anywhere. So a zip is refused, with what to do instead.
    [Fact]
    public void An_elevated_validate_refuses_a_zip_and_unpacks_nothing()
    {
        using var resources = SwappedResources.Pseudo();
        using var folder = new TempTheme("canvas: { orientation: landscape }\n");
        var zip = Path.Combine(folder.Folder, "neon.ZIP");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var layout = new StreamWriter(archive.CreateEntry("neon/layout.yaml").Open()))
            layout.Write("canvas: { orientation: portrait }\n");

        using var console = new ConsoleCapture();
        var exit = ValidateCommand.Run([zip], Free, new ThemeLocator([], Environment.CurrentDirectory), isElevated: () => true);

        Assert.Equal(1, exit);
        Assert.Equal("", console.Out);
        Assert.Equal(Strings.ValidateZipElevated + Environment.NewLine, console.Error);
    }

    [Fact]
    public void An_elevated_validate_still_checks_a_folder()
    {
        using var theme = new TempTheme("canvas: { orientation: portrait }\n");

        using var console = new ConsoleCapture();
        var exit = ValidateCommand.Run([theme.Folder], Free, new ThemeLocator([], Environment.CurrentDirectory), isElevated: () => true);

        Assert.Equal(0, exit);
        Assert.Equal(Strings.ValidateSummary(theme.Name, "portrait", 480, 1920,
            Strings.NoProblemsFound) + Environment.NewLine, console.Out);
    }

    [Theory]
    [InlineData(IssueSeverity.Error, 0)]
    [InlineData(IssueSeverity.Error, 7)]
    [InlineData(IssueSeverity.Warning, 0)]
    [InlineData(IssueSeverity.Warning, 7)]
    public void Report_lines_use_the_resource_for_their_severity_and_location(IssueSeverity severity, int line)
    {
        using var resources = SwappedResources.Pseudo();
        var issue = new ThemeIssue(severity, "layout.yaml", line, "diagnostic payload");
        var expected = (severity, line) switch
        {
            (IssueSeverity.Error, > 0) => Strings.ValidateErrorOnLine("layout.yaml", line, "diagnostic payload"),
            (IssueSeverity.Error, _) => Strings.ValidateError("layout.yaml", "diagnostic payload"),
            (_, > 0) => Strings.ValidateWarningOnLine("layout.yaml", line, "diagnostic payload"),
            _ => Strings.ValidateWarning("layout.yaml", "diagnostic payload"),
        };
        Assert.Equal(expected, ThemeReportOutput.Line(issue, "theme-folder"));
    }
}
