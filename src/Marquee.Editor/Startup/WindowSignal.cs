using System.Runtime.InteropServices;
using Marquee.Editor.Model;

namespace Marquee.Editor.Startup;

/// "Bring the window forward". One editor has a theme folder open (ThemeLock), so opening the same theme again asks
/// that editor to show its window, and goes no further. The editor holding the theme waits on a named event, named
/// after its lock's mutex (`Local\Marquee.Editor.<hash>.Show`, in the user's logon session); the second one sets it.
///
/// Windows lets only the program the user last used take the foreground, which is the second editor, just started;
/// it lets any process take it before setting the event (AllowSetForegroundWindow), so the first one's window can
/// come forward rather than flash in the taskbar.
public sealed class WindowSignal : IDisposable
{
    /// How long Send keeps trying while the editor that has the theme is still starting: it takes the lock before it
    /// listens.
    public static readonly TimeSpan SendPatience = TimeSpan.FromSeconds(3);

    const int AsfwAny = -1;

    readonly EventWaitHandle _event;
    readonly ManualResetEvent _stop = new(false);
    readonly Thread _listener;
    bool _disposed;

    // A thread of its own rather than a thread-pool registered wait: Dispose joins it, so the last handle to the
    // event closes before Dispose returns. The pool can report an unregistered wait done before it lets go of the
    // handle, which left the name, and so a Send that succeeds, for a moment after the editor closed. The thread
    // closes both handles itself as it ends, so they're released even if Dispose stops waiting for it.
    WindowSignal(EventWaitHandle signal, SynchronizationContext ui, Action show)
    {
        _event = signal;
        _listener = new Thread(() =>
        {
            try
            {
                // Stop first: WaitAny returns the lowest signalled index, so a stream of signals can't hold it open.
                WaitHandle[] handles = [_stop, _event];
                while (WaitHandle.WaitAny(handles) == 1) ui.Post(_ => show(), null);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
                // The UI is shutting down and can't take the post: stop listening rather than take the editor down.
            }
            finally
            {
                _event.Dispose();
                _stop.Dispose();
            }
        })
        {
            IsBackground = true,
            Name = "Marquee window signal",
        };
        _listener.Start();
    }

    /// The event's name for `themeFolder`.
    public static string NameFor(string themeFolder) => ThemeIdentity.MutexName(themeFolder) + ".Show";

    /// Listens for `themeFolder`'s signal until disposed, posting `show` to `ui` each time it comes. `ui.Post` must not
    /// block: Dispose waits for the listener. Null when the name is held by something this user can't open: the
    /// editor works on, and a second one says the theme is open already instead of bringing this window forward.
    public static WindowSignal? Listen(string themeFolder, SynchronizationContext ui, Action show)
    {
        EventWaitHandle signal;
        try
        {
            signal = new EventWaitHandle(false, EventResetMode.AutoReset, NameFor(themeFolder));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            return null;
        }

        return new WindowSignal(signal, ui, show);
    }

    /// Asks the editor that has `themeFolder` open to show its window. False when none answered within `patience`
    /// (SendPatience by default): it is closing, or stuck.
    public static bool Send(string themeFolder, TimeSpan? patience = null)
    {
        var until = DateTime.UtcNow + (patience ?? SendPatience);
        while (true)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(NameFor(themeFolder), out var signal))
                {
                    using (signal)
                    {
                        AllowSetForegroundWindow(AsfwAny);
                        return signal.Set();
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Not an event this user may set: there is no editor of theirs to ask.
                return false;
            }

            if (DateTime.UtcNow >= until) return false;
            Thread.Sleep(100);
        }
    }

    /// Signals the listener to stop and waits up to two seconds. The listener owns and closes both handles.
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _stop.Set();
        }
        catch (ObjectDisposedException)
        {
            // The listener already ended (a failed post) and closed both handles.
            return;
        }
        _listener.Join(TimeSpan.FromSeconds(2));
    }

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);
}
