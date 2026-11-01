using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Marquee.Core.Files;
using Marquee.Core.Processes;
using Marquee.Core.Themes;
using Marquee.Core.Themes.Editing;
using Marquee.Core.Themes.Validation;
using Microsoft.Win32.SafeHandles;
using static Marquee.Editor.Model.EditorNative;

namespace Marquee.Editor.Model;

/// Snapshots the current document and only its referenced files, then validates the actual ZIP before publishing it.
public sealed class ThemeExport(ThemeValidator validator, Func<bool>? isElevated = null)
{
    readonly Func<bool> _isElevated = isElevated ?? ProcessElevation.IsCurrentProcessElevated;

    public ThemeReport Write(string themeFolder, string layoutText, string zipPath, bool overwrite = false)
    {
        if (_isElevated()) throw new ThemeSharingException(ThemeSharingFailure.Elevated);

        var name = themeFolder;
        string? staging = null;
        string? temporary = null;
        using var held = new HeldDirectories();
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(themeFolder));
            name = Path.GetFileName(root);
            var destination = Path.GetFullPath(zipPath);
            if (destination[Path.GetPathRoot(destination)!.Length..].Split(Path.DirectorySeparatorChar)
                .Any(part => part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, destination);
            var limits = validator.Limits;
            var layoutBytes = Encoding.UTF8.GetByteCount(layoutText);
            var layoutLimit = Math.Min(limits.MaxFileBytes, limits.MaxTotalBytes);
            if (layoutBytes > layoutLimit) throw new FileTooLargeException(ThemeLoader.LayoutFileName, layoutLimit);

            held.Hold(root);
            var files = UnusedFiles.ReferencedFiles(root, layoutText)
                .Where(file => !file.Equals(ThemeLoader.LayoutFileName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (files.Count + 1 > limits.MaxFiles)
                return Problem(name, "", string.Create(CultureInfo.InvariantCulture,
                    $"The theme has more than {limits.MaxFiles:N0} files, the limit for a theme."));

            foreach (var file in files.Prepend(ThemeLoader.LayoutFileName))
            {
                var source = Path.Combine(root, file);
                if (source.Equals(destination, StringComparison.OrdinalIgnoreCase))
                    throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, destination);
                if (file != ThemeLoader.LayoutFileName && ExclusionReason(root, source) is { } reason)
                    return Problem(name, file, $"Cannot export '{file}': {reason}");
            }

            held.Hold(Path.GetDirectoryName(destination)!);
            CheckDestination(destination, overwrite);
            RefuseAliases(root, files, destination);
            var stagingPath = Path.Combine(Path.GetTempPath(), "marquee-export-" + Guid.NewGuid().ToString("N"));
            AtomicFile.MakeFolder(stagingPath);
            staging = stagingPath;
            File.WriteAllText(Path.Combine(staging, ThemeLoader.LayoutFileName), layoutText, new UTF8Encoding(false));
            long copied = layoutBytes;
            foreach (var file in files)
            {
                var source = Path.Combine(root, file);
                held.Hold(Path.GetDirectoryName(source)!);
                if (ExclusionReason(root, source) is { } reason) return Problem(name, file, $"Cannot export '{file}': {reason}");
                using var input = OpenSource(source);
                var target = Path.Combine(staging, file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                copied += CopyBounded(input, output, Math.Min(limits.MaxFileBytes, limits.MaxTotalBytes - copied), file);
            }

            var temporaryPath = AtomicFile.TemporaryName(destination, "zip");
            using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temporary = temporaryPath;
                using var archive = new ZipArchive(output, ZipArchiveMode.Create);
                foreach (var file in files.Prepend(ThemeLoader.LayoutFileName))
                    archive.CreateEntryFromFile(Path.Combine(staging, file), file.Replace('\\', '/'), CompressionLevel.NoCompression);
            }

            ThemeReport report;
            using (var prepared = validator.OpenZip(temporary)) report = prepared.Report with { Name = name };
            if (report.Errors != 0) return report;

            // Rename in place; it fails rather than overwrite unless `overwrite` is set.
            CheckDestination(destination, overwrite);
            RefuseAliases(root, files, destination);
            try { File.Move(temporary, destination, overwrite); }
            catch (IOException ex) when (!overwrite && ThemePaths.Attributes(destination) is not null)
            {
                throw new ThemeSharingException(ThemeSharingFailure.AlreadyExists, destination, ex);
            }
            return report;
        }
        catch (LayoutEditException ex)
        {
            return Problem(name, ThemeLoader.LayoutFileName, ex.Reason, ex.Line);
        }
        catch (FileTooLargeException ex)
        {
            return Problem(name, "", ex.Message);
        }
        catch (UnsafePathException ex)
        {
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, ex.Message, ex);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ThemeSharingException((ex.HResult & 0xFFFF) is 32 or 33
                ? ThemeSharingFailure.InUse : ThemeSharingFailure.Io, ex.Message, ex);
        }
        finally
        {
            if (temporary is not null) AtomicFile.DeleteQuietly(temporary);
            if (staging is not null)
            {
                try { Directory.Delete(staging, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // All owned handles are closed; a scanner may still hold a file until the next temp cleanup.
                }
            }
        }
    }

