using Marquee.Host.Tests.TestSupport;

namespace Marquee.Host.Tests;

public sealed class ThemeCatalogTests : IDisposable
{
    readonly TempDir _dir = new();

    string User => _dir.File("user");

    string Installed => _dir.File("installed");

    void Theme(string folder, string name) => _dir.Write(Path.Combine(folder, name, "layout.yaml"), "canvas: {}\n");

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Import_work_folders_are_never_themes_even_with_a_layout()
    {
        Theme("user", ".marquee-import-abandoned");
        Theme("user", "real");
        Assert.Equal(["real"], ThemeCatalog.List([User])[0].Select(t => t.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Catalog_recovers_a_backup_or_keeps_a_published_replacement(bool published)
    {
        var work = Path.Combine("user", ".marquee-import-" + Guid.NewGuid().ToString("N"));
        Theme(work, "backup");
        Theme(work, "staged");
        _dir.Write(Path.Combine(work, "destination"), "mine");
        if (published) _dir.Write(Path.Combine("user", "mine", "layout.yaml"), "new layout");
        var theme = Assert.Single(ThemeCatalog.List([User])[0]);
        Assert.Equal("mine", theme.Name);
        Assert.Equal(published ? "new layout" : "canvas: {}\n", File.ReadAllText(Path.Combine(theme.Folder, "layout.yaml")));
        Assert.False(Directory.Exists(_dir.File(work)));
        Assert.Single(ThemeCatalog.List([User])[0]);
    }

    [Fact]
    public void Lookup_recovers_before_the_engine_resolves_its_active_theme()
    {
        var work = Path.Combine("user", ".marquee-import-" + Guid.NewGuid().ToString("N"));
        Theme(work, "backup");
        _dir.Write(Path.Combine(work, "destination"), "mine");
        var locator = new ThemeLocator([User], Installed);
        Assert.True(locator.TryLocate("mine", out var found, out _));
        Assert.Equal(Path.Combine(User, "mine"), found);
        Assert.False(Directory.Exists(_dir.File(work)));
    }

    [Fact]
    public void Catalog_removes_orphaned_staging_without_a_backup()
    {
        var work = Path.Combine("user", ".marquee-import-" + Guid.NewGuid().ToString("N"));
        Theme(work, "staged");
        Assert.Empty(ThemeCatalog.List([User])[0]);
        Assert.False(Directory.Exists(_dir.File(work)));
    }

    [Fact]
    public void Each_folder_lists_its_themes_by_name_in_the_order_the_folders_come()
    {
        Theme("user", "zebra");
        Theme("user", "Aurora");
        Theme("installed", "example-portrait");
        Theme("installed", "example-landscape");

        var groups = ThemeCatalog.List([User, Installed]);

        Assert.Equal(2, groups.Count);
        Assert.Equal(["Aurora", "zebra"], groups[0].Select(theme => theme.Name));
        Assert.Equal(["example-landscape", "example-portrait"], groups[1].Select(theme => theme.Name));
        Assert.Equal(Path.Combine(User, "Aurora"), groups[0][0].Folder);
    }

    [Fact]
    public void A_name_in_an_earlier_folder_hides_the_same_name_later_as_the_theme_lookup_does()
    {
        Theme("user", "example-landscape");
        Theme("installed", "Example-Landscape");
        Theme("installed", "example-portrait");

        var groups = ThemeCatalog.List([User, Installed]);

        Assert.Equal(Path.Combine(User, "example-landscape"), Assert.Single(groups[0]).Folder);
        Assert.Equal(["example-portrait"], groups[1].Select(theme => theme.Name));
    }

    [Fact]
    public void Only_folders_with_a_layout_are_themes_and_missing_folders_are_empty()
    {
        Theme("user", "real");
        _dir.Folder(Path.Combine("user", "assets-only"));
        _dir.Write(Path.Combine("user", "notes.txt"), "");

        var groups = ThemeCatalog.List([User, _dir.File("nowhere")]);

        Assert.Equal(["real"], groups[0].Select(theme => theme.Name));
        Assert.Empty(groups[1]);
    }
}
