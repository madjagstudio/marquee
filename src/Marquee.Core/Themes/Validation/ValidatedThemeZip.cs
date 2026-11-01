namespace Marquee.Core.Themes.Validation;

/// Owns the exact files checked by ThemeValidator.OpenZip. Copy Folder's contents before disposing this result;
/// disposal removes the temporary extraction, including files from a refused or partially extracted archive.
public sealed class ValidatedThemeZip : IDisposable
{
    readonly ThemeZip? _zip;

    internal ValidatedThemeZip(ThemeReport report, ThemeZip? zip)
    {
        Report = report;
        _zip = zip;
        Folder = report.Errors == 0 ? zip?.ThemeFolder : null;
    }

    public ThemeReport Report { get; }

    public string? Folder { get; }

    public void Dispose() => _zip?.Dispose();
}