    static ThemeReport Problem(string name, string file, string message, int line = 0) =>
        new(name, null, [new ThemeIssue(IssueSeverity.Error, file, line, message)]);

    static string? ExclusionReason(string root, string path)
    {
        if (ThemePaths.Hidden(root, path)) return "it is hidden or marked System, or is inside a hidden folder.";
        if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return "it is a ZIP archive.";
        if (Path.GetExtension(path).ToLowerInvariant() is ".bak" or ".backup" or ".tmp" || path.EndsWith('~'))
            return "it is a backup or temporary file.";
        return null;
    }

    static void CheckDestination(string path, bool overwrite)
    {
        if (ReparseTags.Windows.FirstLink(path) is { } link)
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, link);
        if (ThemePaths.Attributes(path) is { } attributes && (!overwrite || attributes.HasFlag(FileAttributes.Directory)))
            throw new ThemeSharingException(ThemeSharingFailure.AlreadyExists, path);
    }

    static void RefuseAliases(string root, IReadOnlyList<string> files, string destination)
    {
        if (Identity(destination) is not { } target) return;
        foreach (var file in files.Prepend(ThemeLoader.LayoutFileName))
            if (Identity(Path.Combine(root, file)) is { } source && source.Equals(target))
                throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, destination);
    }

    // Paths alone do not recognize hard links or 8.3 aliases. Query identity without reading the on-disk layout:
    // its current editor text is the snapshot even when that file is missing or has pending autosave changes.
    static FileIdentity? Identity(string path)
    {
        if (ReparseTags.Windows.FirstLink(path) is { } link)
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, link);
        using var handle = CreateFile(path, FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (handle.IsInvalid && Marshal.GetLastPInvokeError() is ERROR_FILE_NOT_FOUND or ERROR_PATH_NOT_FOUND) return null;
        CheckHandle(handle, path);
        if (!ReadIdentity(handle, 18 /* FileIdInfo */, out var identity, Marshal.SizeOf<FileIdentity>()))
            throw new ThemeSharingException(ThemeSharingFailure.Io, $"{path}: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
        return identity;
    }

    [StructLayout(LayoutKind.Sequential)]
    readonly struct FileIdentity
    {
        readonly ulong _volume;
        readonly ulong _low;
        readonly ulong _high;
    }

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetFileInformationByHandleEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ReadIdentity(SafeFileHandle file, int infoClass, out FileIdentity info, int size);

    /// Count bytes actually read, not a length observed before copying: a changing file cannot exceed either budget.
    internal static long CopyBounded(Stream input, Stream output, long maxBytes, string file)
    {
        var buffer = new byte[81920];
        long copied = 0;
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            if (read > maxBytes - copied) throw new FileTooLargeException(file, maxBytes);
            output.Write(buffer, 0, read);
            copied += read;
        }
        return copied;
    }

    static FileStream OpenSource(string path)
    {
        // Open the file itself, never a reparse target. No write/delete sharing while its bytes are being copied.
        var handle = CreateFile(path, 0x80000000 /* GENERIC_READ */, FILE_SHARE_READ, IntPtr.Zero,
            OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        try
        {
            CheckHandle(handle, path);
            return new FileStream(handle, FileAccess.Read);
        }
        catch { handle.Dispose(); throw; }
    }

    static void CheckHandle(SafeFileHandle handle, string path)
    {
        if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, FileAttributeTagInfo, out var info,
                Marshal.SizeOf<FILE_ATTRIBUTE_TAG_INFO>()))
        {
            var error = Marshal.GetLastPInvokeError();
            throw new ThemeSharingException(error is 32 or 33 ? ThemeSharingFailure.InUse : ThemeSharingFailure.Io,
                $"{path}: {Marshal.GetPInvokeErrorMessage(error)}");
        }
        if (((FileAttributes)info.FileAttributes).HasFlag(FileAttributes.ReparsePoint) && !ReparseTags.IsCloud(info.ReparseTag))
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, path);
    }

    /// Like ThemeFileDelete, check ancestors and hold the working directory without delete sharing so it cannot be
    /// replaced during the operation. Cloud placeholders (OneDrive) count as files and folders, not links.
    sealed class HeldDirectories : IDisposable
    {
        readonly Dictionary<string, SafeFileHandle> _handles = new(StringComparer.OrdinalIgnoreCase);

        public void Hold(string path)
        {
            if (_handles.ContainsKey(path)) return;
            if (ReparseTags.Windows.FirstLink(path) is { } link)
                throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, link);
            var handle = CreateFile(path, FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero,
                OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            try { CheckHandle(handle, path); }
            catch { handle.Dispose(); throw; }
            _handles.Add(path, handle);
        }

        public void Dispose()
        {
            foreach (var handle in _handles.Values.Reverse()) handle.Dispose();
        }
    }
}
