using System.Windows;
using Marquee.Editor.Session;
using Marquee.Editor.Shell;
using Marquee.Editor.Startup;

namespace Marquee.Editor;

/// MarqueeEditor.exe. It refuses to run elevated, finds the theme from its arguments or config.yaml, opens it
/// (EditorStartup), and shows the window; when there is nothing to show (refused, declined, or the theme is open in
/// another editor, which comes forward instead) it exits.
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var environment = EditorEnvironment.ForThisUser();
        var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("WPF starts with a UI context.");
        var args = e.Args;
        if (args is ["--import"])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var imported = await EditorStartup.ImportAsync(environment);
            if (imported.Folder is null) { Shutdown(imported.ExitCode); return; }
            args = [imported.Folder];
        }
        if (args is ["--new"])
        {
            if (environment.IsElevated()) { environment.Dialogs.ShowError(Marquee.Editor.Resources.Strings.RefuseElevated); Shutdown(1); return; }
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            using var start = new Start.StartViewModel(environment);
            if (new Start.StartView(start).ShowDialog() != true || start.ChosenFolder is not { } folder) { Shutdown(); return; }
            args = [folder];
        }
        if (EditorStartup.Open(args, environment, ui) is not { } workspace)
        {
            Shutdown(1);
            return;
        }

        var window = new MainWindow(new MainViewModel(environment, workspace, ui));
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
    }
}
