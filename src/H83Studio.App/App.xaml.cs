using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using H83Studio.Core;
using H83Studio.Core.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace H83Studio.App;

public partial class App : Application
{
    public static string ErrorLogPath { get; } = AppFiles.In("error.log");

    /// <summary>Diagnostics log in %AppData%\KBStudio\logs (about 1 MB per file, 5 files): one line per device transaction and event.</summary>
    public static TraceLogWriter DiagnosticsLog { get; } = new(new RotatingLog(AppFiles.In("logs")));

    public static string Version { get; } =
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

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
        HidTrace.Detailed = AppSettings.Current.DetailedLog;
        DiagnosticsLog.Subscribe();
        HidTrace.Event("app", TraceKind.Info, $"KBStudio {Version} · {RuntimeInformation.OSDescription} · {RuntimeInformation.FrameworkDescription}" +
            (HidTrace.Detailed ? L.T(" · registro detallado", " · detailed log") : ""));
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, ev) => { Log(ev.Exception); ev.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => { if (ev.ExceptionObject is Exception ex) Log(ex); };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        HidTrace.Event("app", TraceKind.Info, L.T("Cierre", "Exit"));
        DiagnosticsLog.Dispose(); // writes the pending polling counts
        base.OnExit(e);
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
            HidTrace.Exception(ex);
        }
        catch (Exception) { } // logging must never throw (it runs inside catch blocks and must not hide the real error)
    }
}
