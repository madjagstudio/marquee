using Marquee.Core.Files;
using Marquee.Editor.Model.Tests.TestSupport;

namespace Marquee.Editor.Model.Tests;

public class ThemeFileDeleteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deletes_file_and_releases_parent_hold(bool readOnly)
    {
        using var root = new TempFolder();
        var folder = Directory.CreateDirectory(root.Combine("theme")).FullName;
        var file = Path.Combine(folder, "unused.txt");
        File.WriteAllText(file, "unused");
        if (readOnly) File.SetAttributes(file, FileAttributes.ReadOnly);

        ThemeFileDelete.Delete(file, ReparseTags.Windows, evenReadOnly: readOnly);

        Assert.False(File.Exists(file));
        Directory.Move(folder, folder + "-moved");
        Directory.Delete(folder + "-moved");
    }

    [Fact]
    public void Read_only_refusal_preserves_file_and_releases_parent_hold()
    {
        using var root = new TempFolder();
        var file = root.Combine("unused.txt");
        File.WriteAllText(file, "original");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => ThemeFileDelete.Delete(file, ReparseTags.Windows));
            Assert.Equal("original", File.ReadAllText(file));
        }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
        Directory.Move(root.Path, root.Path + "-moved");
        Directory.Move(root.Path + "-moved", root.Path);
    }

    [Fact]
    public void Missing_file_and_parent_are_no_ops()
    {
        using var root = new TempFolder();
        ThemeFileDelete.Delete(root.Combine("missing.txt"), ReparseTags.Windows);
        ThemeFileDelete.Delete(root.Combine("missing", "missing.txt"), ReparseTags.Windows);
        Assert.Empty(Directory.GetFileSystemEntries(root.Path));
    }

    [Fact]
    public void Refuses_directory_and_linked_parent_without_deleting_contents()
    {
        using var root = new TempFolder();
        using var elsewhere = new TempFolder();
        var file = elsewhere.Combine("keep.txt");
        File.WriteAllText(file, "original");
        Assert.Throws<IOException>(() => ThemeFileDelete.Delete(elsewhere.Path, ReparseTags.Windows));
        var link = root.Combine("linked");
        Links.MakeJunction(link, elsewhere.Path);
        try
        {
            Assert.Throws<UnsafePathException>(() => ThemeFileDelete.Delete(Path.Combine(link, "keep.txt"), ReparseTags.Windows));
            Assert.Equal("original", File.ReadAllText(file));
        }
        finally { Links.RemoveJunction(link); }
    }
}
