using Marquee.Editor.Model.Tests.TestSupport;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Marquee.Editor.Model.Tests;

public class EditorNativeTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(87)]
    public void Directory_hold_prevents_rename_and_delete_until_released(int identityError)
    {
        using var root = new TempFolder();
        var folder = Directory.CreateDirectory(root.Combine("held")).FullName;
        var moved = root.Combine("moved");

        using (EditorNative.Hold(folder, _ => { }, Failure, Reader(identityError)))
        {
            Assert.Throws<IOException>(() => Directory.Move(folder, moved));
            var error = Assert.Throws<IOException>(() => Directory.Delete(folder));
            Assert.Equal(32, error.HResult & 0xFFFF);
        }

        Directory.Move(folder, moved);
        Assert.True(Directory.Exists(moved));
        Assert.False(Directory.Exists(folder));
        Directory.Delete(moved);
        Assert.False(Directory.Exists(moved));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void Directory_replaced_during_path_check_is_refused_and_handles_are_released(int identityError)
    {
        using var root = new TempFolder();
        var folder = Directory.CreateDirectory(root.Combine("held")).FullName;
        var original = root.Combine("original");
        var checks = 0;

        var error = Assert.Throws<ThemeSharingException>(() =>
        {
            using var held = EditorNative.Hold(folder, path =>
            {
                if (++checks != 1) return;
                Directory.Move(path, original);
                Directory.CreateDirectory(path);
            }, Failure, Reader(identityError));
        });

        Assert.Equal(ThemeSharingFailure.UnsafePath, error.Failure);
        Directory.Delete(folder);
        Directory.Move(original, folder);
    }

    static ThemeSharingException Failure(string path, int code) => new(ThemeSharingFailure.Io, $"{path}: {code}");

    internal static EditorNative.IdentityReader Reader(int error) =>
        (SafeFileHandle handle, int infoClass, out EditorNative.FileIdentity identity, int size) =>
        {
            if (error == 0) return EditorNative.ReadIdentity(handle, infoClass, out identity, size);
            identity = default;
            Marshal.SetLastPInvokeError(error);
            return false;
        };

    [Fact]
    public void Identity_access_denied_is_not_hidden_by_fallback()
    {
        using var root = new TempFolder();
        var error = Assert.Throws<ThemeSharingException>(() =>
            EditorNative.Hold(root.Path, _ => { }, Failure, Reader(5)));
        Assert.Equal($"{root.Path}: 5", error.Detail);
    }
}
