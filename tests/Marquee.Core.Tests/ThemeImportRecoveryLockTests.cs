using System.Security.AccessControl;
using System.Security.Principal;
using Marquee.Core.Tests.TestSupport;
using Marquee.Core.Themes;

namespace Marquee.Core.Tests;

public class ThemeImportRecoveryLockTests
{
    [Fact]
    public void Root_lock_preserves_native_access_denied_when_parent_listing_is_denied()
    {
        using var temp = new TempFolder();
        // A short component makes GetLongPathName query its parent even when 8.3 aliases are disabled.
        var root = Directory.CreateDirectory(temp.File("themes")).FullName;
        var parent = new DirectoryInfo(temp.Path);
        var originalAcl = parent.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        var deniedAcl = parent.GetAccessControl();
        using var identity = WindowsIdentity.GetCurrent();
        deniedAcl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny));
        try
        {
            parent.SetAccessControl(deniedAcl);
            Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFileSystemEntries(temp.Path));
            var error = Assert.Throws<IOException>(() =>
            {
                using var lease = ThemeImportRecovery.TryLockRoot(root);
            });
            Assert.Contains("long name", error.Message);
            Assert.Contains(root, error.Message);
            Assert.Equal(unchecked((int)0x80070005), error.HResult);
        }
        finally
        {
            deniedAcl.SetSecurityDescriptorSddlForm(originalAcl, AccessControlSections.Access);
            parent.SetAccessControl(deniedAcl);
        }

        using var available = ThemeImportRecovery.TryLockRoot(root);
        Assert.NotNull(available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Root_lock_contends_until_disposed_on_either_thread(bool anotherThread)
    {
        using var temp = new TempFolder();
        using var first = ThemeImportRecovery.TryLockRoot(temp.Path);
        Assert.NotNull(first);
        using var second = ThemeImportRecovery.TryLockRoot(temp.Path);
        Assert.Null(second);

        if (anotherThread)
        {
            Exception? error = null;
            var thread = new Thread(() => error = Record.Exception(first.Dispose));
            thread.Start();
            thread.Join();
            Assert.Null(error);
        }
        else first.Dispose();

        using var again = ThemeImportRecovery.TryLockRoot(temp.Path);
        Assert.NotNull(again);
    }

    [Fact]
    public void Canonical_and_extended_paths_share_a_root_lock()
    {
        using var temp = new TempFolder();
        using var first = ThemeImportRecovery.TryLockRoot(temp.Path);
        Assert.NotNull(first);
        foreach (var alias in new[] { temp.Path.ToUpperInvariant() + Path.DirectorySeparatorChar,
            Path.Combine(temp.Path, "child", ".."), @"\\?\" + temp.Path })
        {
            using var second = ThemeImportRecovery.TryLockRoot(alias);
            Assert.Null(second);
        }
    }

    [Fact]
    public void Denied_mutex_access_propagates_the_original_exception()
    {
        using var temp = new TempFolder();
        var denied = new UnauthorizedAccessException("mutex access denied");
        var actual = Assert.Throws<UnauthorizedAccessException>(() =>
            ThemeImportRecovery.TryLockRoot(temp.Path, _ => throw denied));
        Assert.Same(denied, actual);
    }

    [Fact]
    public void Contention_disposes_the_handle_for_the_existing_mutex()
    {
        using var temp = new TempFolder();
        using var first = ThemeImportRecovery.TryLockRoot(temp.Path);
        Assert.NotNull(first);
        Mutex? opened = null;
        try
        {
            using var second = ThemeImportRecovery.TryLockRoot(temp.Path, name =>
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
        using var again = ThemeImportRecovery.TryLockRoot(temp.Path);
        Assert.NotNull(again);
    }
}
