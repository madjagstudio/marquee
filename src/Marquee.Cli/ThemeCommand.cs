using Marquee.Core;
using Marquee.Core.Processes;
using Marquee.Core.Themes;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Model;
using static ThemeReportOutput;

/// Noninteractive theme sharing. The editor model owns all copying, validation, collision and rollback rules.
static class ThemeCommand
{
    public static int? Run(string[] args) => Run(args, ThemeValidator.Default, MarqueePaths.Themes,
        Environment.CurrentDirectory, ProcessElevation.IsCurrentProcessElevated);

    internal static int? Run(string[] args, ThemeValidator validator, string userThemes, string currentDirectory,
        Func<bool> isElevated)
    {
        // Parsing has no filesystem side effects, even for malformed options following an otherwise valid path.
        if (Parse(args) is not { } options) return null;
        try
        {
            if (isElevated()) throw new ThemeSharingException(ThemeSharingFailure.Elevated);
            var source = Path.GetFullPath(options.Source, currentDirectory);
            if (options.Export)
            {
                var folder = Path.TrimEndingDirectorySeparator(source);
                var output = Path.GetFullPath(options.Output ?? Path.GetFileName(folder) + ".zip", currentDirectory);
                var text = File.ReadAllText(Path.Combine(folder, ThemeLoader.LayoutFileName));
                var report = new ThemeExport(validator, isElevated).Write(folder, text, output, options.Replace);
                Write(report, options.Source);
                if (report.Errors > 0) return 1;
                Console.WriteLine(Strings.ThemeExportSucceeded(Printable(output)));
                return 0;
            }

            using var import = ThemeImport.Prepare(source, validator, isElevated);
            var preparedReport = import.Report;
            Write(preparedReport, options.Source);
            if (preparedReport.Errors > 0) return 1;
            var name = options.Name ?? import.SuggestedName;
            if (ThemeImport.NameProblem(name) is { } problem) throw new ThemeSharingException(problem, name);
            string installed;
            try
            {
                installed = import.Install(Path.GetFullPath(userThemes, currentDirectory), name, options.Replace);
            }
            catch (ThemeSharingException error) when (error.Failure == ThemeSharingFailure.InvalidTheme && import.Report.Errors > 0)
            {
                Write(import.Report, options.Source);
                return 1;
            }
            // Cost checks can differ on the staged copy; print its report again if the issue list changed.
            if (!import.Report.Issues.SequenceEqual(preparedReport.Issues)) Write(import.Report, options.Source);
            Console.WriteLine(Strings.ThemeImportSucceeded(Printable(installed)));
            if (import.RetainedBackupPath is { } backup)
                Console.WriteLine(Strings.ThemeRetainedBackup(Printable(backup)));
            return 0;
        }
        catch (ThemeSharingException error)
        {
            Console.Error.WriteLine(Failure(error, options.Export));
            return 1;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Console.Error.WriteLine(Failure(new ThemeSharingException(ThemeSharingFailure.UnsafePath, error.Message), options.Export));
            return 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(Failure(new ThemeSharingException(ThemeSharingFailure.Io, error.Message), options.Export));
            return 1;
        }
    }

    static string Failure(ThemeSharingException error, bool export)
    {
        var message = error.Failure switch
        {
            ThemeSharingFailure.InvalidName => Strings.ThemeInvalidName,
            ThemeSharingFailure.AlreadyExists => export ? Strings.ThemeExportExists : Strings.ThemeImportExists,
            ThemeSharingFailure.InUse => export ? Strings.ThemeExportInUse : Strings.ThemeImportInUse,
            ThemeSharingFailure.ImportRunning => Strings.ThemeImportRunning,
            ThemeSharingFailure.AccessDenied => Strings.ThemeAccessDenied,
            ThemeSharingFailure.TemporarilyLocked => Strings.ThemeTemporarilyLocked,
            ThemeSharingFailure.UnsafePath => Strings.ThemeUnsafePath,
            ThemeSharingFailure.Elevated => Strings.ThemeElevated,
            ThemeSharingFailure.InvalidTheme => Strings.ThemeInvalid,
            ThemeSharingFailure.RecoveryRequired => Strings.ThemeRecoveryRequired,
            _ => Strings.ThemeIo,
        };
        return string.IsNullOrEmpty(error.Detail) ? message : Strings.ThemeFailureDetail(message, Printable(error.Detail));
    }

    sealed record Options(bool Export, string Source, string? Output, string? Name, bool Replace);

    static Options? Parse(string[] args)
    {
        if (args is not [var verb, var source, .. var rest] || verb is not ("export" or "import")
            || string.IsNullOrWhiteSpace(source) || source.StartsWith("-", StringComparison.Ordinal)) return null;
        string? output = null, name = null;
        var replace = false;
        for (var i = 0; i < rest.Length; i++)
        {
            var token = rest[i];
            switch (token)
            {
                case "--replace" when !replace: replace = true; break;
                case "--name" when verb == "import" && name is null && i + 1 < rest.Length
                    && !string.IsNullOrEmpty(rest[i + 1]) && !rest[i + 1].StartsWith("-", StringComparison.Ordinal):
                    name = rest[++i]; break;
                default:
                    if (verb != "export" || output is not null || string.IsNullOrWhiteSpace(token)
                        || token.StartsWith("-", StringComparison.Ordinal)) return null;
                    output = token;
                    break;
            }
        }
        return new(verb == "export", source, output, name, replace);
    }
}
