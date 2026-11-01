using System.Globalization;
using System.Text;
using Marquee.Core.Themes.Validation;

/// Shared validation output for validate and theme sharing. Untrusted names and diagnostics are always escaped.
static class ThemeReportOutput
{
    public static void Write(ThemeReport report, string path)
    {
        foreach (var issue in report.Issues) Console.WriteLine(Line(issue, path));
        Console.WriteLine(Summary(report));
    }

    /// An issue about the theme as a whole is shown on the path as it was given.
    public static string Line(ThemeIssue issue, string path)
    {
        var file = Printable(issue.File.Length > 0 ? issue.File : path);
        var message = Printable(issue.Message);
        return (issue.Severity, issue.Line) switch
        {
            (IssueSeverity.Error, > 0) => Strings.ValidateErrorOnLine(file, issue.Line, message),
            (IssueSeverity.Error, _) => Strings.ValidateError(file, message),
            (_, > 0) => Strings.ValidateWarningOnLine(file, issue.Line, message),
            _ => Strings.ValidateWarning(file, message),
        };
    }

    public static string Summary(ThemeReport report)
    {
        var errors = report.Errors switch { 0 => null, 1 => Strings.OneError, var n => Strings.ManyErrors(n) };
        var warnings = report.Warnings switch { 0 => null, 1 => Strings.OneWarning, var n => Strings.ManyWarnings(n) };
        var counts = (errors, warnings) switch
        {
            (null, null) => Strings.NoProblemsFound,
            ({ } e, { } w) => Strings.ErrorsAndWarnings(e, w),
            _ => errors ?? warnings!,
        };

        var name = Printable(report.Name);
        if (report.Canvas is not { } canvas) return Strings.ValidateSummaryNoCanvas(name, counts);
        // The orientation is layout.yaml's own word for it, as the author wrote it, so it isn't translated.
        var orientation = canvas.Orientation.ToString().ToLowerInvariant();
        return Strings.ValidateSummary(name, orientation, canvas.Size.Width, canvas.Size.Height, counts);
    }

    /// A theme is someone else's text, and what validate prints quotes it: layout.yaml's keys and values, a zip's entry
    /// names. Printed as they are, control characters (C0, DEL and C1, which include the terminal's escape sequences)
    /// could rewrite the terminal, erasing the error lines above them, say, and the bidirectional overrides reorder
    /// what is shown. Each is printed as \uXXXX instead.
    public static string Printable(string text)
    {
        if (!text.Any(Hidden)) return text;
        var printable = new StringBuilder(text.Length + 16);
        foreach (var c in text)
        {
            if (Hidden(c)) printable.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}");
            else printable.Append(c);
        }

        return printable.ToString();
    }

    static bool Hidden(char c) => char.IsControl(c) || c is (>= '‪' and <= '‮') or (>= '⁦' and <= '⁩');

}
