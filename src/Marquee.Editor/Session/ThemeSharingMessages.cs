using Marquee.Editor.Model;
using Marquee.Editor.Resources;

namespace Marquee.Editor.Session;

/// Presentation of sharing failures; callers use the code, and library diagnostics remain verbatim.
public static class ThemeSharingMessages
{
    public static string RetainedBackup(string path) => Strings.ThemeImportRetainedBackup(path);

    public static string ImportNameBlocked(string? detail) => string.IsNullOrEmpty(detail)
        ? Strings.ThemeImportNameBlocked : Strings.ThemeSharingWithDetail(Strings.ThemeImportNameBlocked, detail);

    public static string Describe(ThemeSharingException error)
    {
        var message = error.Failure switch
        {
            ThemeSharingFailure.InvalidName => Strings.ThemeSharingInvalidName,
            ThemeSharingFailure.AlreadyExists => Strings.ThemeSharingAlreadyExists,
            ThemeSharingFailure.InUse => Strings.ThemeSharingInUse,
            ThemeSharingFailure.ImportRunning => Strings.ThemeSharingImportRunning,
            ThemeSharingFailure.AccessDenied => Strings.ThemeSharingAccessDenied,
            ThemeSharingFailure.TemporarilyLocked => Strings.ThemeSharingTemporarilyLocked,
            ThemeSharingFailure.UnsafePath => Strings.ThemeSharingUnsafePath,
            ThemeSharingFailure.Elevated => Strings.ThemeSharingElevated,
            ThemeSharingFailure.InvalidTheme => Strings.ThemeSharingInvalidTheme,
            ThemeSharingFailure.Io => Strings.ThemeSharingIo,
            ThemeSharingFailure.RecoveryRequired => Strings.ThemeSharingRecoveryRequired,
            _ => Strings.ThemeSharingIo,
        };
        return string.IsNullOrEmpty(error.Detail) ? message : Strings.ThemeSharingWithDetail(message, error.Detail);
    }
}
