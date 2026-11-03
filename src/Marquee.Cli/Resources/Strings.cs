using System.Globalization;
using System.Resources;

/// The CLI's own messages, from Strings.resx in English and from Strings.<culture>.resx where a translation exists.
/// Each property (plain text) or method (text with placeholders) reads the resource of the same name; the tests check
/// that the two lists match. The engine's messages (Marquee.Host) are in its own Strings.resx; those from Marquee.Core
/// and the providers are still English-only.
internal static class Strings
{
    public static string ThemeExportSucceeded(string path) => Format(nameof(ThemeExportSucceeded), path);
    public static string ThemeImportSucceeded(string path) => Format(nameof(ThemeImportSucceeded), path);
    public static string ThemeRetainedBackup(string path) => Format(nameof(ThemeRetainedBackup), path);
    public static string ThemeFailureDetail(string message, string detail) => Format(nameof(ThemeFailureDetail), message, detail);
    public static string ThemeInvalidName => Get(nameof(ThemeInvalidName));
    public static string ThemeExportExists => Get(nameof(ThemeExportExists));
    public static string ThemeImportExists => Get(nameof(ThemeImportExists));
    public static string ThemeExportInUse => Get(nameof(ThemeExportInUse));
    public static string ThemeImportInUse => Get(nameof(ThemeImportInUse));
    public static string ThemeImportRunning => Get(nameof(ThemeImportRunning));
    public static string ThemeAccessDenied => Get(nameof(ThemeAccessDenied));
    public static string ThemeTemporarilyLocked => Get(nameof(ThemeTemporarilyLocked));
    public static string ThemeUnsafePath => Get(nameof(ThemeUnsafePath));
    public static string ThemeElevated => Get(nameof(ThemeElevated));
    public static string ThemeInvalid => Get(nameof(ThemeInvalid));
    public static string ThemeRecoveryRequired => Get(nameof(ThemeRecoveryRequired));
    public static string ThemeIo => Get(nameof(ThemeIo));
    /// Settable so tests can put a pseudo-translation in front of the real resources.
    internal static ResourceManager ResourceManager { get; set; } = new("Marquee.Cli.Resources.Strings", typeof(Strings).Assembly);

    public static string Usage => Get(nameof(Usage));

    public static string LogWarning(string message) => Format(nameof(LogWarning), message);

    public static string LogError(string message) => Format(nameof(LogError), message);

    public static string NoSupportedScreens => Get(nameof(NoSupportedScreens));

    public static string NoScreenFound => Get(nameof(NoScreenFound));

    public static string CouldNotReadImage(string file) => Format(nameof(CouldNotReadImage), file);

    public static string ImageStretchedToPortrait(int imageWidth, int imageHeight, int canvasWidth, int canvasHeight) =>
        Format(nameof(ImageStretchedToPortrait), imageWidth, imageHeight, canvasWidth, canvasHeight);

    public static string ImageStretchedToLandscape(int imageWidth, int imageHeight, int canvasWidth, int canvasHeight) =>
        Format(nameof(ImageStretchedToLandscape), imageWidth, imageHeight, canvasWidth, canvasHeight);

    public static string SentImage(string file, string screen) => Format(nameof(SentImage), file, screen);

    public static string SentImageWithFirmware(string file, string screen, string firmware) =>
        Format(nameof(SentImageWithFirmware), file, screen, firmware);

    public static string PushedFrames(int frames, double averageMs) => Format(nameof(PushedFrames), frames, averageMs);

    public static string SourceFailed(string source, string reason) => Format(nameof(SourceFailed), source, reason);

    public static string NoReadings => Get(nameof(NoReadings));

    public static string NoHardwareKeys => Get(nameof(NoHardwareKeys));

    public static string RawReadings(string source) => Format(nameof(RawReadings), source);

    public static string NoRawReadings => Get(nameof(NoRawReadings));

    public static string ConfigFileMissing(string path) => Format(nameof(ConfigFileMissing), path);

    public static string DataFolderUnusable(string reason) => Format(nameof(DataFolderUnusable), reason);

    public static string TrayHoldsScreen => Get(nameof(TrayHoldsScreen));

    public static string SinkNeedsTheme => Get(nameof(SinkNeedsTheme));

    public static string SettingsUnchanged(string error) => Format(nameof(SettingsUnchanged), error);

    public static string FramesNotDelivered(long delivered, int requested, string screen) =>
        Format(nameof(FramesNotDelivered), delivered, requested, screen);

    public static string RenderedFrames(int frames, string screen) => Format(nameof(RenderedFrames), frames, screen);

    public static string RenderingTo(string screen) => Format(nameof(RenderingTo), screen);

    public static string RenderStatus(double fps, int targetFps, double renderMs, double sendMs, long framesSent) =>
        Format(nameof(RenderStatus), fps, targetFps, renderMs, sendMs, framesSent);

    public static string InvalidCustomKey(string key, int maxLength) => Format(nameof(InvalidCustomKey), key, maxLength);

    public static string HttpOffInConfig(string configPath) => Format(nameof(HttpOffInConfig), configPath);

    public static string UnknownProgram => Get(nameof(UnknownProgram));

    public static string RunSetupFromMarquee(string program) => Format(nameof(RunSetupFromMarquee), program);

    public static string DryRunWouldWrite(string settingsPath) => Format(nameof(DryRunWouldWrite), settingsPath);

