using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Marquee.Editor.Model;

/// The Win32 calls behind ReparseTags, AtomicFile, ThemeFileDelete and theme import/export.
/// Marquee.Core's are SafeFile's own, and stay there.
static class EditorNative
{
    public const uint FILE_LIST_DIRECTORY = 0x0001;
    public const uint FILE_READ_ATTRIBUTES = 0x0080;
    public const uint DELETE = 0x00010000;
    public const uint FILE_SHARE_READ = 0x0001;
    public const uint FILE_SHARE_WRITE = 0x0002;
    public const uint FILE_SHARE_DELETE = 0x0004;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    public const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    public const int FileDispositionInfo = 4;
    public const int FileAttributeTagInfo = 9;
    public const int FileIdInfo = 18;
    public const int FileDispositionInfoEx = 21;
    public const uint FILE_DISPOSITION_FLAG_DELETE = 0x1;
    public const uint FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE = 0x10;
    public const uint MOVEFILE_REPLACE_EXISTING = 0x1;
    public const uint MOVEFILE_WRITE_THROUGH = 0x8;
    public const int ERROR_FILE_NOT_FOUND = 2;
    public const int ERROR_PATH_NOT_FOUND = 3;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_FILE_EXISTS = 80;
    public const int ERROR_ALREADY_EXISTS = 183;

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct FileIdentity
    {
        readonly ulong _volume;
        readonly ulong _low;
        readonly ulong _high;

        internal FileIdentity(uint volume, uint indexHigh, uint indexLow)
        {
            _volume = volume;
            _low = ((ulong)indexHigh << 32) | indexLow;
            _high = 0;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetFileInformationByHandleEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ReadIdentity(SafeFileHandle file, int infoClass, out FileIdentity info, int size);

    internal delegate bool IdentityReader(SafeFileHandle file, int infoClass, out FileIdentity info, int size);

    [StructLayout(LayoutKind.Sequential)]
    struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out BY_HANDLE_FILE_INFORMATION info);

    public static void CheckHandle(SafeFileHandle handle, string path,
        Func<string, int, ThemeSharingException> failure)
    {
        if (handle.IsInvalid || !GetFileInformationByHandleEx(handle,
                FileAttributeTagInfo, out var info, Marshal.SizeOf<FILE_ATTRIBUTE_TAG_INFO>()))
        {
            var code = Marshal.GetLastPInvokeError();
            throw failure(path, code);
        }
        if (((FileAttributes)info.FileAttributes).HasFlag(FileAttributes.ReparsePoint)
            && !ReparseTags.IsCloud(info.ReparseTag))
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, path);
    }

    public static FileIdentity Identity(SafeFileHandle handle, string path,
        Func<string, int, ThemeSharingException> failure, IdentityReader? readIdentity = null)
    {
        if ((readIdentity ?? ReadIdentity)(handle, FileIdInfo, out var identity, Marshal.SizeOf<FileIdentity>()))
            return identity;
        var code = Marshal.GetLastPInvokeError();
        // Some filesystems do not implement FileIdInfo. Preserve other failures, such as access denied.
        if (code is not (1 or 50 or 87)) throw failure(path, code);
        if (!GetFileInformationByHandle(handle, out var legacy))
            throw failure(path, Marshal.GetLastPInvokeError());
        return new FileIdentity(legacy.VolumeSerialNumber, legacy.FileIndexHigh, legacy.FileIndexLow);
    }

    public static SafeFileHandle Hold(string path, Action<string> checkLinks,
        Func<string, int, ThemeSharingException> failure, IdentityReader? readIdentity = null)
    {
        // Keep the observed identity alive while checking the path, but allow replacement until the hold opens.
        using var observed = CreateFile(path, FILE_READ_ATTRIBUTES,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero, OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        CheckHandle(observed, path, failure);
        var expected = Identity(observed, path, failure, readIdentity);
        checkLinks(path);
        var handle = OpenDirectoryHold(path);
        try
        {
            CheckHandle(handle, path, failure);
            if (!Identity(handle, path, failure, readIdentity).Equals(expected))
                throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, path);
            checkLinks(path);
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    // Attribute-only access does not enforce share-mode checks on Windows. Listing access without delete sharing
    // prevents rename/replacement. Callers validate the returned handle using their own error and reparse policy.
    public static SafeFileHandle OpenDirectoryHold(string path) =>
        CreateFile(path, FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)]
    public struct FILE_ATTRIBUTE_TAG_INFO
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FILE_DISPOSITION_INFO
    {
        public byte DeleteFile; // a BOOLEAN
    }

    /// FILE_DISPOSITION_INFO_EX, Windows 10 1809 and later on NTFS.
    [StructLayout(LayoutKind.Sequential)]
    public struct FILE_DISPOSITION_INFO_EX
    {
        public uint Flags;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", ExactSpelling = true)]
    public static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int fileInformationClass,
        out FILE_ATTRIBUTE_TAG_INFO info, int bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetFileInformationByHandle(SafeFileHandle file, int fileInformationClass, ref FILE_DISPOSITION_INFO info,
        int bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetFileInformationByHandle(SafeFileHandle file, int fileInformationClass, ref FILE_DISPOSITION_INFO_EX info,
        int bufferSize);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "MoveFileExW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool MoveFileEx(string existingFileName, string newFileName, uint flags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateDirectoryW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CreateDirectory(string pathName, IntPtr securityAttributes);
}
