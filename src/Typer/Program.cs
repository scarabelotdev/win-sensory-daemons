using Typer.UI;

namespace Typer;

internal static class Program
{
    public const string ShowFlyoutEventName = @"Local\Typer_24_7_ShowFlyout_Event";
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => LogFatal("UI ThreadException", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                LogFatal("UnhandledException", ex);
        };

        bool createdNew;
        _singleInstanceMutex = new Mutex(true, @"Local\Typer_24_7_KeyVision_Mutex", out createdNew);
        if (!createdNew)
        {
            try
            {
                using var evt = EventWaitHandle.OpenExisting(ShowFlyoutEventName);
                evt.Set();
            }
            catch { }
            return;
        }

        ApplicationConfiguration.Initialize();

        bool startHiddenInTray = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        Application.Run(new TrayApplicationContext(showFlyoutOnStartup: !startHiddenInTray));

        GC.KeepAlive(_singleInstanceMutex);
    }

    public static void LogFatal(string source, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppConfig.BaseDir);
            string logPath = Path.Combine(AppConfig.BaseDir, "typer_error.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex}\n\n");
        }
        catch { }
    }
}
