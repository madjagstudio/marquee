namespace Marquee.Editor.Model;

public enum ThemeSharingFailure
{
    InvalidName, AlreadyExists, InUse, UnsafePath, Elevated,
    InvalidTheme, Io, RecoveryRequired, ImportRunning, AccessDenied, TemporarilyLocked
}

/// A sharing operation that could not complete. Presentation layers translate Failure; Detail is supporting data.
public sealed class ThemeSharingException : Exception
{
    public ThemeSharingFailure Failure { get; }
    public string? Detail { get; }

    public ThemeSharingException(ThemeSharingFailure failure, string? detail = null, Exception? innerException = null)
        : base(detail is null ? failure.ToString() : $"{failure}: {detail}", innerException)
    {
        Failure = failure;
        Detail = detail;
    }
}
