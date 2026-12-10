using Ears.UI;

namespace Ears;

internal static class Program
{
    public const string ShowFlyoutEventName = @"Local\Ears_24_7_ShowFlyout_Event";
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    static void Main(string[] args)
    {
        bool createdNew;
        _singleInstanceMutex = new Mutex(true, @"Local\Ears_24_7_AudioBlackbox_Mutex", out createdNew);
        if (!createdNew)
        {
            // Signal the running instance to pop up its Flyout UI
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
}
