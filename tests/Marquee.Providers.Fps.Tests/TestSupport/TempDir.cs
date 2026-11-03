namespace Marquee.Providers.Fps.Tests.TestSupport;

/// A folder under %TEMP%, deleted on dispose.
sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "marquee-test-" + Guid.NewGuid().ToString("N")[..8]);

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string relative) => System.IO.Path.Combine(Path, relative);

    /// Writes a file (creating folders) and returns its full path.
    public string Write(string relative, string contents)
    {
        var path = File(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, contents);
        return path;
    }

    /// Retries for up to 2 s, then leaves the folder: an exe a test just ran stays locked for a moment after it exits
    /// (Windows reports that as access denied, not as in use), and %TEMP% is cleaned eventually. A failed cleanup
    /// never fails the test.
    public void Dispose()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }
}
