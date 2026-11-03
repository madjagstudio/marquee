using System.Security.Cryptography;
using System.Text;
using Marquee.Core.Files;

namespace Marquee.Core.Themes;

/// Recovers interrupted directory swaps the next time Marquee looks up or lists themes.
public static class ThemeImportRecovery
{
    public const string WorkPrefix = ".marquee-import-";
    public const string DestinationFile = "destination";

    /// An existence lock, released by the OS even on a crash and disposable on any thread. Imports hold it through
    /// cleanup; recovery skips a busy root so opening a theme picker cannot delete a live import's staging files.
    public static IDisposable? TryLockRoot(string root) => TryLockRoot(root, CreateMutex);

    internal static IDisposable? TryLockRoot(string root, Func<string, (Mutex Handle, bool CreatedNew)> createMutex)
    {
        var path = SafeFile.LongPath(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))).ToUpperInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        var (mutex, created) = createMutex(@"Local\Marquee.ThemeImports." + key);
        if (created) return mutex;
        mutex.Dispose();
        return null;
    }

    static (Mutex Handle, bool CreatedNew) CreateMutex(string name)
    {
        var mutex = new Mutex(false, name, out var createdNew);
        return (mutex, createdNew);
    }

    public static void Recover(string root)
    {
        try
        {
            root = Path.GetFullPath(root);
            if (!Directory.Exists(root)) return;
            using var lease = TryLockRoot(root);
            if (lease is null) return;
            // The tray may be elevated. Hold and verify paths before reading metadata or changing anything.
            using var held = SafeFile.OpenFolder(root);
            foreach (var work in Directory.EnumerateDirectories(root, WorkPrefix + "*"))
            {
                try { RecoverOne(root, work); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Leave locked or unsafe trees intact; never follow them or partly restore them.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static void RecoverOne(string root, string work)
    {
        using (var held = SafeFile.OpenFolder(work))
        {
            var backup = Path.Combine(work, "backup");
            if (Directory.Exists(backup))
            {
                var name = SafeFile.ReadUnlinked(Path.Combine(work, DestinationFile));
                // A work folder with no valid destination keeps its backup.
                if (name is null || !ValidName(name))
                {
                    var staging = Path.Combine(work, "staged");
                    if (Directory.Exists(staging)) DeleteFolder(staging);
                    return;
                }
                var destination = Path.Combine(root, name);
                using (SafeFile.OpenFolder(backup)) { }
                if (!File.Exists(destination) && !Directory.Exists(destination)) Directory.Move(backup, destination);
            }
            // Keep the recovery record until all directories have gone; a locked backup may need it next time.
            foreach (var entry in Directory.EnumerateFileSystemEntries(work)
                .Where(entry => !Path.GetFileName(entry).Equals(DestinationFile, StringComparison.OrdinalIgnoreCase)))
                DeleteEntry(entry);
            SafeFile.Delete(Path.Combine(work, DestinationFile), evenReadOnly: true);
        }
        Directory.Delete(work, recursive: false);
    }

    static bool ValidName(string name) => name.Length > 0 && name == name.Trim()
        && !name.StartsWith('.') && !name.EndsWith('.') && !Path.IsPathRooted(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains('/') && !name.Contains('\\')
        && !WindowsFileNames.IsDeviceName(name);

    static void DeleteFolder(string folder)
    {
        using (SafeFile.OpenFolder(folder))
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder)) DeleteEntry(entry);
        Directory.Delete(folder, recursive: false);
    }

    static void DeleteEntry(string entry)
    {
        if (File.GetAttributes(entry).HasFlag(FileAttributes.Directory)) DeleteFolder(entry);
        else SafeFile.Delete(entry, evenReadOnly: true);
    }
}
