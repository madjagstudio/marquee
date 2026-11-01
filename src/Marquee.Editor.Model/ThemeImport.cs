using System.Runtime.InteropServices;
using System.Text;
using Marquee.Core.Files;
using Marquee.Core.Themes;
using Marquee.Core.Processes;
using Marquee.Core.Themes.Validation;
using Microsoft.Win32.SafeHandles;
using static Marquee.Editor.Model.EditorNative;

namespace Marquee.Editor.Model;

/// Owns one validated extraction across a name/replace prompt. Publication swaps directories on the target volume;
/// the source ZIP is never reopened, and a failed replacement keeps or restores the original directory.
public sealed class ThemeImport : IDisposable
{
    readonly ValidatedThemeZip _prepared;
    readonly ThemeValidator _validator;
    readonly Func<bool> _isElevated;
    readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);
    readonly List<ThemeIssue> _skipped = [];
    bool _disposed;
    bool _installed;

    ThemeImport(ValidatedThemeZip prepared, ThemeValidator validator, Func<bool> isElevated)
    {
        _prepared = prepared;
        _validator = validator;
        _isElevated = isElevated;
        Report = prepared.Report;
        SuggestedName = prepared.Report.Name;
        if (prepared.Folder is { } folder)
        {
            var layout = File.ReadAllText(Path.Combine(folder, ThemeLoader.LayoutFileName));
            var references = UnusedFiles.ReferencedFiles(folder, layout).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _files.Add(ThemeLoader.LayoutFileName);
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                var file = ThemePaths.Relative(folder, path)!;
                if (_files.Contains(file)) continue;
                var reason = !references.Contains(file) ? "layout.yaml does not reference it."
                    : !AssetFile(file) ? "it is not a supported image, video, font or shader file." : null;
                if (reason is null) _files.Add(file);
                else _skipped.Add(new ThemeIssue(IssueSeverity.Warning, file, 0, "Skipped: " + reason));
            }
            Report = WithSkipped(Report);
        }
    }

    public static ThemeImport Prepare(string zipPath, ThemeValidator validator, Func<bool>? isElevated = null)
    {
        var elevated = isElevated ?? ProcessElevation.IsCurrentProcessElevated;
        if (elevated()) throw new ThemeSharingException(ThemeSharingFailure.Elevated);
        var prepared = validator.OpenZip(zipPath);
        try { return new ThemeImport(prepared, validator, elevated); }
        catch { prepared.Dispose(); throw; }
    }

    public ThemeReport Report { get; private set; }
    public string SuggestedName { get; }
    public string? RetainedBackupPath { get; private set; }

    // Only directory moves are injectable: tests fail publication/rollback without replacing the filesystem.
    internal Action<string, string> MoveDirectory { get; set; } = Directory.Move;

    public static ThemeSharingFailure? NameProblem(string name)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length is 0 or > ThemeOpening.MaxNameLength || trimmed.StartsWith('.') || trimmed.EndsWith('.')
            || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || trimmed.Contains('/') || trimmed.Contains('\\')
            || Path.IsPathRooted(trimmed)) return ThemeSharingFailure.InvalidName;
        if (WindowsFileNames.IsDeviceName(trimmed)) return ThemeSharingFailure.InvalidName;
        return null;
    }

    public string Install(string userThemes, string name, bool replace = false)
    {
        if (_isElevated()) throw new ThemeSharingException(ThemeSharingFailure.Elevated);
        if (_disposed || _installed || _prepared.Folder is null || _prepared.Report.Errors != 0)
            throw new ThemeSharingException(ThemeSharingFailure.InvalidTheme);
        if (NameProblem(name) is { } problem) throw new ThemeSharingException(problem, name);

        string? work = null;
        string? staging = null;
        FileIdentity? stagingIdentity = null;
        IDisposable? rootLease = null;
        SafeFileHandle? rootHandle = null;
        SafeFileHandle? workHandle = null;
        try
        {
            var root = ThemeIdentity.FullPath(userThemes);
            var destination = Destination(root, name);
            CheckLinks(root);
            rootHandle = EnsureRoot(root);
            rootLease = ThemeImportRecovery.TryLockRoot(root)
                ?? throw new ThemeSharingException(ThemeSharingFailure.ImportRunning, root);
            var existing = FindTarget(root, name.Trim());
            if (existing is not null) destination = existing;
            CheckLinks(destination);
            using var themeLock = ThemeLock.TryTake(destination)
                ?? throw new ThemeSharingException(ThemeSharingFailure.InUse, destination);
            FileIdentity? original = null;
            if (existing is not null)
            {
                if (!replace || !File.GetAttributes(existing).HasFlag(FileAttributes.Directory))
                    throw new ThemeSharingException(ThemeSharingFailure.AlreadyExists, existing);
                CheckTree(existing);
                original = Identity(existing);
            }

            // The catalog hides these work folders; a flushed destination lets recovery restore an interrupted swap
            // the next time Marquee looks up or lists themes.
            var workPath = Path.Combine(root, ThemeImportRecovery.WorkPrefix + Guid.NewGuid().ToString("N"));
            CheckLinks(workPath);
            if (!CreateDirectory(workPath, IntPtr.Zero)) throw Io(workPath);
            work = workPath;
            workHandle = Hold(work);
            using (var metadata = new FileStream(Path.Combine(work, ThemeImportRecovery.DestinationFile),
                FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                metadata.Write(Encoding.UTF8.GetBytes(Path.GetFileName(destination)));
                metadata.Flush(flushToDisk: true);
            }
            staging = Path.Combine(work, "staged");
            if (!CreateDirectory(staging, IntPtr.Zero)) throw Io(staging);
            stagingIdentity = Identity(staging);
            CopyTree(_prepared.Folder, staging);
            Report = WithSkipped(_validator.Validate(staging) with { Name = SuggestedName });
            if (Report.Errors != 0) throw new ThemeSharingException(ThemeSharingFailure.InvalidTheme);

            // A replace choice authorizes only the directory observed at the start of this attempt. A different
            // target appearing during copying/validation is a new collision, even when replace was requested.
            Destination(root, name);
            CheckLinks(root);
            var now = FindTarget(root, name.Trim());
            if (now is not null) CheckLinks(now);
            if (original is null ? now is not null : now is null || !Identity(now).Equals(original.Value))
                throw new ThemeSharingException(ThemeSharingFailure.AlreadyExists, destination);
            CheckTree(staging, stagingIdentity);
            if (original is not null) CheckTree(destination);

            if (original is null)
            {
                try { MoveDirectory(staging, destination); }
                catch (IOException ex) when (FindTarget(root, name.Trim()) is not null)
                {
                    throw new ThemeSharingException(ThemeSharingFailure.AlreadyExists, destination, ex);
                }
            }
            else
            {
                var backup = Path.Combine(work, "backup");
                CheckLinks(backup);
                try { MoveDirectory(destination, backup); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                    && (ex.HResult & 0xFFFF) is 5 or 32 or 33)
                {
                    throw new ThemeSharingException(ThemeSharingFailure.InUse, destination, ex);
                }
                try
                {
                    CheckTree(staging, stagingIdentity);
                    MoveDirectory(staging, destination);
                }
                catch (Exception publication) when (publication is IOException or UnauthorizedAccessException or ThemeSharingException)
                {
                    try
                    {
                        CheckLinks(destination);
                        CheckTree(backup);
                        if (!Identity(backup).Equals(original.Value))
                            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, backup);
                        MoveDirectory(backup, destination);
                    }
                    catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException or ThemeSharingException)
                    {
                        // Never clean this backup: it may be the only recoverable copy of the old theme.
                        throw new ThemeSharingException(ThemeSharingFailure.RecoveryRequired, backup,
                            new AggregateException(publication, rollback));
                    }
                    throw;
                }
                if (!TryDeleteOwned(backup, work, original.Value)) RetainedBackupPath = backup;
            }
            _installed = true;
            return destination;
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
            // Only this operation's verified staging directory may be removed here. In particular, no recursive
            // cleanup of the container: a failed rollback or backup cleanup must preserve what remains inside it.
            if (staging is not null && work is not null && stagingIdentity is { } identity)
                TryDeleteOwned(staging, work, identity);
            workHandle?.Dispose();
            if (work is not null)
            {
                try
                {
                    CheckLinks(work);
                    if (!Directory.Exists(Path.Combine(work, "backup")) && !Directory.Exists(Path.Combine(work, "staged")))
                        ThemeFileDelete.Delete(Path.Combine(work, ThemeImportRecovery.DestinationFile), ReparseTags.Windows);
                    Directory.Delete(work, recursive: false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ThemeSharingException) { }
            }
            rootHandle?.Dispose();
            rootLease?.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _prepared.Dispose();
    }

    static string Destination(string root, string name)
    {
        if (NameProblem(name) is { } problem) throw new ThemeSharingException(problem, name);
        var destination = Path.GetFullPath(Path.Combine(root, name.Trim()));
        if (!string.Equals(Path.GetDirectoryName(destination), root, StringComparison.OrdinalIgnoreCase))
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, destination);
        return destination;
    }

    static string? FindTarget(string root, string name) => Directory.EnumerateFileSystemEntries(root)
        .FirstOrDefault(path => Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase));

    static void CheckLinks(string path)
    {
        if (ReparseTags.Windows.FirstLink(path) is { } link)
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, link);
    }

    static void CheckTree(string path, FileIdentity? expected = null)
    {
        using var held = Hold(path);
        if (expected is { } identity && !Identity(path).Equals(identity))
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, path);
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            CheckLinks(entry);
            if (File.GetAttributes(entry).HasFlag(FileAttributes.Directory)) CheckTree(entry);
        }
    }

    ThemeReport WithSkipped(ThemeReport report) => report with { Issues = [.. report.Issues, .. _skipped] };

    static bool AssetFile(string file)
    {
        var extension = Path.GetExtension(file);
        return extension.Equals(".sksl", StringComparison.OrdinalIgnoreCase)
            || AssetChecks.FontExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            || AssetChecks.VideoExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            || new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ico", ".wbmp", ".avif" }
                .Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    void CopyTree(string source, string staging)
    {
        var limits = _validator.Limits;
        long total = 0;
        if (_files.Count > limits.MaxFiles) throw new ThemeSharingException(ThemeSharingFailure.InvalidTheme);
        using var held = Hold(source);
        foreach (var file in _files)
        {
            var entry = Path.Combine(source, file);
            using var sourceParent = Hold(Path.GetDirectoryName(entry)!);
            CheckLinks(entry);
            var target = Path.Combine(staging, file);
            CheckLinks(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var targetParent = Hold(Path.GetDirectoryName(target)!);
            using var handle = CreateFile(entry, 0x80000000 /* GENERIC_READ */, FILE_SHARE_READ,
                IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            CheckHandle(handle, entry);
            using var input = new FileStream(handle, FileAccess.Read);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            total += ThemeExport.CopyBounded(input, output, Math.Min(limits.MaxFileBytes, limits.MaxTotalBytes - total), entry);
        }
    }

    static bool TryDeleteOwned(string path, string work, FileIdentity expected)
    {
        try
        {
            if (!string.Equals(Path.GetDirectoryName(path), work, StringComparison.OrdinalIgnoreCase)) return false;
            if (!Directory.Exists(path)) return true;
            using (var held = Hold(path))
            {
                if (!Identity(path).Equals(expected)) return false;
                CheckTree(path); // Refuse a linked tree before deleting any of its contents.
                DeleteContents(path);
            }
            Directory.Delete(path, recursive: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ThemeSharingException) { return false; }
    }

    static void DeleteContents(string path)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            CheckLinks(entry);
            if (File.GetAttributes(entry).HasFlag(FileAttributes.Directory))
            {
                using (var held = Hold(entry)) DeleteContents(entry);
                Directory.Delete(entry, recursive: false);
            }
            else ThemeFileDelete.Delete(entry, ReparseTags.Windows, evenReadOnly: true);
        }
    }

    static SafeFileHandle EnsureRoot(string path)
    {
        CheckLinks(path);
        if (Directory.Exists(path)) return Hold(path);
        var parent = Path.GetDirectoryName(path) ?? throw new DirectoryNotFoundException(path);
        using var held = EnsureRoot(parent);
        AtomicFile.MakeFolder(path);
        return Hold(path);
    }

    static SafeFileHandle Hold(string path)
    {
        CheckLinks(path);
        var handle = CreateFile(path, FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero,
            OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        try { CheckHandle(handle, path); CheckLinks(path); return handle; }
        catch { handle.Dispose(); throw; }
    }

    static void CheckHandle(SafeFileHandle handle, string path)
    {
        if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, FileAttributeTagInfo, out var info,
                Marshal.SizeOf<FILE_ATTRIBUTE_TAG_INFO>())) throw Io(path);
        if (((FileAttributes)info.FileAttributes).HasFlag(FileAttributes.ReparsePoint) && !ReparseTags.IsCloud(info.ReparseTag))
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, path);
    }

    static ThemeSharingException Io(string path) => new(ThemeSharingFailure.Io,
        $"{path}: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");

    static FileIdentity Identity(string path)
    {
        using var held = Hold(path);
        if (!ReadIdentity(held, 18 /* FileIdInfo */, out var identity, Marshal.SizeOf<FileIdentity>())) throw Io(path);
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
}
