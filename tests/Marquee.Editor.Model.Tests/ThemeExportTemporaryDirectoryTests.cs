using Marquee.Core.Themes.Validation;
using Marquee.Editor.Model.Tests.TestSupport;

namespace Marquee.Editor.Model.Tests;

// Environment variables are process-wide; no other test may create temp folders while this test changes them.
[CollectionDefinition("Temporary directory", DisableParallelization = true)]
public class TemporaryDirectoryCollection { }

[Collection("Temporary directory")]
public class ThemeExportTemporaryDirectoryTests
{
    [Fact]
    public void A_junctioned_temp_directory_can_stage_an_export()
    {
        const string layout = "canvas: { orientation: landscape }\n";
        using var source = TempTheme.With(layout);
        using var output = new TempFolder();
        using var storage = new TempFolder();
        var link = output.Combine("temp-link");
        Links.MakeJunction(link, storage.Path);
        var oldTemp = Environment.GetEnvironmentVariable("TEMP");
        var oldTmp = Environment.GetEnvironmentVariable("TMP");
        try
        {
            Environment.SetEnvironmentVariable("TEMP", link);
            Environment.SetEnvironmentVariable("TMP", link);
            Assert.Equal(link, Path.TrimEndingDirectorySeparator(Path.GetTempPath()));
            var validator = new ThemeValidator((_, _, _) => TimeSpan.Zero,
                (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
            var zip = output.Combine("theme.zip");
            Assert.Equal(0, new ThemeExport(validator, () => false).Write(source.Folder, layout, zip).Errors);
            Assert.Equal(0, validator.Validate(zip).Errors);
            Assert.Empty(Directory.GetFileSystemEntries(storage.Path));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", oldTemp);
            Environment.SetEnvironmentVariable("TMP", oldTmp);
            Links.RemoveJunction(link);
        }
    }
}
