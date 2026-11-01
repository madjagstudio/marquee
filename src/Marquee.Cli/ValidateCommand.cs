using System.Globalization;
using static ThemeReportOutput;
using Marquee.Core.Processes;
using Marquee.Core.Themes;
using Marquee.Core.Themes.Validation;
using Marquee.Host;

/// `marquee validate <theme-folder|zip> [--fps N]`: every problem in a theme, one a line as `file:line: error: …`,
/// sorted by file then line, then a summary naming the orientation and size the theme targets. Exits 0 with no errors
/// (warnings allowed) and 1 with any. Needs no config.yaml, screen or providers: a theme's author runs it before
/// sharing, and the gallery before installing.
static class ValidateCommand
{
    /// Null means the arguments were wrong and the caller should print usage.
    public static int? Run(string[] args) =>
        Run(args, ThemeValidator.Default, ThemeLocator.Default, ProcessElevation.IsCurrentProcessElevated);

    /// `locator` finds a theme given by name, as `marquee run` and config.yaml do. `isElevated` is asked only for a zip; with
    /// none, as in most tests, Marquee counts as not elevated.
    internal static int? Run(string[] args, ThemeValidator validator, ThemeLocator locator, Func<bool>? isElevated = null)
    {
        if (args is not [var path, .. var options] || path.StartsWith("--", StringComparison.Ordinal)) return null;

        int? fps = null;
        for (var i = 0; i < options.Length; i++)
        {
            var value = i + 1 < options.Length ? options[i + 1] : null;
            switch (options[i])
            {
                case "--fps" when Integer(value) is { } f && f is >= 1 and <= CanvasSpec.MaxFps: fps = f; i++; break;
                default: return null;
            }
        }

        // A path is validated as given. A bare name that isn't a folder or zip here is looked up the way `marquee run`
        // finds a theme by name; one found nowhere is reported with where it was looked for.
        var target = path;
        if (IsBareName(path) && !File.Exists(path) && !Directory.Exists(path))
        {
            if (!locator.TryLocate(path, out var folder, out var notFound))
            {
                Console.WriteLine(Strings.ValidateError(Printable(path), Printable(notFound)));
                Console.WriteLine(Strings.ValidateSummaryNoCanvas(Printable(path), Strings.OneError));
                return 1;
            }

            target = folder;
        }

        // A zip is unpacked into %TEMP%, a folder the user's unelevated programs control, where a junction placed while it
        // unpacks could send an administrator's writes anywhere. A folder is only read, so it is checked either way.
        if (string.Equals(Path.GetExtension(target), ".zip", StringComparison.OrdinalIgnoreCase) && isElevated?.Invoke() == true)
        {
            Console.Error.WriteLine(Strings.ValidateZipElevated);
            return 1;
        }

        var report = validator.Validate(target, fps);
        ThemeReportOutput.Write(report, path);
        return report.Errors > 0 ? 1 : 0;
    }

    /// A theme name rather than a path: no folder separator and not a drive or `.`/`..`.
    static bool IsBareName(string text) =>
        text.IndexOfAny(['/', '\\']) < 0 && !Path.IsPathRooted(text) && text is not ("." or "..");

    static int? Integer(string? text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
}
