using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Seer.Tracking;

namespace Seer.UI;

public sealed class TrayApplicationContext : ApplicationContext
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private const string AutoStartRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartValueName = "Seer247WindowVision";

    private readonly AppConfig _config;
    private readonly WindowTrackerEngine _engine;
    private readonly NotifyIcon _trayIcon;
    private readonly TrayFlyoutForm _flyout;
    private readonly System.Windows.Forms.Timer _trayStatusTimer;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _registeredWait;

    private readonly Icon _iconWatching;
    private readonly Icon _iconAfk;
    private readonly Icon _iconPrivate;
    private readonly Icon _iconPaused;

    private ToolStripMenuItem _miPauseResume = null!;
    private ToolStripMenuItem _miPrivateMode = null!;
    private ToolStripMenuItem _miAutoStart = null!;

    public TrayApplicationContext(bool showFlyoutOnStartup)
    {
        _config = AppConfig.Load();
        _engine = new WindowTrackerEngine(_config);

        _iconWatching = CreateEyeIcon(Color.FromArgb(56, 189, 248), Color.FromArgb(34, 197, 94));
        _iconAfk = CreateEyeIcon(Color.FromArgb(245, 158, 11), Color.FromArgb(245, 158, 11));
        _iconPrivate = CreateEyeIcon(Color.FromArgb(168, 85, 247), Color.FromArgb(192, 132, 252));
        _iconPaused = CreateEyeIcon(Color.FromArgb(148, 163, 184), Color.FromArgb(239, 68, 68));

        _flyout = new TrayFlyoutForm(_config, _engine);
        _flyout.Icon = _iconWatching;
        _flyout.OnStateChanged += SyncTrayMenuChecks;

        _trayIcon = new NotifyIcon
        {
            Icon = _iconWatching,
            Text = "Seer 24/7 — Watching windows",
            Visible = true,
            ContextMenuStrip = BuildContextMenu()
        };

        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                if (_flyout.Visible)
                    _flyout.HideFlyout();
                else
                    _flyout.ShowNearTray();
            }
        };

        _trayStatusTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _trayStatusTimer.Tick += (_, _) => UpdateTrayVisuals();
        _trayStatusTimer.Start();

        UpdateTrayVisuals();
        SyncTrayMenuChecks();

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowFlyoutEventName);
        _registeredWait = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) =>
            {
                if (_flyout.IsHandleCreated)
                    _flyout.BeginInvoke(_flyout.ShowNearTray);
            },
            null,
            -1,
            false);

        if (showFlyoutOnStartup)
        {
            _flyout.ShowNearTray();
        }
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(24, 28, 38),
            ForeColor = Color.FromArgb(235, 240, 250),
            Font = new Font("Segoe UI", 9f)
        };

        var miOpen = new ToolStripMenuItem("Open Seer Panel (Windows & Blocks)");
        miOpen.Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold);
        miOpen.Click += (_, _) => _flyout.ShowNearTray();

        var miSaveNow = new ToolStripMenuItem("Save Block / Summary Now");
        miSaveNow.Click += (_, _) =>
        {
            _engine.SaveBlockNow();
            _flyout.RefreshViewNow();
            _flyout.ShowNearTray();
        };

        _miPauseResume = new ToolStripMenuItem("Pause Watching");
        _miPauseResume.Click += (_, _) =>
        {
            _engine.SetPaused(!_engine.IsPaused);
            SyncTrayMenuChecks();
            UpdateTrayVisuals();
            _flyout.RefreshViewNow();
        };

        _miPrivateMode = new ToolStripMenuItem("Private Mode (Hide Window Titles)");
        _miPrivateMode.Click += (_, _) =>
        {
            _engine.SetPrivateMode(!_engine.IsPrivateMode);
            SyncTrayMenuChecks();
            UpdateTrayVisuals();
            _flyout.RefreshViewNow();
        };

        _miAutoStart = new ToolStripMenuItem("Start with Windows (24/7)");
        _miAutoStart.Click += (_, _) =>
        {
            SetWindowsAutoStart(!IsWindowsAutoStartEnabled());
            SyncTrayMenuChecks();
        };

        var miOpenTodayMd = new ToolStripMenuItem("Open Today's Log (.md)");
        miOpenTodayMd.Click += (_, _) =>
        {
            string mdPath = _engine.SaveBlockNow();
            if (File.Exists(mdPath))
            {
                Process.Start(new ProcessStartInfo(mdPath) { UseShellExecute = true });
            }
        };

        var miOpenFolder = new ToolStripMenuItem("Open Logs Folder");
        miOpenFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(_config.LogsFolder);
            Process.Start("explorer.exe", $"\"{_config.LogsFolder}\"");
        };

        var miExit = new ToolStripMenuItem("Exit Seer");
        miExit.Click += (_, _) => ExitThread();

        menu.Items.AddRange(new ToolStripItem[]
        {
            miOpen,
            miSaveNow,
            _miPauseResume,
            _miPrivateMode,
            new ToolStripSeparator(),
            _miAutoStart,
            miOpenTodayMd,
            miOpenFolder,
            new ToolStripSeparator(),
            miExit
        });

        return menu;
    }

    private void SyncTrayMenuChecks()
    {
        _miPauseResume.Text = _engine.IsPaused ? "Resume Watching" : "Pause Watching";
        _miPrivateMode.Checked = _engine.IsPrivateMode;
        _miAutoStart.Checked = IsWindowsAutoStartEnabled();
    }

    private void UpdateTrayVisuals()
    {
        var snap = _engine.GetLiveSnapshot();
        Icon targetIcon = snap.State switch
        {
            TrackerState.Watching => _iconWatching,
            TrackerState.AfkIdle => _iconAfk,
            TrackerState.PrivateMode => _iconPrivate,
            _ => _iconPaused
        };

        if (!ReferenceEquals(_trayIcon.Icon, targetIcon))
        {
            _trayIcon.Icon = targetIcon;
        }

        string statusText = snap.State switch
        {
            TrackerState.Watching => $"Seer [{snap.CurrentBlockSlot}]: {snap.ActiveProcess} ({snap.BlockOpenWindowCount} windows)",
            TrackerState.AfkIdle => $"Seer [{snap.CurrentBlockSlot}]: AFK ({snap.IdleSeconds}s)",
            TrackerState.PrivateMode => $"Seer [{snap.CurrentBlockSlot}]: Private Mode",
            _ => "Seer: Paused"
        };

        if (statusText.Length > 63)
            statusText = statusText[..63];

        _trayIcon.Text = statusText;
    }

    private static bool IsWindowsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoStartRegKey, false);
            return key?.GetValue(AutoStartValueName) != null;
        }
        catch
        {
            return false;
        }
    }

    private static void SetWindowsAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoStartRegKey, true);
            if (key == null) return;
            if (enable)
            {
                string exePath = Application.ExecutablePath;
                key.SetValue(AutoStartValueName, $"\"{exePath}\" --tray");
            }
            else
            {
                key.DeleteValue(AutoStartValueName, false);
            }
        }
        catch { }
    }

    private static Icon CreateEyeIcon(Color irisColor, Color dotColor)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(20, 24, 34));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var ringPen = new Pen(irisColor, 2.2f);
            g.DrawEllipse(ringPen, 3, 3, 26, 26);

            // Stylized eye almond + pupil
            using var eyePen = new Pen(Color.White, 2f);
            g.DrawArc(eyePen, 7, 10, 18, 12, 180, 180);
            g.DrawArc(eyePen, 7, 10, 18, 12, 0, 180);

            using var pupilBrush = new SolidBrush(irisColor);
            g.FillEllipse(pupilBrush, 13, 13, 6, 6);

            // Status badge dot in top-right corner
            using var dotBrush = new SolidBrush(dotColor);
            g.FillEllipse(dotBrush, 21, 2, 9, 9);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    protected override void ExitThreadCore()
    {
        try { _registeredWait.Unregister(null); } catch { }
        try { _showEvent.Dispose(); } catch { }
        _trayStatusTimer.Stop();
        _trayStatusTimer.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _flyout.Dispose();
        _engine.Dispose();

        _iconWatching.Dispose();
        _iconAfk.Dispose();
        _iconPrivate.Dispose();
        _iconPaused.Dispose();

        base.ExitThreadCore();
    }
}
