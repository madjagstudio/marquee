using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Principal;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Model.Tests.TestSupport;
using Marquee.Host;

namespace Marquee.Editor.Model.Tests;

public class ThemeImportTests
{
    const string Layout = "canvas: { orientation: landscape }\n";
    const string OldLayout = "canvas: { orientation: portrait }\n";
    const string ShaderLayout = Layout + "background:\n  - shader: glow.sksl\n    uniforms: { unused: 1 }\n";
    const string Shader = "half4 main(float2 p) { return half4(0, 0, 0, 1); }";
    static ThemeValidator Validator() => new((_, _, _) => TimeSpan.Zero,
        (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);

    static string Zip(string path, string yaml = Layout, string prefix = "")
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(archive.CreateEntry(prefix + "layout.yaml").Open())) writer.Write(yaml);
        if (yaml == ShaderLayout)
            using (var writer = new StreamWriter(archive.CreateEntry(prefix + "glow.sksl").Open())) writer.Write(Shader);
        return path;
    }

    static string OldTheme(string root, string name = "mine")
    {
        var target = Path.Combine(root, name);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "layout.yaml"), OldLayout);
        File.WriteAllText(Path.Combine(target, "old-only.txt"), "original bytes");
        return target;
    }

    static string[] Bytes(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order()
        .Select(p => Path.GetRelativePath(root, p) + ":" + Convert.ToBase64String(File.ReadAllBytes(p))).ToArray();
    static string[] Catalog(string root) => ThemeCatalog.List([root]).Single().Select(t => t.Name).ToArray();

    // These filesystem regressions isolate root-lock normalization (covered by the real contention tests).
    // Keep the real theme mutex, and observe that Install disposes the acquired root lease on every failure.
    static Mutex ObserveRootLease(ThemeImport import)
    {
        var lease = new Mutex(false);
        import.AcquireRootLock = _ => lease;
        return lease;
    }

    static void AssertLeasesReleased(Mutex rootLease, string target)
    {
        Assert.True(rootLease.SafeWaitHandle.IsClosed);
        using var available = ThemeLock.TryTakeForImport(target);
        Assert.NotNull(available);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 50)]
    [InlineData(true, 50)]
    [InlineData(false, 87)]
    [InlineData(true, 87)]
    public void Import_holds_root_and_work_folders_through_publication(bool replace, int identityError)
    {
        using var temp = new TempFolder();
        var root = Directory.CreateDirectory(temp.Combine("themes")).FullName;
        if (replace) OldTheme(root);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        import.QueryIdentity = EditorNativeTests.Reader(identityError);
        var moves = 0;
        string? work = null;
        import.MoveDirectory = (source, destination) =>
        {
            work = Assert.Single(Directory.GetDirectories(root, ".marquee-import-*"));
            foreach (var folder in new[] { root, work })
            {
                Assert.Throws<IOException>(() => Directory.Move(folder, folder + "-moved"));
                var error = Assert.Throws<IOException>(() => Directory.Delete(folder));
                Assert.Equal(32, error.HResult & 0xFFFF);
            }
            moves++;
            Directory.Move(source, destination);
        };

        var installed = import.Install(root, "mine", replace);

        Assert.Equal(replace ? 2 : 1, moves);
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(installed, "layout.yaml")));
        Assert.NotNull(work);
        Assert.False(Directory.Exists(work)); // Cleanup could delete the work folder after releasing its hold.
        Directory.Move(root, root + "-moved");
        Directory.Delete(root + "-moved", recursive: true);
    }

    [Theory]
    [InlineData(5, ThemeSharingFailure.AccessDenied)]
    [InlineData(32, ThemeSharingFailure.TemporarilyLocked)]
    [InlineData(33, ThemeSharingFailure.TemporarilyLocked)]
    [InlineData(80, ThemeSharingFailure.Io)]
    [InlineData(183, ThemeSharingFailure.Io)]
    [InlineData(1117, ThemeSharingFailure.Io)]
    public void Native_and_managed_errors_use_the_same_classification(int code, ThemeSharingFailure expected)
    {
        Assert.Equal(expected, ThemeImport.FailureForWin32Error(code));
        var cause = new IOException("original OS reason", unchecked((int)0x80070000) | code);
        var error = ThemeImport.FileFailure(cause, @"C:\themes\mine\layout.yaml");
        Assert.Equal(expected, error.Failure);
        Assert.Equal(@"C:\themes\mine\layout.yaml: original OS reason", error.Detail);
        Assert.Same(cause, error.InnerException);
    }

    [Fact]
    public void Native_root_creation_failure_preserves_the_native_reason_and_path()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        File.WriteAllText(root, "existing file");
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        import.AcquireRootLock = _ => throw new InvalidOperationException("Root creation should fail before locking.");
        var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine"));
        Assert.Equal(ThemeSharingFailure.Io, error.Failure);
        var cause = Assert.IsType<System.ComponentModel.Win32Exception>(error.InnerException);
        Assert.Equal(183, cause.NativeErrorCode);
        Assert.Equal($"{root}: {cause.Message}", error.Detail);
        Assert.Equal("existing file", File.ReadAllText(root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recovery_through_a_path_alias_does_not_remove_a_live_import(bool extended)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("theme catalog");
        Directory.CreateDirectory(root);
        var shortPath = extended ? @"\\?\" + root : ThemeIdentity.ShortPath(root);
        if (shortPath is null) return; // This volume does not provide 8.3 names.
        using var lease = Marquee.Core.Themes.ThemeImportRecovery.TryLockRoot(root);
        Assert.NotNull(lease);
        var work = Path.Combine(root, ".marquee-import-" + Guid.NewGuid().ToString("N"));
        OldTheme(work, "staged");
        Assert.Empty(Catalog(shortPath));
        Assert.True(Directory.Exists(work));
    }

    [Fact]
    public void Nested_assets_with_case_and_slash_variants_survive_an_export_and_import()
    {
        using var source = TempTheme.With(Layout);
        using var temp = new TempFolder();
        Assets.Png(Path.Combine(source.Folder, "images", "logo.png"));
        Assets.Font(Path.Combine(source.Folder, "font.ttf"));
        var yaml = Layout + "background:\n  - image: './Images\\LOGO.png'\n" +
            "widgets:\n  - { type: text, at: [0, 0], size: [100, 40], text: Hello, style: { font: font.ttf } }\n";
        var zip = temp.Combine("theme.zip");
        Assert.Equal(0, new ThemeExport(Validator(), () => false).Write(source.Folder, yaml, zip).Errors);
        using var import = ThemeImport.Prepare(zip, Validator(), () => false);
        var installed = import.Install(temp.Combine("themes"), "mine");
        Assert.Equal(0, import.Report.Errors);
        Assert.Equal(3, Directory.GetFiles(installed, "*", SearchOption.AllDirectories).Length);
        Assert.True(File.Exists(Path.Combine(installed, "images", "logo.png")));
        Assert.True(File.Exists(Path.Combine(installed, "font.ttf")));
    }

    [Fact]
    public void Replacing_the_active_theme_reloads_it_and_observes_later_saves()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        using var loaded = new System.Collections.Concurrent.BlockingCollection<Marquee.Core.Themes.LoadedTheme>();
        using var watcher = new Marquee.Core.Themes.ThemeWatcher(target, loaded.Add, _ => { });
        watcher.Start();
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        import.Install(root, "mine", replace: true);
        WaitFor(Validator().Validate(target).Canvas!);
        File.WriteAllText(Path.Combine(target, "layout.yaml"), OldLayout);
        WaitFor(Validator().Validate(target).Canvas!);

        void WaitFor(Marquee.Core.Themes.CanvasSpec expected)
        {
            var end = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (loaded.TryTake(out var theme, end - DateTime.UtcNow))
            {
                using (theme)
                    if (theme.Spec.Canvas == expected) return;
                if (DateTime.UtcNow >= end) break;
            }
            Assert.Fail("The screen did not reload the expected canvas.");
        }
    }

    [Theory]
    [InlineData(5, ThemeSharingFailure.AccessDenied)]
    [InlineData(32, ThemeSharingFailure.TemporarilyLocked)]
    [InlineData(33, ThemeSharingFailure.TemporarilyLocked)]
    public void Blocked_backup_move_reports_the_actual_failure(int code, ThemeSharingFailure expected)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        var cause = new IOException("injected OS reason", unchecked((int)0x80070000) | code);
        using var rootLease = ObserveRootLease(import);
        import.MoveDirectory = (_, _) => throw cause;
        var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true));
        Assert.Equal(expected, error.Failure);
        Assert.Contains(target, error.Detail!);
        Assert.Contains(cause.Message, error.Detail!);
        Assert.Same(cause, error.InnerException);
        Assert.Equal(before, Bytes(target));
        AssertLeasesReleased(rootLease, target);
    }

    [Fact]
    public void Unauthorized_backup_move_preserves_the_original_and_releases_leases()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        using var rootLease = ObserveRootLease(import);
        var cause = new UnauthorizedAccessException("injected permission reason");
        string? backup = null;
        import.MoveDirectory = (_, to) => { backup = to; throw cause; };
        var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true));
        Assert.Equal(ThemeSharingFailure.AccessDenied, error.Failure);
        Assert.Contains($"{target} -> {backup}", error.Detail!);
        Assert.Contains(cause.Message, error.Detail!);
        Assert.Same(cause, error.InnerException);
        Assert.Equal(before, Bytes(target));
        Assert.Equal([target], Directory.GetFileSystemEntries(root));
        AssertLeasesReleased(rootLease, target);
    }

    [Theory]
    [InlineData(false, 5, ThemeSharingFailure.AccessDenied)]
    [InlineData(false, 32, ThemeSharingFailure.TemporarilyLocked)]
    [InlineData(false, 33, ThemeSharingFailure.TemporarilyLocked)]
    [InlineData(false, 80, ThemeSharingFailure.Io)]
    [InlineData(false, 183, ThemeSharingFailure.Io)]
    [InlineData(false, 1117, ThemeSharingFailure.Io)]
    [InlineData(true, 5, ThemeSharingFailure.AccessDenied)]
    [InlineData(true, 32, ThemeSharingFailure.TemporarilyLocked)]
    [InlineData(true, 33, ThemeSharingFailure.TemporarilyLocked)]
    [InlineData(true, 1117, ThemeSharingFailure.Io)]
    public void Failed_publication_is_classified_restores_contents_and_allows_retry(
        bool replace, int code, ThemeSharingFailure expected)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = replace ? OldTheme(root) : Path.Combine(root, "mine");
        var before = replace ? Bytes(target) : [];
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        using var rootLease = ObserveRootLease(import);
        var cause = new IOException("injected publication reason", unchecked((int)0x80070000) | code);
        string? staged = null;
        var moves = 0;
        import.MoveDirectory = (from, to) =>
        {
            moves++;
            if (Path.GetFileName(from) == "staged") { staged = from; throw cause; }
            Directory.Move(from, to);
        };
        var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", replace));
        Assert.Equal(expected, error.Failure);
        Assert.Contains($"{staged} -> {target}", error.Detail!);
        Assert.Contains(cause.Message, error.Detail!);
        Assert.Same(cause, error.InnerException);
        Assert.Equal(replace ? 3 : 1, moves);
        if (replace) Assert.Equal(before, Bytes(target));
        else Assert.False(Directory.Exists(target));
        Assert.Equal(replace ? [target] : [], Directory.GetFileSystemEntries(root));
        AssertLeasesReleased(rootLease, target);

        import.MoveDirectory = Directory.Move;
        using var retryRootLease = ObserveRootLease(import);
        Assert.Equal(target, import.Install(root, "mine", replace));
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(target, "layout.yaml")));
        Assert.Equal([target], Directory.GetFileSystemEntries(root));
        Assert.Null(import.RetainedBackupPath);
        AssertLeasesReleased(retryRootLease, target);
    }

    [Theory]
    [InlineData(5, 32)]
    [InlineData(32, 5)]
    [InlineData(33, 33)]
    public void Failed_publication_and_rollback_keep_both_causes_and_the_recoverable_backup(int publishCode, int rollbackCode)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        using var rootLease = ObserveRootLease(import);
        var publication = new IOException("publication reason", unchecked((int)0x80070000) | publishCode);
        var rollback = new IOException("rollback reason", unchecked((int)0x80070000) | rollbackCode);
        var moves = 0;
        string? backup = null;
        string? staged = null;
        import.MoveDirectory = (from, to) =>
        {
            switch (++moves)
            {
                case 1: backup = to; Directory.Move(from, to); break;
                case 2: staged = from; throw publication;
                default: throw rollback;
            }
        };
        var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true));
        Assert.Equal(ThemeSharingFailure.RecoveryRequired, error.Failure);
        Assert.Equal(backup, error.Detail);
        var causes = Assert.IsType<AggregateException>(error.InnerException).InnerExceptions;
        Assert.Collection(causes,
            ex => Assert.Same(publication, Assert.IsType<ThemeSharingException>(ex).InnerException),
            ex => Assert.Same(rollback, Assert.IsType<ThemeSharingException>(ex).InnerException));
        Assert.Contains(staged!, causes[0].Message);
        Assert.Contains(backup!, causes[1].Message);
        Assert.Equal(3, moves);
        Assert.False(Directory.Exists(target));
        Assert.False(Directory.Exists(staged));
        Assert.Equal(before, Bytes(backup!));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Path.GetDirectoryName(backup!)!, "destination")));
        import.Dispose();
        Assert.Equal(before, Bytes(backup!));
        AssertLeasesReleased(rootLease, target);
    }

    [Theory]
    [InlineData(0, ThemeSharingFailure.AlreadyExists)]
    [InlineData(5, ThemeSharingFailure.AccessDenied)]
    [InlineData(32, ThemeSharingFailure.TemporarilyLocked)]
    [InlineData(33, ThemeSharingFailure.TemporarilyLocked)]
    public void Publication_collision_does_not_hide_permission_or_sharing_failures(int code, ThemeSharingFailure expected)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = Path.Combine(root, "mine");
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        using var rootLease = ObserveRootLease(import);
        var cause = new IOException("injected publication reason", unchecked((int)0x80070000) | code);
        string[]? arrived = null;
        import.MoveDirectory = (from, to) =>
        {
            OldTheme(root);
            arrived = Bytes(target);
            if (code != 0) throw cause;
            Directory.Move(from, to); // Obtain a real already-exists error after the identity checks.
        };
        var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine"));
        Assert.Equal(expected, error.Failure);
        Assert.Contains(target, error.Detail!);
        if (code != 0) Assert.Same(cause, error.InnerException);
        else Assert.True((error.InnerException!.HResult & 0xFFFF) is 80 or 183);
        Assert.Equal(arrived, Bytes(target));
        Assert.Equal([target], Directory.GetFileSystemEntries(root));
        AssertLeasesReleased(rootLease, target);
    }

    [Fact]
    public void A_real_sharing_violation_on_a_staged_file_is_a_temporary_lock()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = Path.Combine(root, "mine");
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        using var rootLease = ObserveRootLease(import);
        string? file = null;
        import.MoveDirectory = (from, _) =>
        {
            file = Path.Combine(from, "layout.yaml");
            using var held = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
            using var incompatible = File.OpenRead(file);
        };
        var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine"));
        Assert.Equal(ThemeSharingFailure.TemporarilyLocked, error.Failure);
        Assert.Contains(Path.GetDirectoryName(file!)!, error.Detail!);
        Assert.Equal(32, Assert.IsType<IOException>(error.InnerException).HResult & 0xFFFF);
        Assert.False(Directory.Exists(target));
        Assert.Empty(Directory.GetFileSystemEntries(root));
        AssertLeasesReleased(rootLease, target);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cleanup_locks_preserve_the_publication_outcome(bool publish)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        using var rootLease = ObserveRootLease(import);
        var cause = new UnauthorizedAccessException("publication denied");
        FileStream? held = null;
        string? retained = null;
        import.MoveDirectory = (from, to) =>
        {
            if (publish)
            {
                Directory.Move(from, to);
                if (from != target) return;
                retained = to;
            }
            else
            {
                if (Path.GetFileName(from) != "staged") { Directory.Move(from, to); return; }
                retained = from;
            }
            held = File.Open(Path.Combine(retained, "layout.yaml"), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!publish) throw cause;
        };
        try
        {
            if (publish)
            {
                Assert.Equal(target, import.Install(root, "mine", true));
                Assert.Equal(retained, import.RetainedBackupPath);
                Assert.Equal(Layout, File.ReadAllText(Path.Combine(target, "layout.yaml")));
                Assert.Equal(before, Bytes(retained!));
            }
            else
            {
                var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true));
                Assert.Equal(ThemeSharingFailure.AccessDenied, error.Failure);
                Assert.Same(cause, error.InnerException);
                Assert.Equal(before, Bytes(target));
            }
            Assert.True(Directory.Exists(retained));
            AssertLeasesReleased(rootLease, target);
        }
        finally { held?.Dispose(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Publication_path_errors_keep_their_priority_and_roll_back(bool alreadyClassified)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("theme.zip")), Validator(), () => false);
        using var rootLease = ObserveRootLease(import);
        Exception cause = alreadyClassified
            ? new ThemeSharingException(ThemeSharingFailure.UnsafePath, "classified path")
            : new PathTooLongException("invalid path length");
        import.MoveDirectory = (from, to) =>
        {
            if (Path.GetFileName(from) == "staged") throw cause;
            Directory.Move(from, to);
        };
        var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true));
        Assert.Equal(ThemeSharingFailure.UnsafePath, error.Failure);
        if (alreadyClassified) Assert.Same(cause, error);
        else Assert.Same(cause, error.InnerException);
        Assert.Equal(before, Bytes(target));
        Assert.Equal([target], Directory.GetFileSystemEntries(root));
        AssertLeasesReleased(rootLease, target);
    }

    [Theory]
    [InlineData("../elsewhere")]
    [InlineData("CONIN$")]
    [InlineData("")]
    public void Recovery_keeps_backups_with_unusable_destinations(string name)
    {
        using var temp = new TempFolder();
        var work = temp.Combine(".marquee-import-" + Guid.NewGuid().ToString("N"));
        var backup = OldTheme(work, "backup");
        var before = Bytes(backup);
        File.WriteAllText(Path.Combine(work, "destination"), name);
        Assert.Empty(Catalog(temp.Path));
        Assert.Equal(before, Bytes(backup));
    }

    [Fact]
    public void Recovery_keeps_the_destination_record_until_locked_leftovers_can_be_removed()
    {
        using var temp = new TempFolder();
        var work = temp.Combine(".marquee-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        // Write metadata first, just as installation does, to exercise cleanup ordering.
        var metadata = Path.Combine(work, "destination");
        File.WriteAllText(metadata, "mine");
        var backup = OldTheme(work, "backup");
        OldTheme(temp.Path);
        using (File.Open(Path.Combine(backup, "old-only.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(["mine"], Catalog(temp.Path));
            Assert.Equal("mine", File.ReadAllText(metadata));
        }
        Assert.Equal(["mine"], Catalog(temp.Path));
        Assert.False(Directory.Exists(work));
    }

    [Fact]
    public void Recovery_never_follows_a_linked_work_folder_or_backup()
    {
        using var temp = new TempFolder();
        using var elsewhere = new TempFolder();
        var backup = OldTheme(elsewhere.Path, "backup");
        File.WriteAllText(elsewhere.Combine("destination"), "mine");
        var before = Bytes(elsewhere.Path);
        var work = temp.Combine(".marquee-import-" + Guid.NewGuid().ToString("N"));
        Links.MakeJunction(work, elsewhere.Path);
        try { Assert.Empty(Catalog(temp.Path)); Assert.Equal(before, Bytes(elsewhere.Path)); }
        finally { Links.RemoveJunction(work); }
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "destination"), "mine");
        var link = Path.Combine(work, "backup");
        Links.MakeJunction(link, backup);
        try { Assert.Empty(Catalog(temp.Path)); Assert.Equal(before, Bytes(elsewhere.Path)); }
        finally { Links.RemoveJunction(link); }
    }

    [Fact]
    public void Only_referenced_assets_are_installed_and_every_skipped_file_is_reported()
    {
        using var temp = new TempFolder();
        string[] extras = ["unused.png", "notes.txt", "link.url", "link.lnk", "link.scf", "run.exe", "run.bat", "run.ps1"];
        var yaml = ShaderLayout + "widgets:\n" + string.Join("", extras.Select(file =>
            $"  - {{ type: text, at: [0, 0], size: [200, 40], text: '{(file == "unused.png" ? "unreferenced" : file)}' }}\n"));
        var zip = Zip(temp.Combine("theme.zip"), yaml);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("glow.sksl").Open())) writer.Write(Shader);
            foreach (var extra in extras)
                using (var writer = new StreamWriter(archive.CreateEntry(extra).Open())) writer.Write("not an installed asset");
        }
        using var import = ThemeImport.Prepare(zip, Validator(), () => false);
        Assert.Equal(0, import.Report.Errors);
        Assert.All(extras, file => Assert.Contains(import.Report.Issues, issue => issue.File == file && issue.Message.Contains("Skipped")));
        var installed = import.Install(temp.Combine("themes"), "mine");
        Assert.Equal(["glow.sksl", "layout.yaml"], Directory.GetFiles(installed).Select(Path.GetFileName).Order());
        Assert.All(extras, file => Assert.Contains(import.Report.Issues, issue => issue.File == file && issue.Message.Contains("Skipped")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("wrapped/")]
    public void Installs_into_a_missing_root_and_is_immediately_listed(string prefix)
    {
        using var temp = new TempFolder();
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip"), prefix: prefix), Validator(), () => false);
        var root = temp.Combine("themes");
        Assert.Equal(prefix == "" ? "neon" : "wrapped", import.SuggestedName);
        Assert.Equal(import.Report.Name, import.SuggestedName);
        Assert.Equal(0, import.Report.Errors);
        Assert.False(Directory.Exists(root));
        var installed = import.Install(root, "  renamed  ");
        Assert.Equal(Path.Combine(root, "renamed"), installed);
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(installed, "layout.yaml")));
        Assert.Equal(["renamed"], Catalog(root));
        Assert.Equal([installed], Directory.GetDirectories(root));
    }

    [Theory]
    [InlineData("bad zip")]
    [InlineData("")]
    public void Invalid_archive_never_creates_the_themes_root(string content)
    {
        using var temp = new TempFolder();
        var zip = temp.Combine("bad.zip");
        File.WriteAllText(zip, content);
        using var import = ThemeImport.Prepare(zip, Validator(), () => false);
        Assert.True(import.Report.Errors > 0);
        var ex = Assert.Throws<ThemeSharingException>(() => import.Install(temp.Combine("themes"), "mine", true));
        Assert.Equal(ThemeSharingFailure.InvalidTheme, ex.Failure);
        Assert.False(Directory.Exists(temp.Combine("themes")));
    }

    [Fact]
    public void Cancellation_disposes_validation_without_installing()
    {
        using var temp = new TempFolder();
        var zip = Zip(temp.Combine("neon.zip"));
        var import = ThemeImport.Prepare(zip, Validator(), () => false);
        import.Dispose();
        import.Dispose();
        Assert.Equal([zip], Directory.GetFileSystemEntries(temp.Path));
        Assert.Equal(ThemeSharingFailure.InvalidTheme,
            Assert.Throws<ThemeSharingException>(() => import.Install(temp.Combine("themes"), "mine")).Failure);
    }

    [Fact]
    public void Warnings_do_not_block_installation()
    {
        using var temp = new TempFolder();
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip"), ShaderLayout), Validator(), () => false);
        Assert.Equal(1, import.Report.Warnings);
        var issues = import.Report.Issues;
        var installed = import.Install(temp.Combine("themes"), "mine");
        Assert.Equal(issues, import.Report.Issues);
        Assert.True(File.Exists(Path.Combine(installed, "glow.sksl")));
    }

    [Theory]
    [InlineData("mine")]
    [InlineData("MINE")]
    public void Collision_requires_replace_and_can_be_retried_with_a_new_name(string name)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        var ex = Assert.Throws<ThemeSharingException>(() => import.Install(root, name));
        Assert.Equal(ThemeSharingFailure.AlreadyExists, ex.Failure);
        Assert.Equal(before, Bytes(target));
        import.Install(root, "renamed");
        Assert.Equal(before, Bytes(target));
        Assert.Equal(["mine", "renamed"], Catalog(root));
    }

    [Fact]
    public void Replacement_swaps_the_whole_directory_and_hides_work_from_the_catalog()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        var moves = 0;
        import.MoveDirectory = (from, to) =>
        {
            Assert.DoesNotContain(Catalog(root), n => n.StartsWith('.'));
            Directory.Move(from, to);
            Assert.DoesNotContain(Catalog(root), n => n.StartsWith('.'));
            moves++;
        };
        Assert.Equal(target, import.Install(root, "MINE", true));
        Assert.Equal(2, moves);
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(target, "layout.yaml")));
        Assert.False(File.Exists(Path.Combine(target, "old-only.txt")));
        Assert.Equal([target], Directory.GetDirectories(root));
        Assert.Null(import.RetainedBackupPath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Denied_lock_access_reports_the_affected_path_without_changing_the_destination(bool rootDenied)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(root);
        var denied = new UnauthorizedAccessException("mutex access denied");
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        // Isolate theme-lock denial from root acquisition, and observe disposal of the acquired root lease.
        using var rootLease = rootDenied ? null : new Mutex(false);
        string? attemptedPath = null;
        IDisposable? Deny(string path)
        {
            attemptedPath = path;
            throw denied;
        }
        if (rootDenied) import.AcquireRootLock = Deny;
        else
        {
            import.AcquireRootLock = path =>
            {
                Assert.Equal(ThemeIdentity.FullPath(root), path);
                return rootLease;
            };
            import.AcquireThemeLock = Deny;
        }

        // Exercise root normalization and resolution of the existing destination's spelling.
        var error = Assert.Throws<ThemeSharingException>(() =>
            import.Install(Path.Combine(root, "child", ".."), "MINE", true));
        var affectedPath = rootDenied ? ThemeIdentity.FullPath(root) : target;
        Assert.Equal(ThemeSharingFailure.AccessDenied, error.Failure);
        Assert.Equal(affectedPath, attemptedPath);
        Assert.Equal($"{affectedPath}: {denied.Message}", error.Detail);
        Assert.Same(denied, error.InnerException);
        Assert.Equal(before, Bytes(root));
        Assert.Equal([target], Directory.GetFileSystemEntries(root));
        if (rootLease is not null) Assert.True(rootLease.SafeWaitHandle.IsClosed);
        using var themeAvailable = ThemeLock.TryTakeForImport(target);
        Assert.NotNull(themeAvailable);
    }

    [Fact]
    public void Denied_parent_listing_reports_access_denied_and_allows_retry_after_acl_restore()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(root);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        var parent = new DirectoryInfo(temp.Path);
        var originalAcl = parent.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        var deniedAcl = parent.GetAccessControl();
        using var identity = WindowsIdentity.GetCurrent();
        // Deny only this parent, leaving the themes directory and its contents readable.
        deniedAcl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny));
        try
        {
            parent.SetAccessControl(deniedAcl);
            Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFileSystemEntries(temp.Path));
            var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true));
            Assert.Equal(ThemeSharingFailure.AccessDenied, error.Failure);
            Assert.Contains(root, error.Detail);
            var native = Assert.IsType<IOException>(error.InnerException);
            Assert.Contains("long name", native.Message);
            Assert.Equal(unchecked((int)0x80070005), native.HResult);
        }
        finally
        {
            deniedAcl.SetSecurityDescriptorSddlForm(originalAcl, AccessControlSections.Access);
            parent.SetAccessControl(deniedAcl);
        }

        Assert.Equal(before, Bytes(root));
        Assert.Equal([target], Directory.GetFileSystemEntries(root));
        Assert.Equal(target, import.Install(root, "mine", true));
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(target, "layout.yaml")));
        Assert.Equal([target], Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public void Root_lock_refuses_import_even_under_another_name()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var held = Marquee.Core.Themes.ThemeImportRecovery.TryLockRoot(root);
        Assert.NotNull(held);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        foreach (var name in new[] { "mine", "renamed" })
        {
            var error = Assert.Throws<ThemeSharingException>(() => import.Install(root, name, true));
            Assert.Equal(ThemeSharingFailure.ImportRunning, error.Failure);
            Assert.Equal(root, error.Detail);
        }
        Assert.Equal(before, Bytes(target));
        Assert.Equal([target], Directory.GetDirectories(root));
    }

    [Fact]
    public void Editor_lock_refuses_replacement_without_changing_the_old_theme()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var held = ThemeLock.TryTake(target);
        Assert.NotNull(held);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        Assert.Equal(ThemeSharingFailure.InUse,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "MINE", true)).Failure);
        Assert.Equal(before, Bytes(target));
        Assert.Equal([target], Directory.GetDirectories(root));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void Failed_moves_restore_or_preserve_the_original(int failAt, bool failRollback)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        var moves = 0;
        import.MoveDirectory = (from, to) =>
        {
            Assert.Null(ThemeLock.TryTake(target));
            if (++moves == failAt || failRollback && moves == 3) throw new IOException("injected move failure");
            Directory.Move(from, to);
        };
        var ex = Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true));
        if (failRollback)
        {
            Assert.Equal(ThemeSharingFailure.RecoveryRequired, ex.Failure);
            var backup = Assert.IsType<string>(ex.Detail);
            Assert.Equal(before, Bytes(backup));
            import.Dispose();
            Assert.Equal(before, Bytes(backup));
            Assert.Equal(["mine"], Catalog(root));
            Assert.Equal(before, Bytes(target));
            Assert.False(Directory.Exists(Path.GetDirectoryName(backup)));
        }
        else
        {
            Assert.Equal(ThemeSharingFailure.Io, ex.Failure);
            Assert.Equal(before, Bytes(target));
            Assert.Equal([target], Directory.GetDirectories(root));
        }
        using var available = ThemeLock.TryTake(target);
        Assert.NotNull(available);
    }

    [Fact]
    public void Backup_cleanup_failure_is_success_with_a_retained_backup_path()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        FileStream? held = null;
        string? backup = null;
        import.MoveDirectory = (from, to) =>
        {
            Directory.Move(from, to);
            if (from == target)
            {
                backup = to;
                held = File.Open(Path.Combine(to, "old-only.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
            }
        };
        try
        {
            Assert.Equal(target, import.Install(root, "mine", true));
            Assert.Equal(backup, import.RetainedBackupPath);
            Assert.Equal(["mine"], Catalog(root));
            Assert.Equal(Layout, File.ReadAllText(Path.Combine(target, "layout.yaml")));
            import.Dispose();
            Assert.True(File.Exists(Path.Combine(backup!, "old-only.txt")));
        }
        finally { held?.Dispose(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_zip_can_change_or_disappear_after_preparation(bool delete)
    {
        using var temp = new TempFolder();
        var zip = Zip(temp.Combine("neon.zip"));
        using var import = ThemeImport.Prepare(zip, Validator(), () => false);
        if (delete) File.Delete(zip); else File.WriteAllText(zip, "no longer a zip");
        var target = import.Install(temp.Combine("themes"), "mine");
        Assert.Equal(Layout, File.ReadAllText(Path.Combine(target, "layout.yaml")));
    }

    [Fact]
    public void Zip_inside_the_replaced_theme_does_not_need_to_survive_publication()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        using var import = ThemeImport.Prepare(Zip(Path.Combine(target, "incoming.zip")), Validator(), () => false);
        import.Install(root, "mine", true);
        Assert.Equal([Path.Combine(target, "layout.yaml")], Directory.GetFiles(target));
    }

    [Fact]
    public void A_target_created_after_preparation_is_a_collision()
    {
        using var temp = new TempFolder();
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        Assert.Equal(ThemeSharingFailure.AlreadyExists,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine")).Failure);
        Assert.Equal(before, Bytes(target));
    }

    [Fact]
    public void Invalid_input_cannot_replace_an_existing_theme()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("invalid.zip"), "canvas: [\n"), Validator(), () => false);
        Assert.Equal(ThemeSharingFailure.InvalidTheme,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true)).Failure);
        Assert.Equal(before, Bytes(target));
        Assert.Equal([target], Directory.GetDirectories(root));
    }

    [Fact]
    public void Failed_publication_to_a_free_name_leaves_no_half_installed_theme()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        import.MoveDirectory = (_, _) => throw new IOException("injected publication failure");
        Assert.Equal(ThemeSharingFailure.Io,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine")).Failure);
        Assert.Empty(Directory.GetFileSystemEntries(root));
        Assert.Empty(Catalog(root));
    }

    [Fact]
    public void Replacing_a_different_directory_than_the_one_observed_is_refused()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        var probes = 0;
        var validator = new ThemeValidator((_, _, _) =>
        {
            if (++probes == 2)
            {
                Directory.Move(target, temp.Combine("original"));
                OldTheme(root);
                File.WriteAllText(Path.Combine(target, "arrived.txt"), "new occupant");
            }
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip"), ShaderLayout), validator, () => false);
        Assert.Equal(ThemeSharingFailure.AlreadyExists,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true)).Failure);
        Assert.Equal(before, Bytes(temp.Combine("original")));
        Assert.Equal("new occupant", File.ReadAllText(Path.Combine(target, "arrived.txt")));
        Assert.Equal([target], Directory.GetDirectories(root));
    }

    [Fact]
    public void A_link_introduced_in_staging_is_never_published_or_traversed_by_cleanup()
    {
        using var temp = new TempFolder();
        using var elsewhere = new TempFolder();
        OldTheme(elsewhere.Path);
        var before = Bytes(elsewhere.Path);
        var root = temp.Combine("themes");
        string? link = null;
        var probes = 0;
        var validator = new ThemeValidator((_, _, _) =>
        {
            if (++probes == 2)
            {
                var work = Assert.Single(Directory.GetDirectories(root, ".marquee-import-*"));
                link = Path.Combine(work, "staged", "linked");
                Links.MakeJunction(link, elsewhere.Path);
            }
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip"), ShaderLayout), validator, () => false);
        try
        {
            Assert.Equal(ThemeSharingFailure.UnsafePath,
                Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine")).Failure);
            Assert.Empty(Catalog(root));
            Assert.Equal(before, Bytes(elsewhere.Path));
        }
        finally { if (link is not null) Links.RemoveJunction(link); }
    }

    [Fact]
    public void A_link_introduced_in_backup_is_retained_without_following_it()
    {
        using var temp = new TempFolder();
        using var elsewhere = new TempFolder();
        OldTheme(elsewhere.Path);
        var before = Bytes(elsewhere.Path);
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        string? link = null;
        import.MoveDirectory = (from, to) =>
        {
            Directory.Move(from, to);
            if (from == target)
            {
                link = Path.Combine(to, "linked");
                Links.MakeJunction(link, elsewhere.Path);
            }
        };
        try
        {
            Assert.Equal(target, import.Install(root, "mine", true));
            Assert.NotNull(import.RetainedBackupPath);
            Assert.Equal(["mine"], Catalog(root));
            Assert.Equal(before, Bytes(elsewhere.Path));
        }
        finally { if (link is not null) Links.RemoveJunction(link); }
    }

    [Fact]
    public void Read_only_old_files_do_not_prevent_backup_cleanup()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        File.SetAttributes(Path.Combine(target, "old-only.txt"), FileAttributes.ReadOnly);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        import.Install(root, "mine", true);
        Assert.Null(import.RetainedBackupPath);
        Assert.Equal([target], Directory.GetDirectories(root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_new_collision_during_staged_validation_is_never_authorized_by_replace(bool replace)
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        var probes = 0;
        var validator = new ThemeValidator((_, _, _) =>
        {
            if (++probes == 2) OldTheme(root);
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip"), ShaderLayout), validator, () => false);
        Assert.Equal(ThemeSharingFailure.AlreadyExists,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", replace)).Failure);
        Assert.Equal(OldLayout, File.ReadAllText(Path.Combine(root, "mine", "layout.yaml")));
        Assert.Single(Directory.GetDirectories(root));
    }

    [Fact]
    public void Unexpected_staged_validation_errors_are_exposed_without_publication()
    {
        using var temp = new TempFolder();
        var probes = 0;
        var validator = new ThemeValidator((_, _, _) => ++probes == 1 ? TimeSpan.Zero : TimeSpan.FromSeconds(1),
            (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip"), ShaderLayout), validator, () => false);
        Assert.Equal(0, import.Report.Errors);
        var root = temp.Combine("themes");
        var target = OldTheme(root);
        var before = Bytes(target);
        Assert.Equal(ThemeSharingFailure.InvalidTheme,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true)).Failure);
        Assert.True(import.Report.Errors > 0);
        Assert.Equal("neon", import.Report.Name);
        Assert.Equal(before, Bytes(target));
        Assert.Equal([target], Directory.GetDirectories(root));
    }

    [Fact]
    public void A_different_staging_directory_is_not_the_validated_copy_or_owned_cleanup()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        string? changed = null;
        var probes = 0;
        var validator = new ThemeValidator((_, _, _) =>
        {
            if (++probes == 2)
            {
                var work = Assert.Single(Directory.GetDirectories(root, ".marquee-import-*"));
                changed = Path.Combine(work, "staged");
                Directory.Move(changed, temp.Combine("displaced"));
                Directory.CreateDirectory(changed);
                File.WriteAllText(Path.Combine(changed, "layout.yaml"), "unvalidated bytes");
            }
            return TimeSpan.Zero;
        }, (_, _) => new(TimeSpan.Zero, TimeSpan.Zero), ThemeLimits.Default);
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip"), ShaderLayout), validator, () => false);
        Assert.Equal(ThemeSharingFailure.UnsafePath,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine")).Failure);
        Assert.Equal("unvalidated bytes", File.ReadAllText(Path.Combine(changed!, "layout.yaml")));
        Assert.Empty(Catalog(root));
        Assert.False(Directory.Exists(changed));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(".hidden")]
    [InlineData("trailing.")]
    [InlineData("../outside")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("C:\\theme")]
    [InlineData("C:theme")]
    [InlineData("\\\\server\\share")]
    [InlineData("bad:name")]
    [InlineData("bad?name")]
    [InlineData("nul.txt")]
    [InlineData("COM1")]
    [InlineData("LPT9.yaml")]
    [InlineData("CON .yaml")]
    public void Invalid_names_do_not_write_anything(string name)
    {
        using var temp = new TempFolder();
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        Assert.Equal(ThemeSharingFailure.InvalidName, ThemeImport.NameProblem(name));
        Assert.Equal(ThemeSharingFailure.InvalidName,
            Assert.Throws<ThemeSharingException>(() => import.Install(temp.Combine("themes"), name)).Failure);
        Assert.False(Directory.Exists(temp.Combine("themes")));
    }

    [Fact]
    public void Names_are_trimmed_and_limited_to_64_characters_and_suggestions_are_not_trusted()
    {
        Assert.Null(ThemeImport.NameProblem("  A theme  "));
        Assert.Null(ThemeImport.NameProblem(new string('a', 64)));
        Assert.Equal(ThemeSharingFailure.InvalidName, ThemeImport.NameProblem(new string('a', 65)));
        using var temp = new TempFolder();
        using var import = ThemeImport.Prepare(Zip(temp.Combine(".private.zip")), Validator(), () => false);
        Assert.Equal(".private", import.SuggestedName);
        Assert.Equal(ThemeSharingFailure.InvalidName, ThemeImport.NameProblem(import.SuggestedName));
        import.Install(temp.Combine("themes"), "safe");
    }

    [Fact]
    public void Elevation_is_checked_before_preparing_and_again_before_installing()
    {
        Assert.Equal(ThemeSharingFailure.Elevated,
            Assert.Throws<ThemeSharingException>(() => ThemeImport.Prepare("\0", Validator(), () => true)).Failure);
        using var temp = new TempFolder();
        var elevated = false;
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => elevated);
        elevated = true;
        Assert.Equal(ThemeSharingFailure.Elevated,
            Assert.Throws<ThemeSharingException>(() => import.Install(temp.Combine("themes"), "mine")).Failure);
        Assert.False(Directory.Exists(temp.Combine("themes")));
    }

    [Fact]
    public void A_plain_file_is_not_replaced_as_a_theme()
    {
        using var temp = new TempFolder();
        var root = temp.Combine("themes");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "MINE"), "original bytes");
        using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
        Assert.Equal(ThemeSharingFailure.AlreadyExists,
            Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true)).Failure);
        Assert.Equal("original bytes", File.ReadAllText(Path.Combine(root, "MINE")));
    }

    [Theory]
    [InlineData("root")]
    [InlineData("ancestor")]
    [InlineData("target")]
    [InlineData("inside")]
    public void Links_in_roots_ancestors_and_existing_trees_are_refused(string where)
    {
        using var temp = new TempFolder();
        using var elsewhere = new TempFolder();
        var far = OldTheme(elsewhere.Path);
        var before = Bytes(elsewhere.Path);
        var root = temp.Combine("themes");
        string link;
        if (where is "root" or "ancestor")
        {
            link = root;
            Links.MakeJunction(link, elsewhere.Path);
            if (where == "ancestor") root = Path.Combine(root, "nested");
        }
        else
        {
            Directory.CreateDirectory(root);
            link = where == "target" ? Path.Combine(root, "mine") : Path.Combine(OldTheme(root), "linked");
            Links.MakeJunction(link, far);
        }
        try
        {
            using var import = ThemeImport.Prepare(Zip(temp.Combine("neon.zip")), Validator(), () => false);
            Assert.Equal(ThemeSharingFailure.UnsafePath,
                Assert.Throws<ThemeSharingException>(() => import.Install(root, "mine", true)).Failure);
            Assert.Equal(before, Bytes(elsewhere.Path));
        }
        finally { Links.RemoveJunction(link); }
    }
}
