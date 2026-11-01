using Marquee.Core.Tests.TestSupport;
using SkiaSharp;
using static Marquee.Core.Tests.TestSupport.Validations;

namespace Marquee.Core.Tests;

/// Counting decoder threads only means something while no other test starts or stops players, so these run alone.
[CollectionDefinition(nameof(ValidatorThreadTests), DisableParallelization = true)]
public sealed class ValidatorThreadCollection;

/// Loading a video layer starts its player's decode thread. `marquee validate` loads the theme the way `marquee run`
/// does, and must stop every one before it returns, or the gallery would leave a thread running per clip it checked.
[Collection(nameof(ValidatorThreadTests))]
public class ValidatorThreadTests
{
    const string DecoderThread = "Marquee video decoder";

    static string[] Extractions() => Directory.GetDirectories(Path.GetTempPath(), "marquee-validate-*")
        .OrderBy(p => p, StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Zip_validation_stops_video_threads_before_returning_and_cleans_up(bool retain, bool invalid)
    {
        using var temp = new TempFolder();
        var path = temp.File("theme.zip");
        var layout = "canvas: { orientation: landscape }\nbackground:\n  - video: a.gif\n  - video: b.gif\n";
        if (invalid) layout += "  - image: missing.png\n";
        var gif = GifWriter.Write(16, 4, [SKColors.Red, SKColors.Lime],
            GifFrame.Solid(SKRectI.Create(16, 4), 0, 10), GifFrame.Solid(SKRectI.Create(16, 4), 1, 10));
        Zips.Write(path, ("neon/layout.yaml", layout), ("neon/a.gif", gif), ("neon/b.gif", gif));
        var before = NamedThreads.Count(DecoderThread);
        var folders = Extractions();
        var validator = Validator();

        if (retain)
        {
            using var prepared = validator.OpenZip(path);
            Assert.Equal(invalid ? 1 : 0, prepared.Report.Errors);
            Assert.Equal(!invalid, prepared.Folder is not null);
            Assert.Equal(before, NamedThreads.Count(DecoderThread));
        }
        else
        {
            Assert.Equal(invalid ? 1 : 0, validator.Validate(path).Errors);
            Assert.Equal(before, NamedThreads.Count(DecoderThread));
        }
        Assert.Equal(folders, Extractions());
    }

    [Theory]
    [InlineData("duplicate", false)]
    [InlineData("duplicate", true)]
    [InlineData("file-first", false)]
    [InlineData("file-first", true)]
    [InlineData("directory-first", false)]
    [InlineData("directory-first", true)]
    [InlineData("checksum", false)]
    [InlineData("checksum", true)]
    public void Partial_extractions_are_deleted_even_when_no_folder_is_exposed(string damage, bool retain)
    {
        using var temp = new TempFolder();
        var path = temp.File("theme.zip");
        const string layout = "canvas: { orientation: landscape }\n";
        (string, object?)[] extra = damage switch
        {
            "duplicate" => [("layout.yaml", layout)],
            "file-first" => [("assets", "file"), ("assets/", null)],
            "directory-first" => [("assets/", null), ("assets", "file")],
            _ => [],
        };
        Zips.Write(path, [("layout.yaml", layout), .. extra]);
        if (damage == "checksum")
        {
            // Keep compressed bytes intact but declare the wrong uncompressed size.
            Zips.Understate(path, 1);
        }
        var before = Extractions();
        var validator = Validator();
        if (retain)
        {
            using var prepared = validator.OpenZip(path);
            Assert.True(prepared.Report.Errors > 0);
            Assert.Null(prepared.Folder);
            prepared.Dispose(); // repeated disposal is harmless, including partial extraction
        }
        else Assert.True(validator.Validate(path).Errors > 0);
        Assert.Equal(before, Extractions());
    }

    [Fact]
    public void Validating_a_video_theme_leaves_no_decoder_thread_running()
    {
        using var folder = new TempTheme("canvas: { orientation: landscape }\nbackground:\n  - video: a.gif\n  - video: b.gif\n");
        var gif = GifWriter.Write(16, 4, [SKColors.Red, SKColors.Lime, SKColors.Blue],
            GifFrame.Solid(SKRectI.Create(16, 4), 0, 10), GifFrame.Solid(SKRectI.Create(16, 4), 1, 10), GifFrame.Solid(SKRectI.Create(16, 4), 2, 10));
        folder.AddFile("a.gif", gif);
        folder.AddFile("b.gif", gif);
        var before = NamedThreads.Count(DecoderThread);

        // The count sees a loaded theme's players, so it would see any that validating left behind.
        using (folder.Load())
            Assert.True(Wait.Until(() => NamedThreads.Count(DecoderThread) == before + 2), "the players' threads weren't seen");
        Assert.True(Wait.Until(() => NamedThreads.Count(DecoderThread) == before));

        var report = Validate(folder.Folder);

        Assert.Empty(report.Issues);
        Assert.Equal(before, NamedThreads.Count(DecoderThread));
    }
}