    public static string WithoutDryRun(string message) => Format(nameof(WithoutDryRun), message);

    public static string LimitsAppearAfterSetup => Get(nameof(LimitsAppearAfterSetup));

    public static string CouldNotUpdateClaudeSettings(string reason) => Format(nameof(CouldNotUpdateClaudeSettings), reason);

    public static string ValidateErrorOnLine(string file, int line, string message) => Format(nameof(ValidateErrorOnLine), file, line, message);

    public static string ValidateError(string file, string message) => Format(nameof(ValidateError), file, message);

    public static string ValidateWarningOnLine(string file, int line, string message) =>
        Format(nameof(ValidateWarningOnLine), file, line, message);

    public static string ValidateWarning(string file, string message) => Format(nameof(ValidateWarning), file, message);

    public static string ValidateSummary(string theme, string orientation, int width, int height, string counts) =>
        Format(nameof(ValidateSummary), theme, orientation, width, height, counts);

    public static string ValidateSummaryNoCanvas(string theme, string counts) => Format(nameof(ValidateSummaryNoCanvas), theme, counts);

    public static string ValidateZipElevated => Get(nameof(ValidateZipElevated));

    public static string NoProblemsFound => Get(nameof(NoProblemsFound));

    public static string OneError => Get(nameof(OneError));

    public static string ManyErrors(int count) => Format(nameof(ManyErrors), count);

    public static string OneWarning => Get(nameof(OneWarning));

    public static string ManyWarnings(int count) => Format(nameof(ManyWarnings), count);

    public static string ErrorsAndWarnings(string errors, string warnings) => Format(nameof(ErrorsAndWarnings), errors, warnings);

    public static string TaskNeedsAdministrator(string command) => Format(nameof(TaskNeedsAdministrator), command);

    public static string TrayNotFound(string path) => Format(nameof(TrayNotFound), path);

    public static string TrayNotInProgramFiles(string path) => Format(nameof(TrayNotInProgramFiles), path);

    public static string TrayOutsideProgramFiles(string path) => Format(nameof(TrayOutsideProgramFiles), path);

    public static string TaskInstalled(string task, string path) => Format(nameof(TaskInstalled), task, path);

    public static string TaskInstallFailed(string reason) => Format(nameof(TaskInstallFailed), reason);

    public static string TaskRemoved(string task) => Format(nameof(TaskRemoved), task);

    public static string TaskWasNotInstalled(string task) => Format(nameof(TaskWasNotInstalled), task);

    public static string TaskRemoveFailed(string reason) => Format(nameof(TaskRemoveFailed), reason);

    public static string TaskInstalledStarts(string task, string path) => Format(nameof(TaskInstalledStarts), task, path);

    public static string TaskInstalledUnknownExe(string task) => Format(nameof(TaskInstalledUnknownExe), task);

    public static string TaskTrayMissing(string path) => Format(nameof(TaskTrayMissing), path);

    public static string TaskNotInstalled(string task) => Format(nameof(TaskNotInstalled), task);

    public static string TaskStatusFailed(string reason) => Format(nameof(TaskStatusFailed), reason);

    public static string TaskStarted(string task) => Format(nameof(TaskStarted), task);

    public static string TaskStartNoSession(string user) => Format(nameof(TaskStartNoSession), user);

    public static string TaskStartFailed(string reason) => Format(nameof(TaskStartFailed), reason);

    public static string TraysStopped(string path, int quit, int killed) => Format(nameof(TraysStopped), path, quit, killed);

    public static string NoTrayRunning(string path) => Format(nameof(NoTrayRunning), path);

    public static string TrayStopFailed(string reason) => Format(nameof(TrayStopFailed), reason);

    public static string UpdatesRemoved(int count, string folder) => Format(nameof(UpdatesRemoved), count, folder);

    public static string UpdatesNotRemoved(string reason) => Format(nameof(UpdatesNotRemoved), reason);

    public static string TaskFolderNotRemoved(string folder, string reason) => Format(nameof(TaskFolderNotRemoved), folder, reason);

    public static string DataFolderNotSecured(string reason) => Format(nameof(DataFolderNotSecured), reason);

    public static string ClaimScreenNeedsAdministrator(string command) => Format(nameof(ClaimScreenNeedsAdministrator), command);

    public static string ClaimScreenNoMarquee => Get(nameof(ClaimScreenNoMarquee));

    public static string ClaimScreenAlreadyHeld => Get(nameof(ClaimScreenAlreadyHeld));

    public static string EditElevated => Get(nameof(EditElevated));

    public static string EditorMissing(string path) => Format(nameof(EditorMissing), path);

    public static string EditorNotStarted(string reason) => Format(nameof(EditorNotStarted), reason);

    public static string EditStarted(string folder) => Format(nameof(EditStarted), folder);

    public static string EditStartedConfigured => Get(nameof(EditStartedConfigured));

    // The user's UI language picks the text. A .resx is XML, which reads every line break as "\n"; multi-line
    // messages such as the usage get the platform's line breaks back, like the rest of the console output.
    static string Get(string name) =>
        (ResourceManager.GetString(name, CultureInfo.CurrentUICulture)
            ?? throw new InvalidOperationException($"There is no string resource named {name}."))
        .ReplaceLineEndings();

    // Numbers inside messages stay culture-invariant, like every other number Marquee prints.
    static string Format(string name, params object?[] args) => string.Format(CultureInfo.InvariantCulture, Get(name), args);
}
