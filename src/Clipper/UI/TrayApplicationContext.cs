using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Clipper.Capture;
using Microsoft.Win32;

namespace Clipper.UI;

public sealed class TrayApplicationContext : ApplicationContext
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private const string AutoStartRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartValueName = "Clipper247Clipboard";

    private readonly AppConfig _config;
    private readonly ClipboardWatcherEngine _engine;
    private readonly NotifyIcon _trayIcon;
    private readonly TrayFlyoutForm _flyout;
    private readonly System.Windows.Forms.Timer _trayStatusTimer;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _registeredWait;

    private readonly Icon _iconWatching;
    private readonly Icon _iconPrivate;
    private readonly Icon _iconPaused;

    private ToolStripMenuItem _miPauseResume = null!;
    private ToolStripMenuItem _miPrivateMode = null!;
    private ToolStripMenuItem _miAutoStart = null!;

    public TrayApplicationContext(bool showFlyoutOnStartup)
    {
        _config = AppConfig.Load();
        _engine = new ClipboardWatcherEngine(_config);

        _iconWatching = CreateClipboardIcon(Color.FromArgb(56, 189, 248), Color.FromArgb(34, 197, 94));
        _iconPrivate = CreateClipboardIcon(Color.FromArgb(168, 85, 247), Color.FromArgb(192, 132, 252));
        _iconPaused = CreateClipboardIcon(Color.FromArgb(148, 163, 184), Color.FromArgb(239, 68, 68));

        _flyout = new TrayFlyoutForm(_config, _engine);
        _flyout.Icon = _iconWatching;
        _flyout.OnStateChanged += SyncTrayMenuChecks;

        _engine.OnItemCaptured += () =>
        {
            if (_flyout.IsHandleCreated && _flyout.Visible)
                _flyout.BeginInvoke(_flyout.RefreshViewNow);
        };

        _trayIcon = new NotifyIcon
        {
            Icon = _iconWatching,
            Text = "Clipper 24/7 — Histórico de Ctrl+C",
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

        _trayStatusTimer = new System.Windows.Forms.Timer { Interval = 2000 };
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
            _flyout.ShowNearTray();
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(24, 28, 38),
            ForeColor = Color.FromArgb(235, 240, 250),
            Font = new Font("Segoe UI", 9f)
        };

        var miOpen = new ToolStripMenuItem("📋 Abrir Painel Clipper (Ctrl+C)");
        miOpen.Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold);
        miOpen.Click += (_, _) => _flyout.ShowNearTray();

        var miSaveNow = new ToolStripMenuItem("⚡ Salvar Bloco / Resumo Agora");
        miSaveNow.Click += (_, _) =>
        {
            _engine.SaveBlockNow();
            _flyout.RefreshViewNow();
            _flyout.ShowNearTray();
        };

        _miPauseResume = new ToolStripMenuItem("⏸️ Pausar Captura");
        _miPauseResume.Click += (_, _) =>
        {
            _engine.SetPaused(!_engine.IsPaused);
            SyncTrayMenuChecks();
            UpdateTrayVisuals();
            _flyout.RefreshViewNow();
        };

        _miPrivateMode = new ToolStripMenuItem("🔒 Modo Privado");
        _miPrivateMode.Click += (_, _) =>
        {
            _engine.SetPrivateMode(!_engine.IsPrivateMode);
            SyncTrayMenuChecks();
            UpdateTrayVisuals();
            _flyout.RefreshViewNow();
        };

        _miAutoStart = new ToolStripMenuItem("🚀 Iniciar junto com o Windows (24/7)");
        _miAutoStart.Click += (_, _) =>
        {
            SetWindowsAutoStart(!IsWindowsAutoStartEnabled());
            SyncTrayMenuChecks();
        };

        var miOpenTodayMd = new ToolStripMenuItem("📄 Abrir Documento de Hoje (.md)");
        miOpenTodayMd.Click += (_, _) =>
        {
            string mdPath = _engine.SaveBlockNow();
            if (File.Exists(mdPath))
                Process.Start(new ProcessStartInfo(mdPath) { UseShellExecute = true });
        };

        var miOpenFolder = new ToolStripMenuItem("📂 Abrir Pasta de Logs");
        miOpenFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(_config.LogsFolder);
            Process.Start("explorer.exe", $"\"{_config.LogsFolder}\"");
        };

        var miExit = new ToolStripMenuItem("❌ Sair do Clipper");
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
        _miPauseResume.Text = _engine.IsPaused ? "▶️ Retomar Captura" : "⏸️ Pausar Captura";
        _miPrivateMode.Checked = _engine.IsPrivateMode;
        _miAutoStart.Checked = IsWindowsAutoStartEnabled();
    }

    private void UpdateTrayVisuals()
    {
        var snap = _engine.GetLiveSnapshot();
        Icon targetIcon = snap.State switch
        {
            ClipperState.Watching => _iconWatching,
            ClipperState.PrivateMode => _iconPrivate,
            _ => _iconPaused
        };

        if (!ReferenceEquals(_trayIcon.Icon, targetIcon))
            _trayIcon.Icon = targetIcon;

        string statusText = snap.State switch
        {
            ClipperState.Watching => $"Clipper [{snap.CurrentBlockSlot}]: {snap.TotalClips} itens ({snap.UrlClips} URLs)",
            ClipperState.PrivateMode => $"Clipper [{snap.CurrentBlockSlot}]: Modo Privado",
            _ => "Clipper: Pausado"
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
        catch { return false; }
    }

    private static void SetWindowsAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoStartRegKey, true);
            if (key == null) return;
            if (enable)
                key.SetValue(AutoStartValueName, $"\"{Application.ExecutablePath}\" --tray");
            else
                key.DeleteValue(AutoStartValueName, false);
        }
        catch { }
    }

    private static Icon CreateClipboardIcon(Color accentColor, Color dotColor)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(20, 24, 34));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var ringPen = new Pen(accentColor, 2.2f);
            g.DrawEllipse(ringPen, 3, 3, 26, 26);

            using var boardPen = new Pen(Color.White, 1.8f);
            g.DrawRectangle(boardPen, 10, 10, 12, 14);
            g.DrawLine(boardPen, 13, 8, 19, 8);
            g.DrawLine(boardPen, 13, 15, 19, 15);
            g.DrawLine(boardPen, 13, 19, 18, 19);

            using var dotBrush = new SolidBrush(dotColor);
            g.FillEllipse(dotBrush, 21, 2, 9, 9);
        }

        IntPtr hIcon = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(hIcon).Clone(); }
        finally { DestroyIcon(hIcon); }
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
        _iconPrivate.Dispose();
        _iconPaused.Dispose();

        base.ExitThreadCore();
    }
}
