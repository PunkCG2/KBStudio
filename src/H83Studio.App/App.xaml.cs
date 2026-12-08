using System.IO;
using H83Studio.Core;
using System.Windows;
using System.Windows.Threading;

namespace H83Studio.App;

public partial class App : Application
{
    public static string ErrorLogPath { get; } = AppFiles.In("error.log");

    /// <summary>
    /// Last line of defence: an unexpected error must never close the app (a firmware write could be running).
    /// It is logged and shown; the app keeps running.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        // Language and theme first: every text and brush the window builds depends on them.
        AppSettings.Load();
        Theme.Apply(AppSettings.Current.Theme);
        Theme.FollowSystemChanges();
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, ev) => { Log(ev.Exception); ev.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => { if (ev.ExceptionObject is Exception ex) Log(ex); };
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        e.Handled = true;
        MessageBox.Show(L.T($"Error inesperado: {e.Exception.Message}\n\nSe guardó el detalle en {ErrorLogPath}.", $"Unexpected error: {e.Exception.Message}\n\nThe details were saved to {ErrorLogPath}."),
            "KBStudio", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ErrorLogPath)!);
            File.AppendAllText(ErrorLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch (Exception) { } // logging must never throw (it runs inside catch blocks and must not hide the real error)
    }
}
