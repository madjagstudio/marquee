using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Model.Tests.TestSupport;

namespace Marquee.Editor.Model.Tests;

public class ThemeExportTests
{
    const string Layout = "canvas: { orientation: landscape }\n";
    const string ShaderLayout = Layout + "background:\n  - shader: glow.sksl\n    uniforms: { glow: 1 }\n";
    const string Shader = "half4 main(float2 p) { return half4(0, 0, 0, 1); }";
    static ThemeValidator Validator(ThemeLimits? limits = null) =>
        new((_, _, _) => TimeSpan.Zero, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), limits ?? ThemeLimits.Default);

    static string TextReference(string path) => Layout +
        $"widgets:\n  - {{ type: text, at: [0, 0], size: [200, 40], text: '{path}' }}\n";

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void Export_holds_source_asset_and_destination_folders_until_publication_finishes(int identityError)
    {
        using var root = new TempFolder();
        var source = Directory.CreateDirectory(root.Combine("source")).FullName;
        var assets = Directory.CreateDirectory(Path.Combine(source, "assets")).FullName;
        var output = Directory.CreateDirectory(root.Combine("output")).FullName;
        var layout = ShaderLayout.Replace("glow.sksl", "assets/glow.sksl");
        File.WriteAllText(Path.Combine(source, "layout.yaml"), layout);
        File.WriteAllText(Path.Combine(assets, "glow.sksl"), Shader);
        var checks = 0;
        var validator = new ThemeValidator((_, _, _) =>
        {
            foreach (var folder in new[] { assets, source, output })
            {
                Assert.Throws<IOException>(() => Directory.Move(folder, folder + "-moved"));
                var error = Assert.Throws<IOException>(() => Directory.Delete(folder));
                Assert.Equal(32, error.HResult & 0xFFFF); // Sharing violation, not merely a nonempty directory.
            }
            checks++;
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);

        var export = new ThemeExport(validator, () => false) { QueryIdentity = EditorNativeTests.Reader(identityError) };
        var report = export.Write(source, layout, Path.Combine(output, "theme.zip"));

        Assert.Equal(0, report.Errors);
        Assert.True(checks > 0);
        using (var archive = ZipFile.OpenRead(Path.Combine(output, "theme.zip")))
            Assert.NotNull(archive.GetEntry("assets/glow.sksl"));
        foreach (var folder in new[] { assets, source, output })
        {
            Directory.Move(folder, folder + "-moved");
            Assert.True(Directory.Exists(folder + "-moved"));
            Directory.Delete(folder + "-moved", recursive: true);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(87)]
    public void Overwrite_uses_legacy_identity_when_FileIdInfo_is_unsupported(int identityError)
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        var path = output.Combine("existing.zip");
        File.WriteAllText(path, "old archive");
        var before = Snapshot(source.Folder);
        var export = new ThemeExport(Validator(), () => false) { QueryIdentity = EditorNativeTests.Reader(identityError) };

        Assert.Equal(0, export.Write(source.Folder, Layout, path, overwrite: true).Errors);

        using var archive = ZipFile.OpenRead(path);
        using var reader = new StreamReader(Assert.Single(archive.Entries).Open());
        Assert.Equal(Layout, reader.ReadToEnd());
        Assert.Equal(before, Snapshot(source.Folder));
        Assert.Equal([path], Directory.GetFiles(output.Path));
    }

    [Fact]
    public void Read_only_referenced_assets_can_be_exported()
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        var file = Assets.Png(Path.Combine(source.Folder, "image.png"));
        File.SetAttributes(file, FileAttributes.ReadOnly);
        var zip = output.Combine("theme.zip");
        var report = new ThemeExport(Validator(), () => false).Write(source.Folder,
            Layout + "background:\n  - image: image.png\n", zip);
        Assert.Equal(0, report.Errors);
        using var archive = ZipFile.OpenRead(zip);
        Assert.NotNull(archive.GetEntry("image.png"));
        File.SetAttributes(file, FileAttributes.Normal);
    }

    [Fact]
    public void Minimal_export_round_trips_without_unused_files_or_source_changes()
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        File.WriteAllText(Path.Combine(source.Folder, "notes.txt"), "do not share");
        var before = Snapshot(source.Folder);
        var path = output.Combine("neon.zip");
        var validator = Validator();
        var report = new ThemeExport(validator, () => false).Write(source.Folder, Layout, path);
        Assert.Equal(0, report.Errors);
        Assert.Equal(Path.GetFileName(source.Folder), report.Name);
        using (var archive = ZipFile.OpenRead(path))
            Assert.Equal(["layout.yaml"], archive.Entries.Select(e => e.FullName));
        using var prepared = validator.OpenZip(path);
        Assert.NotNull(prepared.Folder);
        Assert.Equal(before, Snapshot(source.Folder));
        Assert.Equal([path], Directory.GetFiles(output.Path));
    }

    [Fact]
    public void Current_text_selects_nested_assets_with_case_slash_and_dot_variants()
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        Assets.Png(Path.Combine(source.Folder, "images", "logo.png"));
        Assets.Png(Path.Combine(source.Folder, "images", "unused.png"));
        File.WriteAllText(Path.Combine(source.Folder, "notes.txt"), "a coincidental text reference");
        File.WriteAllText(Path.Combine(source.Folder, "old.zip"), "archive");
        File.WriteAllText(Path.Combine(source.Folder, "layout.yaml.bak"), "backup");
        Directory.CreateDirectory(Path.Combine(source.Folder, ".git"));
        File.WriteAllText(Path.Combine(source.Folder, ".git", "config"), "private");
        var yaml = Layout + "widgets:\n" +
            "  - type: group\n    at: [0, 0]\n    size: [300, 100]\n    children:\n" +
            "      - { type: image, at: [0, 0], size: [10, 10], src: './Images\\LOGO.png' }\n" +
            "      - { type: image, at: [20, 0], size: [10, 10], src: images/logo.png }\n" +
            "  - { type: text, at: [0, 100], size: [200, 40], text: notes.txt }\n" +
            "# images/unused.png\n";
        var before = Snapshot(source.Folder);
        var path = output.Combine("export.zip");
        var report = new ThemeExport(Validator(), () => false).Write(source.Folder, yaml, path);
        Assert.Equal(0, report.Errors);
        using var archive = ZipFile.OpenRead(path);
        Assert.Equal(["images/logo.png", "layout.yaml", "notes.txt"],
            archive.Entries.Select(e => e.FullName.ToLowerInvariant()).Order());
        using var reader = new StreamReader(archive.GetEntry("layout.yaml")!.Open());
        Assert.Equal(yaml, reader.ReadToEnd());
        Assert.Equal(before, Snapshot(source.Folder));
    }

    [Theory]
    [InlineData("hidden.txt", FileAttributes.Hidden)]
    [InlineData("system.txt", FileAttributes.System)]
    [InlineData(".private/data.txt", FileAttributes.Normal)]
    [InlineData("old.zip", FileAttributes.Normal)]
    [InlineData("layout.yaml.bak", FileAttributes.Normal)]
    [InlineData("data.tmp", FileAttributes.Normal)]
    public void Referenced_excluded_files_are_refused(string relative, FileAttributes attributes)
    {
        using var source = new TempFolder();
        using var output = new TempFolder();
        var file = source.Combine(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "private");
        File.SetAttributes(file, attributes);
        var report = new ThemeExport(Validator(), () => false)
            .Write(source.Path, TextReference(relative), output.Combine("out.zip"));
        var issue = Assert.Single(report.Issues);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal(relative, issue.File);
        Assert.Contains(relative, issue.Message);
        Assert.Contains(relative.EndsWith(".zip") ? "archive" : relative.EndsWith(".bak") || relative.EndsWith(".tmp") ? "temporary" : "hidden",
            issue.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(output.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Source_links_and_linked_ancestors_are_refused(bool ancestor)
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        using var elsewhere = new TempFolder();
        File.WriteAllText(elsewhere.Combine("data.txt"), "private");
        var link = Path.Combine(source.Folder, "linked");
        Links.MakeJunction(link, elsewhere.Path);
        try
        {
            var ex = Assert.Throws<ThemeSharingException>(() => new ThemeExport(Validator(), () => false)
                .Write(ancestor ? link : source.Folder, TextReference(ancestor ? "data.txt" : "linked/data.txt"),
                    output.Combine("out.zip")));
            Assert.Equal(ThemeSharingFailure.UnsafePath, ex.Failure);
            Assert.Empty(Directory.GetFiles(output.Path));
            Assert.Equal("private", File.ReadAllText(elsewhere.Combine("data.txt")));
        }
        finally { Links.RemoveJunction(link); }
    }

    [Theory]
    [InlineData("canvas: [\n")]
    [InlineData("canvas: { orientation: sideways }\n")]
    [InlineData("canvas: { orientation: landscape }\nbackground:\n  - image: missing.png\n")]
    public void Invalid_layout_or_missing_asset_returns_problems_and_keeps_existing_output(string yaml)
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        var path = output.Combine("old.zip");
        File.WriteAllText(path, "old bytes");
        var report = new ThemeExport(Validator(), () => false).Write(source.Folder, yaml, path, overwrite: true);
        Assert.True(report.Errors > 0);
        Assert.Equal(Path.GetFileName(source.Folder), report.Name);
        Assert.Equal("old bytes", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(output.Path));
        Assert.Equal(Layout, source.Text);
    }

    [Fact]
    public void Malformed_yaml_uses_the_existing_parser_diagnostic()
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        const string yaml = "canvas: [\n";
        var expected = Assert.Throws<Marquee.Core.Themes.Editing.LayoutEditException>(() => UnusedFiles.List(source.Folder, yaml));
        var report = new ThemeExport(Validator(), () => false).Write(source.Folder, yaml, output.Combine("out.zip"));
        var issue = Assert.Single(report.Issues);
        Assert.Equal(expected.Reason, issue.Message);
        Assert.Equal(expected.Line, issue.Line);
        Assert.Empty(Directory.GetFiles(output.Path));
    }

    [Fact]
    public void Locked_source_fails_without_replacing_the_destination()
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        var file = Assets.Png(Path.Combine(source.Folder, "image.png"));
        var path = output.Combine("old.zip");
        File.WriteAllText(path, "old bytes");
        using var held = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Throws<ThemeSharingException>(() => new ThemeExport(Validator(), () => false)
            .Write(source.Folder, Layout + "background:\n  - image: image.png\n", path, true));
        Assert.Equal("old bytes", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(output.Path));
    }

    [Fact]
    public void Existing_output_requires_explicit_overwrite()
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        var path = output.Combine("old.zip");
        File.WriteAllText(path, "old bytes");
        var exporter = new ThemeExport(Validator(), () => false);
        var ex = Assert.Throws<ThemeSharingException>(() => exporter.Write(source.Folder, Layout, path));
        Assert.Equal(ThemeSharingFailure.AlreadyExists, ex.Failure);
        Assert.Equal("old bytes", File.ReadAllText(path));
        Assert.Equal(0, exporter.Write(source.Folder, Layout, path, true).Errors);
        using var archive = ZipFile.OpenRead(path);
        Assert.Single(archive.Entries);
    }

    [Theory]
    [InlineData("layout.yaml")]
    [InlineData("data.txt")]
    public void Output_cannot_alias_a_source_file(string file)
    {
        using var source = TempTheme.With(Layout);
        File.WriteAllText(Path.Combine(source.Folder, "data.txt"), "original");
        var before = Snapshot(source.Folder);
        var ex = Assert.Throws<ThemeSharingException>(() => new ThemeExport(Validator(), () => false)
            .Write(source.Folder, TextReference("data.txt"), Path.Combine(source.Folder, ".", file.ToUpperInvariant()), true));
        Assert.Equal(ThemeSharingFailure.UnsafePath, ex.Failure);
        Assert.Equal(before, Snapshot(source.Folder));
    }

    [Theory]
    [InlineData("layout.yaml", 0)]
    [InlineData("data.txt", 0)]
    [InlineData("layout.yaml", 50)]
    [InlineData("data.txt", 50)]
    public void Output_cannot_be_a_hard_link_to_a_source_file(string file, int identityError)
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        File.WriteAllText(Path.Combine(source.Folder, "data.txt"), "original");
        var path = output.Combine("alias.zip");
        Assert.True(CreateHardLink(path, Path.Combine(source.Folder, file), IntPtr.Zero));
        var before = Snapshot(source.Folder);
        var ex = Assert.Throws<ThemeSharingException>(() => new ThemeExport(Validator(), () => false) { QueryIdentity = EditorNativeTests.Reader(identityError) }
            .Write(source.Folder, TextReference("data.txt"), path, true));
        Assert.Equal(ThemeSharingFailure.UnsafePath, ex.Failure);
        Assert.Equal(before, Snapshot(source.Folder));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source.Folder, file)), File.ReadAllBytes(path));
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateHardLinkW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CreateHardLink(string path, string existing, IntPtr attributes);

    [Theory]
    [InlineData("layout.yaml.")]
    [InlineData("layout.yaml ")]
    [InlineData("layout.yaml:archive")]
    public void Ambiguous_Windows_destination_names_are_refused(string file)
    {
        using var source = TempTheme.With(Layout);
        var ex = Assert.Throws<ThemeSharingException>(() => new ThemeExport(Validator(), () => false)
            .Write(source.Folder, Layout, Path.Combine(source.Folder, file), true));
        Assert.Equal(ThemeSharingFailure.UnsafePath, ex.Failure);
        Assert.Equal(Layout, source.Text);
    }

    [Fact]
    public void Warnings_are_preserved_and_do_not_block_publication()
    {
        using var source = TempTheme.With(ShaderLayout);
        using var output = new TempFolder();
        File.WriteAllText(Path.Combine(source.Folder, "glow.sksl"), Shader);
        var validator = Validator();
        var path = output.Combine("out.zip");
        var report = new ThemeExport(validator, () => false).Write(source.Folder, ShaderLayout, path);
        Assert.Equal(0, report.Errors);
        Assert.Equal(1, report.Warnings);
        using var prepared = validator.OpenZip(path);
        Assert.Equal(prepared.Report.Issues, report.Issues);
    }

    [Fact]
    public void A_collision_during_validation_does_not_replace_the_new_destination()
    {
        using var source = TempTheme.With(ShaderLayout);
        using var output = new TempFolder();
        File.WriteAllText(Path.Combine(source.Folder, "glow.sksl"), Shader);
        var path = output.Combine("out.zip");
        var validator = new ThemeValidator((_, _, _) =>
        {
            File.WriteAllText(path, "arrived during validation");
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        var ex = Assert.Throws<ThemeSharingException>(() => new ThemeExport(validator, () => false)
            .Write(source.Folder, ShaderLayout, path));
        Assert.Equal(ThemeSharingFailure.AlreadyExists, ex.Failure);
        Assert.Equal("arrived during validation", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(output.Path));
    }

    [Fact]
    public void Failed_publication_keeps_the_old_output_and_removes_temporary_files()
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        var path = output.Combine("old.zip");
        File.WriteAllText(path, "old bytes");
        using (var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var ex = Assert.Throws<ThemeSharingException>(() => new ThemeExport(Validator(), () => false)
                .Write(source.Folder, Layout, path, true));
            Assert.True(ex.Failure is ThemeSharingFailure.InUse or ThemeSharingFailure.Io, ex.ToString());
        }
        Assert.Equal("old bytes", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(output.Path));
    }

    [Fact]
    public void Unreferenced_hidden_files_and_links_are_not_followed_or_shipped()
    {
        using var source = new TempFolder();
        using var output = new TempFolder();
        using var elsewhere = new TempFolder();
        File.WriteAllText(source.Combine("hidden.txt"), "private");
        File.SetAttributes(source.Combine("hidden.txt"), FileAttributes.Hidden);
        var link = source.Combine("linked");
        Links.MakeJunction(link, elsewhere.Path);
        try
        {
            var path = output.Combine("out.zip");
            Assert.Equal(0, new ThemeExport(Validator(), () => false).Write(source.Path, Layout, path).Errors);
            using var archive = ZipFile.OpenRead(path);
            Assert.Equal("layout.yaml", Assert.Single(archive.Entries).FullName);
        }
        finally { Links.RemoveJunction(link); }
    }

    [Fact]
    public void Elevation_is_refused_before_touching_paths()
    {
        var ex = Assert.Throws<ThemeSharingException>(() => new ThemeExport(Validator(), () => true)
            .Write("\0", Layout, "\0"));
        Assert.Equal(ThemeSharingFailure.Elevated, ex.Failure);
    }

    [Theory]
    [InlineData(32, 10000, 10)]
    [InlineData(10000, 64, 10)]
    [InlineData(10000, 10000, 1)]
    public void Copy_limits_refuse_output(long fileLimit, long totalLimit, int files)
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        File.WriteAllText(Path.Combine(source.Folder, "data.txt"), new string('x', 128));
        var report = new ThemeExport(Validator(new(fileLimit, totalLimit, files, 100)), () => false)
            .Write(source.Folder, TextReference("data.txt"), output.Combine("out.zip"));
        Assert.True(report.Errors > 0);
        Assert.Empty(Directory.GetFiles(output.Path));
    }

    [Fact]
    public void Streaming_is_bounded_even_when_the_stream_understates_its_length()
    {
        using var input = new UnderstatedStream(new byte[100000]);
        using var output = new MemoryStream();
        Assert.Throws<FileTooLargeException>(() => ThemeExport.CopyBounded(input, output, 50000, "asset"));
        Assert.True(output.Length <= 50000);
    }

    sealed class UnderstatedStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override long Length => 1;
    }

    [Fact]
    public void Highly_compressible_files_remain_importable()
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        File.WriteAllText(Path.Combine(source.Folder, "data.txt"), new string('x', 1000000));
        var validator = Validator();
        var path = output.Combine("out.zip");
        Assert.Equal(0, new ThemeExport(validator, () => false).Write(source.Folder, TextReference("data.txt"), path).Errors);
        using var prepared = validator.OpenZip(path);
        Assert.NotNull(prepared.Folder);
        using var archive = ZipFile.OpenRead(path);
        Assert.All(archive.Entries, e => Assert.Equal(e.Length, e.CompressedLength));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1000, true)]
    public void Archive_headers_count_toward_the_importers_total_limit(int overhead, bool succeeds)
    {
        using var source = TempTheme.With(Layout);
        using var output = new TempFolder();
        var validator = Validator(new(10000, Encoding.UTF8.GetByteCount(Layout) + overhead, 10, 100));
        var path = output.Combine("out.zip");
        var report = new ThemeExport(validator, () => false).Write(source.Folder, Layout, path);
        Assert.Equal(succeeds, report.Errors == 0);
        Assert.Equal(succeeds, File.Exists(path));
        if (succeeds)
        {
            using var prepared = validator.OpenZip(path);
            Assert.NotNull(prepared.Folder);
        }
        else Assert.Empty(Directory.GetFiles(output.Path));
    }

    static string[] Snapshot(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
        .Order().Select(p => Path.GetRelativePath(folder, p) + ":" + Convert.ToBase64String(File.ReadAllBytes(p))).ToArray();
}
