using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Ears.Audio;
using Microsoft.Win32;

namespace Ears.UI;

public sealed class TrayApplicationContext : ApplicationContext
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private const string AutoStartRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartValueName = "Ears247AudioBlackbox";

    private readonly AppConfig _config;
    private readonly AudioEngine _engine;
    private readonly NotifyIcon _trayIcon;
    private readonly TrayFlyoutForm _flyout;
    private readonly System.Windows.Forms.Timer _trayStatusTimer;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _registeredWait;

    private readonly Icon _iconRecording;
    private readonly Icon _iconStandby;
    private readonly Icon _iconPaused;

    private ToolStripMenuItem _miPauseResume = null!;
    private ToolStripMenuItem _miMicOff = null!;
    private ToolStripMenuItem _miMicMixed = null!;
    private ToolStripMenuItem _miMicSeparate = null!;
    private ToolStripMenuItem _miSmartSilence = null!;
    private ToolStripMenuItem _miQ32 = null!;
    private ToolStripMenuItem _miQ64 = null!;
    private ToolStripMenuItem _miQ96 = null!;
    private ToolStripMenuItem _miQ128 = null!;
    private ToolStripMenuItem _miAutoStart = null!;

    public TrayApplicationContext(bool showFlyoutOnStartup)
    {
        _config = AppConfig.Load();
        _engine = new AudioEngine(_config);

        _iconRecording = CreateStateIcon(Color.FromArgb(34, 197, 94), Color.FromArgb(239, 68, 68));
        _iconStandby = CreateStateIcon(Color.FromArgb(56, 189, 248), Color.FromArgb(14, 165, 233));
        _iconPaused = CreateStateIcon(Color.FromArgb(148, 163, 184), Color.FromArgb(245, 158, 11));

        _flyout = new TrayFlyoutForm(_config, _engine);
        _flyout.Icon = _iconRecording;
        _flyout.OnConfigModified += SyncTrayMenuChecks;

        _trayIcon = new NotifyIcon
        {
            Icon = _iconStandby,
            Text = "Ears 24/7 — Escutando (64 kbps Opus)",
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

        _trayStatusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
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

        var miOpen = new ToolStripMenuItem("🎛️ Abrir Painel Ears (Player & VU Meter)");
        miOpen.Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold);
        miOpen.Click += (_, _) => _flyout.ShowNearTray();

        var miSplitNow = new ToolStripMenuItem("⚡ Salvar/Cortar Trecho Agora");
        miSplitNow.Click += (_, _) =>
        {
            string? saved = _engine.SplitAndSaveNow();
            _flyout.ShowNearTray();
            if (saved != null) _flyout.PlayFile(saved);
        };

        _miPauseResume = new ToolStripMenuItem("⏸️ Pausar Escuta");
        _miPauseResume.Click += (_, _) =>
        {
            _engine.SetPaused(!_engine.IsPaused);
            SyncTrayMenuChecks();
            UpdateTrayVisuals();
        };

        // Microphone Submenu
        var miMicRoot = new ToolStripMenuItem("🎙️ Microfone");
        _miMicOff = new ToolStripMenuItem("Desligado (Só Áudio do PC)", null, (_, _) => SetMicMode(MicRecordingMode.Off));
        _miMicMixed = new ToolStripMenuItem("Mixado no mesmo arquivo (_mix.ogg)", null, (_, _) => SetMicMode(MicRecordingMode.Mixed));
        _miMicSeparate = new ToolStripMenuItem("Em faixa/arquivo separado (_pc.ogg + _mic.ogg)", null, (_, _) => SetMicMode(MicRecordingMode.SeparateTrack));
        miMicRoot.DropDownItems.AddRange(new ToolStripItem[] { _miMicOff, _miMicMixed, _miMicSeparate });

        // Quality Submenu
        var miQualRoot = new ToolStripMenuItem("🎧 Qualidade Opus (.ogg)");
        _miQ32 = new ToolStripMenuItem("Opus 32 kbps (~1.4 MB / 6m)", null, (_, _) => SetQuality(32));
        _miQ64 = new ToolStripMenuItem("Opus 64 kbps (~2.8 MB / 6m — Recomendado)", null, (_, _) => SetQuality(64));
        _miQ96 = new ToolStripMenuItem("Opus 96 kbps (~4.3 MB / 6m)", null, (_, _) => SetQuality(96));
        _miQ128 = new ToolStripMenuItem("Opus 128 kbps (~5.7 MB / 6m)", null, (_, _) => SetQuality(128));
        miQualRoot.DropDownItems.AddRange(new ToolStripItem[] { _miQ32, _miQ64, _miQ96, _miQ128 });

        _miSmartSilence = new ToolStripMenuItem("🛡️ Pular Silêncio c/ Pre-Roll Zero-Loss (RAM)");
        _miSmartSilence.Click += (_, _) =>
        {
            _config.SmartSilenceZeroLoss = !_config.SmartSilenceZeroLoss;
            _config.Save();
            _engine.UpdateConfigAndRestartChunk();
            _flyout.SyncConfigControls();
            SyncTrayMenuChecks();
        };

        _miAutoStart = new ToolStripMenuItem("🚀 Iniciar junto com o Windows (24/7)");
        _miAutoStart.Click += (_, _) =>
        {
            SetWindowsAutoStart(!IsWindowsAutoStartEnabled());
            SyncTrayMenuChecks();
        };

        var miOpenFolder = new ToolStripMenuItem("📂 Abrir Pasta de Gravações");
        miOpenFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(_config.RecordingsFolder);
            Process.Start("explorer.exe", $"\"{_config.RecordingsFolder}\"");
        };

        var miExit = new ToolStripMenuItem("❌ Sair do Ears");
        miExit.Click += (_, _) => ExitThread();

        menu.Items.AddRange(new ToolStripItem[]
        {
            miOpen,
            miSplitNow,
            _miPauseResume,
            new ToolStripSeparator(),
            miMicRoot,
            miQualRoot,
            _miSmartSilence,
            _miAutoStart,
            new ToolStripSeparator(),
            miOpenFolder,
            new ToolStripSeparator(),
            miExit
        });

        return menu;
    }

    private void SetMicMode(MicRecordingMode mode)
    {
        _config.MicMode = mode;
        _config.Save();
        _engine.UpdateConfigAndRestartChunk();
        _flyout.SyncConfigControls();
        SyncTrayMenuChecks();
    }

    private void SetQuality(int kbps)
    {
        _config.BitrateKbps = kbps;
        _config.Save();
        _engine.UpdateConfigAndRestartChunk();
        _flyout.SyncConfigControls();
        SyncTrayMenuChecks();
    }

    private void SyncTrayMenuChecks()
    {
        _miPauseResume.Text = _engine.IsPaused ? "▶️ Retomar Escuta" : "⏸️ Pausar Escuta";
        _miMicOff.Checked = _config.MicMode == MicRecordingMode.Off;
        _miMicMixed.Checked = _config.MicMode == MicRecordingMode.Mixed;
        _miMicSeparate.Checked = _config.MicMode == MicRecordingMode.SeparateTrack;

        _miQ32.Checked = _config.BitrateKbps <= 32;
        _miQ64.Checked = _config.BitrateKbps is > 32 and <= 64;
        _miQ96.Checked = _config.BitrateKbps is > 64 and <= 96;
        _miQ128.Checked = _config.BitrateKbps > 96;

        _miSmartSilence.Checked = _config.SmartSilenceZeroLoss;
        _miAutoStart.Checked = IsWindowsAutoStartEnabled();
    }

    private void UpdateTrayVisuals()
    {
        var st = _engine.State;
        Icon targetIcon = st switch
        {
            EngineState.Recording => _iconRecording,
            EngineState.ArmedStandby => _iconStandby,
            _ => _iconPaused
        };

        if (!ReferenceEquals(_trayIcon.Icon, targetIcon))
        {
            _trayIcon.Icon = targetIcon;
        }

        string statusText = st switch
        {
            EngineState.Recording => $"Ears: Gravando ({_engine.CurrentChunkElapsed:mm\\:ss}/06:00 • {_config.BitrateKbps}k)",
            EngineState.ArmedStandby => $"Ears: Vigiando (RAM Pre-Roll • {_config.BitrateKbps}k)",
            _ => "Ears: Pausado"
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

    private static Icon CreateStateIcon(Color ringColor, Color dotColor)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(20, 24, 34));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var ringPen = new Pen(ringColor, 3f);
            g.DrawEllipse(ringPen, 3, 3, 26, 26);

            // Sound wave bars inside icon
            using var wavePen = new Pen(Color.White, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(wavePen, 10, 16, 10, 20);
            g.DrawLine(wavePen, 15, 11, 15, 21);
            g.DrawLine(wavePen, 20, 14, 20, 20);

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

        _iconRecording.Dispose();
        _iconStandby.Dispose();
        _iconPaused.Dispose();

        base.ExitThreadCore();
    }
}
