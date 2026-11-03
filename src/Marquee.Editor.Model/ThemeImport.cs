using System.ComponentModel;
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
            var layoutPath = Path.Combine(folder, ThemeLoader.LayoutFileName);
            var layout = FileOperation(layoutPath, () => File.ReadAllText(layoutPath));
            var references = FileOperation(folder,
                () => UnusedFiles.ReferencedFiles(folder, layout).ToHashSet(StringComparer.OrdinalIgnoreCase));
            _files.Add(ThemeLoader.LayoutFileName);
            foreach (var path in FileOperation(folder, () => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)))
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

    // Native identity queries, locks and moves are injectable without replacing the filesystem.
    internal IdentityReader? QueryIdentity { get; set; }
    internal Action<string, string> MoveDirectory { get; set; } = Directory.Move;
    internal Func<string, IDisposable?> AcquireRootLock { get; set; } = ThemeImportRecovery.TryLockRoot;
    internal Func<string, IDisposable?> AcquireThemeLock { get; set; } = path => ThemeLock.TryTakeForImport(path);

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
        var context = $"{userThemes} (theme: {name})";
        try
        {
            var root = ThemeIdentity.FullPath(userThemes);
            var destination = Destination(root, name);
            context = destination;
            CheckLinks(root);
            rootHandle = EnsureRoot(root);
            rootLease = TakeRootLock(root);
            var existing = FindTarget(root, name.Trim());
            if (existing is not null) destination = existing;
            CheckLinks(destination);
            using var themeLock = TakeThemeLock(destination);
            FileIdentity? original = null;
            if (existing is not null)
            {
                if (!replace || !FileOperation(existing, () => File.GetAttributes(existing)).HasFlag(FileAttributes.Directory))
                    throw new ThemeSharingException(ThemeSharingFailure.AlreadyExists, existing);
                CheckTree(existing);
                original = Identity(existing);
            }

            // The catalog hides these work folders; a flushed destination lets recovery restore an interrupted swap.
            var workPath = Path.Combine(root, ThemeImportRecovery.WorkPrefix + Guid.NewGuid().ToString("N"));
            CheckLinks(workPath);
            if (!CreateDirectory(workPath, IntPtr.Zero)) throw Io(workPath);
            work = workPath;
            workHandle = Hold(work);
            var metadataPath = Path.Combine(work, ThemeImportRecovery.DestinationFile);
            FileOperation(metadataPath, () =>
            {
                using var metadata = new FileStream(metadataPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                metadata.Write(Encoding.UTF8.GetBytes(Path.GetFileName(destination)));
                metadata.Flush(flushToDisk: true);
            });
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
                // Inspect the raw move error before classification. A newly appeared destination must not
                // turn an unrelated permission or sharing failure into a name collision.
                FileOperation($"{staging} -> {destination}", () =>
                {
                    try { MoveDirectory(staging, destination); }
                    catch (IOException ex) when ((ex.HResult & 0xFFFF) is 80 or 183
                        && FindTarget(root, name.Trim()) is not null)
                    {
                        throw new ThemeSharingException(ThemeSharingFailure.AlreadyExists, destination, ex);
                    }
                });
            }
            else
            {
                var backup = Path.Combine(work, "backup");
                CheckLinks(backup);
                Move(destination, backup);
                try
                {
                    CheckTree(staging, stagingIdentity);
                    Move(staging, destination);
                }
                catch (Exception publication) when (publication is IOException or UnauthorizedAccessException or ThemeSharingException)
                {
                    try
                    {
                        CheckLinks(destination);
                        CheckTree(backup);
                        if (!Identity(backup).Equals(original.Value))
                            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, backup);
                        Move(backup, destination);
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
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, $"{context}: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw FileFailure(ex, context);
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

    IDisposable TakeRootLock(string root)
    {
        try
        {
            return AcquireRootLock(root)
                ?? throw new ThemeSharingException(ThemeSharingFailure.ImportRunning, root);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ThemeSharingException(ThemeSharingFailure.AccessDenied, $"{root}: {ex.Message}", ex);
        }
    }

    void Move(string source, string destination) =>
        FileOperation($"{source} -> {destination}", () => MoveDirectory(source, destination));

    internal static ThemeSharingFailure FailureForWin32Error(int code) => code switch
    {
        5 => ThemeSharingFailure.AccessDenied,
        32 or 33 => ThemeSharingFailure.TemporarilyLocked,
        _ => ThemeSharingFailure.Io,
    };

    /// Classifies filesystem failures from preparation, installation and the editor's import flow alike.
    public static ThemeSharingException FileFailure(Exception error, string path)
    {
        var failure = error is UnauthorizedAccessException
            ? ThemeSharingFailure.AccessDenied
            : FailureForWin32Error(error.HResult & 0xFFFF);
        return new ThemeSharingException(failure, $"{path}: {error.Message}", error);
    }

    static T FileOperation<T>(string path, Func<T> operation)
    {
        try { return operation(); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, $"{path}: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw FileFailure(ex, path);
        }
    }

    static void FileOperation(string path, Action operation) => FileOperation(path, () => { operation(); return true; });

    IDisposable TakeThemeLock(string destination)
    {
        try
        {
            return AcquireThemeLock(destination)
                ?? throw new ThemeSharingException(ThemeSharingFailure.InUse, destination);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ThemeSharingException(ThemeSharingFailure.AccessDenied, $"{destination}: {ex.Message}", ex);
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

    static string? FindTarget(string root, string name) => FileOperation(root, () => Directory.EnumerateFileSystemEntries(root)
        .FirstOrDefault(path => Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase)));

    static void CheckLinks(string path)
    {
        if (FileOperation(path, () => ReparseTags.Windows.FirstLink(path)) is { } link)
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, link);
    }

    void CheckTree(string path, FileIdentity? expected = null)
    {
        using var held = Hold(path);
        if (expected is { } identity && !Identity(path).Equals(identity))
            throw new ThemeSharingException(ThemeSharingFailure.UnsafePath, path);
        foreach (var entry in FileOperation(path, () => Directory.GetFileSystemEntries(path)))
        {
            CheckLinks(entry);
            if (FileOperation(entry, () => File.GetAttributes(entry)).HasFlag(FileAttributes.Directory)) CheckTree(entry);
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
            var targetFolder = Path.GetDirectoryName(target)!;
            FileOperation(targetFolder, () => Directory.CreateDirectory(targetFolder));
            using var targetParent = Hold(Path.GetDirectoryName(target)!);
            using var handle = CreateFile(entry, 0x80000000 /* GENERIC_READ */, FILE_SHARE_READ,
                IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
            EditorNative.CheckHandle(handle, entry, Io);
            FileOperation(entry, () =>
            {
                using var input = new FileStream(handle, FileAccess.Read);
                FileOperation(target, () =>
                {
                    using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    // Attribute read and write failures separately while counting the bytes actually read.
                    var maxBytes = Math.Min(limits.MaxFileBytes, limits.MaxTotalBytes - total);
                    var buffer = new byte[81920];
                    long copied = 0;
                    int read;
                    while ((read = FileOperation(entry, () => input.Read(buffer))) > 0)
                    {
                        if (read > maxBytes - copied) throw new FileTooLargeException(entry, maxBytes);
                        FileOperation(target, () => output.Write(buffer, 0, read));
                        copied += read;
                    }
                    total += copied;
                });
            });
        }
    }

    bool TryDeleteOwned(string path, string work, FileIdentity expected)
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

    void DeleteContents(string path)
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

    SafeFileHandle EnsureRoot(string path) => FileOperation(path, () =>
    {
        CheckLinks(path);
        if (Directory.Exists(path)) return Hold(path);
        var parent = Path.GetDirectoryName(path) ?? throw new DirectoryNotFoundException(path);
        using var held = EnsureRoot(parent);
        if (!CreateDirectory(path, IntPtr.Zero))
        {
            var error = Io(path);
            if (error.InnerException is not Win32Exception { NativeErrorCode: ERROR_ALREADY_EXISTS }
                || !Directory.Exists(path)) throw error;
        }
        return Hold(path);
    });

    SafeFileHandle Hold(string path) =>
        EditorNative.Hold(path, CheckLinks, Io, QueryIdentity);

    static ThemeSharingException Io(string path) => Io(path, Marshal.GetLastPInvokeError());

    static ThemeSharingException Io(string path, int code)
    {
        var cause = new Win32Exception(code);
        return new ThemeSharingException(FailureForWin32Error(code), $"{path}: {cause.Message}", cause);
    }

    FileIdentity Identity(string path)
    {
        using var held = Hold(path);
        return EditorNative.Identity(held, path, Io, QueryIdentity);
    }
}
