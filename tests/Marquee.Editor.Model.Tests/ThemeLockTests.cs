using Marquee.Editor.Model.Tests.TestSupport;

namespace Marquee.Editor.Model.Tests;

public class ThemeLockTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Import_and_editor_locks_contend_until_disposed_on_either_thread(bool anotherThread)
    {
        using var temp = new TempFolder();
        using var first = ThemeLock.TryTakeForImport(temp.Path);
        Assert.NotNull(first);
        using var editor = ThemeLock.TryTake(temp.Path);
        using var import = ThemeLock.TryTakeForImport(temp.Path);
        Assert.Null(editor);
        Assert.Null(import);

        if (anotherThread)
        {
            Exception? error = null;
            var thread = new Thread(() => error = Record.Exception(first.Dispose));
            thread.Start();
            thread.Join();
            Assert.Null(error);
        }
        else first.Dispose();

        using var again = ThemeLock.TryTakeForImport(temp.Path);
        Assert.NotNull(again);
    }

    [Fact]
    public void Import_uses_the_editors_canonical_path_identity()
    {
        using var temp = new TempFolder();
        using var first = ThemeLock.TryTake(temp.Path);
        Assert.NotNull(first);
        var aliases = new[] { temp.Path.ToUpperInvariant() + Path.DirectorySeparatorChar,
            Path.Combine(temp.Path, "child", "..") };
        foreach (var alias in aliases)
        {
            using var second = ThemeLock.TryTakeForImport(alias);
            Assert.Null(second);
        }
    }

    [Fact]
    public void Import_and_editor_share_a_lock_through_a_short_path_alias()
    {
        using var temp = new TempFolder();
        if (ThemeIdentity.ShortPath(temp.Path) is not { } shortPath) return; // No 8.3 names on this volume.
        using var first = ThemeLock.TryTake(temp.Path);
        Assert.NotNull(first);
        using var second = ThemeLock.TryTakeForImport(shortPath);
        Assert.Null(second);
    }

    [Fact]
    public void Strict_mode_propagates_denial_while_legacy_mode_returns_null()
    {
        using var temp = new TempFolder();
        var denied = new UnauthorizedAccessException("mutex access denied");
        var actual = Assert.Throws<UnauthorizedAccessException>(() =>
            ThemeLock.TryTake(temp.Path, true, _ => throw denied));
        Assert.Same(denied, actual);
        using var legacy = ThemeLock.TryTake(temp.Path, false, _ => throw denied);
        Assert.Null(legacy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Contention_disposes_the_handle_for_the_existing_mutex(bool strict)
    {
        using var temp = new TempFolder();
        using var first = ThemeLock.TryTake(temp.Path);
        Assert.NotNull(first);
        Mutex? opened = null;
        try
        {
            using var second = ThemeLock.TryTake(temp.Path, strict, name =>
            {
                opened = new Mutex(false, name, out var createdNew);
                Assert.False(createdNew);
                return (opened, createdNew);
            });
            Assert.Null(second);
            Assert.NotNull(opened);
            Assert.True(opened.SafeWaitHandle.IsClosed);
        }
        finally { opened?.Dispose(); }
        first.Dispose();
        using var again = ThemeLock.TryTakeForImport(temp.Path);
        Assert.NotNull(again);
    }
}
