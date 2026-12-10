using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using Ears.Audio;
using NAudio.Wave;

namespace Ears.UI;

public sealed class TrayFlyoutForm : Form
{
    private readonly AppConfig _config;
    private readonly AudioEngine _engine;
    private readonly System.Windows.Forms.Timer _uiTimer;

    // Header & status controls
    private readonly Label _lblStateTitle;
    private readonly Label _lblStateSubtitle;
    private readonly Button _btnPauseResume;
    private readonly Button _btnSplitNow;

    // VU meter panels
    private readonly VuMeterControl _vuPc;
    private readonly VuMeterControl _vuMic;
    private readonly Button _btnMicMode;
    private readonly Button _btnSilenceMode;
    private readonly ComboBox _cmbQuality;

    // Recordings list
    private readonly ListView _lvRecordings;
    private readonly Button _btnOpenFolder;

    // Built-in Ogg Opus Mini-Player
    private readonly Label _lblNowPlaying;
    private readonly Button _btnPlayPause;
    private readonly Button _btnBack10;
    private readonly Button _btnFwd10;
    private readonly TrackBar _seekBar;
    private readonly Label _lblPlayerTime;

    private WaveOutEvent? _waveOut;
    private OggOpusFileReader? _oggReader;
    private string? _playingFilePath;
    private bool _isUserDraggingSeek;

    public event Action? OnConfigModified;

    public TrayFlyoutForm(AppConfig config, AudioEngine engine)
    {
        _config = config;
        _engine = engine;

        Text = "Ears — Escuta 24/7 (Zero-Loss)";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(460, 610);
        BackColor = Color.FromArgb(18, 20, 26);
        ForeColor = Color.FromArgb(235, 238, 245);
        Font = new Font("Segoe UI", 9.25f, FontStyle.Regular);
        DoubleBuffered = true;
        ShowInTaskbar = true;

        // 1. TOP STATUS CARD
        var pnlHeader = new Panel
        {
            Location = new Point(14, 12),
            Size = new Size(416, 86),
            BackColor = Color.FromArgb(26, 30, 40)
        };

        _lblStateTitle = new Label
        {
            Location = new Point(14, 10),
            Size = new Size(265, 24),
            Font = new Font("Segoe UI Semibold", 11f, FontStyle.Bold),
            ForeColor = Color.FromArgb(74, 222, 128),
            Text = "● ESCUTANDO ATIVO"
        };

        _lblStateSubtitle = new Label
        {
            Location = new Point(14, 36),
            Size = new Size(265, 40),
            Font = new Font("Segoe UI", 8.75f),
            ForeColor = Color.FromArgb(165, 175, 195),
            Text = "Bloco: 00:00 / 06:00 • 0 KB\nPre-Roll 2.5s ativo na RAM"
        };

        _btnSplitNow = CreateFlatButton("⚡ Salvar Agora", new Point(286, 10), new Size(118, 30), Color.FromArgb(37, 99, 235));
        _btnSplitNow.Click += (_, _) =>
        {
            string? path = _engine.SplitAndSaveNow();
            RefreshRecordingsList();
            if (path != null && File.Exists(path))
            {
                PlayFile(path);
            }
        };

        _btnPauseResume = CreateFlatButton("⏸ Pausar", new Point(286, 46), new Size(118, 30), Color.FromArgb(45, 52, 68));
        _btnPauseResume.Click += (_, _) =>
        {
            _engine.SetPaused(!_engine.IsPaused);
            UpdateUiTick();
            OnConfigModified?.Invoke();
        };

        pnlHeader.Controls.AddRange(new Control[] { _lblStateTitle, _lblStateSubtitle, _btnSplitNow, _btnPauseResume });

        // 2. LIVE VU METERS CARD
        var pnlMeters = new Panel
        {
            Location = new Point(14, 106),
            Size = new Size(416, 104),
            BackColor = Color.FromArgb(26, 30, 40)
        };

        var lblPcMeter = new Label
        {
            Location = new Point(12, 10),
            Size = new Size(390, 18),
            Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(190, 200, 220),
            Text = $"🖥️ Som do PC (WASAPI Loopback)"
        };

        _vuPc = new VuMeterControl
        {
            Location = new Point(12, 30),
            Size = new Size(392, 16),
            BarColor = Color.FromArgb(56, 189, 248)
        };

        var lblMicMeter = new Label
        {
            Location = new Point(12, 54),
            Size = new Size(240, 18),
            Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(190, 200, 220),
            Text = "🎙️ Microfone"
        };

        _btnMicMode = CreateFlatButton(GetMicButtonText(), new Point(256, 50), new Size(148, 24), GetMicButtonColor());
        _btnMicMode.Font = new Font("Segoe UI Semibold", 8f, FontStyle.Bold);
        _btnMicMode.Click += (_, _) =>
        {
            _config.MicMode = _config.MicMode switch
            {
                MicRecordingMode.Off => MicRecordingMode.Mixed,
                MicRecordingMode.Mixed => MicRecordingMode.SeparateTrack,
                _ => MicRecordingMode.Off
            };
            _config.Save();
            _engine.UpdateConfigAndRestartChunk();
            SyncConfigControls();
            OnConfigModified?.Invoke();
        };

        _vuMic = new VuMeterControl
        {
            Location = new Point(12, 78),
            Size = new Size(392, 16),
            BarColor = Color.FromArgb(168, 85, 247)
        };

        pnlMeters.Controls.AddRange(new Control[] { lblPcMeter, _vuPc, lblMicMeter, _btnMicMode, _vuMic });

        // 3. QUALITY & SILENCE BAR
        var pnlOptions = new Panel
        {
            Location = new Point(14, 218),
            Size = new Size(416, 44),
            BackColor = Color.FromArgb(26, 30, 40)
        };

        var lblQual = new Label
        {
            Location = new Point(12, 12),
            Size = new Size(68, 20),
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = Color.FromArgb(175, 185, 205),
            Text = "Qualidade:"
        };

        _cmbQuality = new ComboBox
        {
            Location = new Point(80, 9),
            Size = new Size(155, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(38, 44, 58),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _cmbQuality.Items.AddRange(new object[]
        {
            "Opus 32 kbps (~1.4 MB)",
            "Opus 64 kbps (~2.8 MB)",
            "Opus 96 kbps (~4.3 MB)",
            "Opus 128 kbps (~5.7 MB)"
        });
        SelectQualityComboFromConfig();
        _cmbQuality.SelectedIndexChanged += (_, _) =>
        {
            int newBitrate = _cmbQuality.SelectedIndex switch
            {
                0 => 32,
                1 => 64,
                2 => 96,
                3 => 128,
                _ => 64
            };
            if (_config.BitrateKbps != newBitrate)
            {
                _config.BitrateKbps = newBitrate;
                _config.Save();
                _engine.UpdateConfigAndRestartChunk();
                OnConfigModified?.Invoke();
            }
        };

        _btnSilenceMode = CreateFlatButton(GetSilenceButtonText(), new Point(244, 8), new Size(162, 28), GetSilenceButtonColor());
        _btnSilenceMode.Font = new Font("Segoe UI Semibold", 8f, FontStyle.Bold);
        _btnSilenceMode.Click += (_, _) =>
        {
            _config.SmartSilenceZeroLoss = !_config.SmartSilenceZeroLoss;
            _config.Save();
            _engine.UpdateConfigAndRestartChunk();
            SyncConfigControls();
            OnConfigModified?.Invoke();
        };

        pnlOptions.Controls.AddRange(new Control[] { lblQual, _cmbQuality, _btnSilenceMode });

        // 4. RECORDINGS LIST HEADER & LISTVIEW
        var lblRecHeader = new Label
        {
            Location = new Point(16, 270),
            Size = new Size(270, 22),
            Font = new Font("Segoe UI Semibold", 9.25f, FontStyle.Bold),
            ForeColor = Color.FromArgb(210, 220, 235),
            Text = "Gravações Recentes (Clique p/ Ouvir):"
        };

        _btnOpenFolder = CreateFlatButton("📂 Abrir Pasta", new Point(316, 266), new Size(114, 26), Color.FromArgb(40, 46, 60));
        _btnOpenFolder.Font = new Font("Segoe UI", 8.25f);
        _btnOpenFolder.Click += (_, _) => OpenRecordingsFolderInExplorer();

        _lvRecordings = new ListView
        {
            Location = new Point(14, 296),
            Size = new Size(416, 175),
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            BackColor = Color.FromArgb(24, 27, 36),
            ForeColor = Color.FromArgb(230, 235, 245),
            BorderStyle = BorderStyle.FixedSingle,
            MultiSelect = false
        };
        _lvRecordings.Columns.Add("Arquivo / Data", 205);
        _lvRecordings.Columns.Add("Horário", 115);
        _lvRecordings.Columns.Add("Tamanho", 75);

        _lvRecordings.Click += (_, _) =>
        {
            if (_lvRecordings.SelectedItems.Count > 0 && _lvRecordings.SelectedItems[0].Tag is string path)
            {
                PlayFile(path);
            }
        };

        // 5. BUILT-IN OGG OPUS MINI-PLAYER
        var pnlPlayer = new Panel
        {
            Location = new Point(14, 480),
            Size = new Size(416, 80),
            BackColor = Color.FromArgb(26, 30, 40)
        };

        _lblNowPlaying = new Label
        {
            Location = new Point(12, 8),
            Size = new Size(392, 18),
            Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(125, 211, 252),
            Text = "🎧 Player Integrado: Selecione uma gravação acima"
        };

        _btnPlayPause = CreateFlatButton("▶", new Point(12, 34), new Size(38, 32), Color.FromArgb(37, 99, 235));
        _btnPlayPause.Click += (_, _) => TogglePlayerPlayPause();

        _btnBack10 = CreateFlatButton("-10s", new Point(54, 34), new Size(44, 32), Color.FromArgb(42, 48, 64));
        _btnBack10.Font = new Font("Segoe UI", 8f);
        _btnBack10.Click += (_, _) => SeekRelativeSeconds(-10);

        _btnFwd10 = CreateFlatButton("+10s", new Point(102, 34), new Size(44, 32), Color.FromArgb(42, 48, 64));
        _btnFwd10.Font = new Font("Segoe UI", 8f);
        _btnFwd10.Click += (_, _) => SeekRelativeSeconds(10);

        _seekBar = new TrackBar
        {
            Location = new Point(150, 34),
            Size = new Size(176, 32),
            Minimum = 0,
            Maximum = 1000,
            TickStyle = TickStyle.None,
            BackColor = Color.FromArgb(26, 30, 40)
        };
        _seekBar.MouseDown += (_, _) => _isUserDraggingSeek = true;
        _seekBar.MouseUp += (_, _) =>
        {
            if (_oggReader != null && _oggReader.Length > 0)
            {
                double frac = _seekBar.Value / 1000.0;
                _oggReader.Position = (long)(_oggReader.Length * frac);
            }
            _isUserDraggingSeek = false;
        };

        _lblPlayerTime = new Label
        {
            Location = new Point(328, 40),
            Size = new Size(82, 20),
            Font = new Font("Consolas", 8.25f),
            ForeColor = Color.FromArgb(185, 195, 215),
            Text = "00:00/00:00",
            TextAlign = ContentAlignment.MiddleRight
        };

        pnlPlayer.Controls.AddRange(new Control[]
        {
            _lblNowPlaying, _btnPlayPause, _btnBack10, _btnFwd10, _seekBar, _lblPlayerTime
        });

        Controls.AddRange(new Control[]
        {
            pnlHeader, pnlMeters, pnlOptions, lblRecHeader, _btnOpenFolder, _lvRecordings, pnlPlayer
        });

        _uiTimer = new System.Windows.Forms.Timer { Interval = 50 };
        _uiTimer.Tick += (_, _) => UpdateUiTick();

        _engine.OnRecordingListChanged += () =>
        {
            if (IsHandleCreated && Visible)
            {
                BeginInvoke(RefreshRecordingsList);
            }
        };

        FormClosing += (s, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideFlyout();
            }
        };
    }

    public void ShowNearTray()
    {
        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        Location = new Point(
            workArea.Right - Width - 14,
            workArea.Bottom - Height - 14);

        SyncConfigControls();
        RefreshRecordingsList();
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        _uiTimer.Start();
    }

    public void HideFlyout()
    {
        _uiTimer.Stop();
        Hide();
    }

    public void SyncConfigControls()
    {
        _btnMicMode.Text = GetMicButtonText();
        _btnMicMode.BackColor = GetMicButtonColor();
        _btnSilenceMode.Text = GetSilenceButtonText();
        _btnSilenceMode.BackColor = GetSilenceButtonColor();
        SelectQualityComboFromConfig();
    }

    private void SelectQualityComboFromConfig()
    {
        int idx = _config.BitrateKbps switch
        {
            <= 32 => 0,
            <= 64 => 1,
            <= 96 => 2,
            _ => 3
        };
        if (_cmbQuality.SelectedIndex != idx)
            _cmbQuality.SelectedIndex = idx;
    }

    private string GetMicButtonText() => _config.MicMode switch
    {
        MicRecordingMode.Off => "🎙️ Mic: DESLIGADO",
        MicRecordingMode.Mixed => "🎙️ Mic: MIXADO JUNTO",
        MicRecordingMode.SeparateTrack => "🎙️ Mic: ARQ. SEPARADO",
        _ => "🎙️ Mic: DESLIGADO"
    };

    private Color GetMicButtonColor() => _config.MicMode switch
    {
        MicRecordingMode.Off => Color.FromArgb(52, 58, 74),
        MicRecordingMode.Mixed => Color.FromArgb(126, 34, 206),
        MicRecordingMode.SeparateTrack => Color.FromArgb(14, 116, 144),
        _ => Color.FromArgb(52, 58, 74)
    };

    private string GetSilenceButtonText() => _config.SmartSilenceZeroLoss
        ? "🛡️ Zero-Loss (Pula Mudo)"
        : "⏺️ Gravar 24/7 Contínuo";

    private Color GetSilenceButtonColor() => _config.SmartSilenceZeroLoss
        ? Color.FromArgb(21, 128, 61)
        : Color.FromArgb(180, 83, 9);

    private void UpdateUiTick()
    {
        _vuPc.Level = _engine.PcPeakLevel;
        _vuMic.Level = _engine.MicPeakLevel;

        var state = _engine.State;
        if (state == EngineState.Paused)
        {
            _lblStateTitle.Text = "⏸ ESCUTA PAUSADA";
            _lblStateTitle.ForeColor = Color.FromArgb(251, 191, 36);
            _lblStateSubtitle.Text = "Nenhum áudio sendo gravado no momento.\nClique em Retomar para voltar a escutar.";
            _btnPauseResume.Text = "▶ Retomar";
        }
        else if (state == EngineState.ArmedStandby)
        {
            _lblStateTitle.Text = "◉ ESCUTANDO (SILÊNCIO — RAM)";
            _lblStateTitle.ForeColor = Color.FromArgb(56, 189, 248);
            _lblStateSubtitle.Text = $"Pre-Buffer de 2.5s ativo na RAM (Zero-Loss)\nQualquer som dispara sem perder 1ms ({_config.BitrateKbps} kbps)";
            _btnPauseResume.Text = "⏸ Pausar";
        }
        else
        {
            var elapsed = _engine.CurrentChunkElapsed;
            var target = TimeSpan.FromSeconds(_config.ChunkDurationSeconds);
            long kb = _engine.CurrentChunkBytes / 1024;
            _lblStateTitle.Text = $"● GRAVANDO NO DISCO ({_config.BitrateKbps} kbps)";
            _lblStateTitle.ForeColor = Color.FromArgb(74, 222, 128);
            _lblStateSubtitle.Text = $"Bloco atual: {elapsed:mm\\:ss} / {target:mm\\:ss} • {kb:N0} KB\nSaída: { Path.GetFileName(_engine.CurrentFilePath ?? "ativo.ogg") }";
            _btnPauseResume.Text = "⏸ Pausar";
        }

        // Update Mini-Player progress
        if (_oggReader != null && _waveOut != null)
        {
            var cur = _oggReader.CurrentTime;
            var tot = _oggReader.TotalTime;
            _lblPlayerTime.Text = $"{cur:mm\\:ss}/{tot:mm\\:ss}";

            if (!_isUserDraggingSeek && _oggReader.Length > 0)
            {
                int val = (int)Math.Clamp((_oggReader.Position * 1000L) / _oggReader.Length, 0, 1000);
                _seekBar.Value = val;
            }

            _btnPlayPause.Text = _waveOut.PlaybackState == PlaybackState.Playing ? "⏸" : "▶";
        }
    }

    public void RefreshRecordingsList()
    {
        var items = _engine.GetRecentRecordings(35);
        _lvRecordings.BeginUpdate();
        _lvRecordings.Items.Clear();

        foreach (var rec in items)
        {
            string label = rec.IsActive ? $"🔴 {rec.FileName} (Gravando)" : rec.FileName;
            var lvi = new ListViewItem(label)
            {
                Tag = rec.FilePath,
                ForeColor = rec.IsActive ? Color.FromArgb(134, 239, 172) : Color.FromArgb(230, 235, 245)
            };
            lvi.SubItems.Add($"{rec.StartTime:HH:mm:ss} → {rec.EndTime:HH:mm:ss}");
            lvi.SubItems.Add(FormatSize(rec.SizeBytes));
            _lvRecordings.Items.Add(lvi);
        }

        _lvRecordings.EndUpdate();
    }

    public void PlayFile(string filePath)
    {
        if (!File.Exists(filePath)) return;

        StopPlayer();
        try
        {
            _oggReader = new OggOpusFileReader(filePath);
            _waveOut = new WaveOutEvent { DesiredLatency = 120 };
            _waveOut.Init(_oggReader);
            _waveOut.Play();
            _playingFilePath = filePath;
            _lblNowPlaying.Text = $"🎧 Tocando: {Path.GetFileName(filePath)}";
            _btnPlayPause.Text = "⏸";
        }
        catch (Exception ex)
        {
            _lblNowPlaying.Text = $"⚠️ Aguardando dados no arquivo ({ex.Message})";
            StopPlayer();
        }
    }

    private void TogglePlayerPlayPause()
    {
        if (_waveOut == null || _oggReader == null)
        {
            if (_lvRecordings.Items.Count > 0 && _lvRecordings.Items[0].Tag is string firstPath)
            {
                PlayFile(firstPath);
            }
            return;
        }

        if (_waveOut.PlaybackState == PlaybackState.Playing)
        {
            _waveOut.Pause();
            _btnPlayPause.Text = "▶";
        }
        else
        {
            if (_oggReader.Position >= _oggReader.Length - 4096)
                _oggReader.Position = 0;
            _waveOut.Play();
            _btnPlayPause.Text = "⏸";
        }
    }

    private void SeekRelativeSeconds(double deltaSeconds)
    {
        if (_oggReader == null) return;
        var target = _oggReader.CurrentTime + TimeSpan.FromSeconds(deltaSeconds);
        if (target < TimeSpan.Zero) target = TimeSpan.Zero;
        if (target > _oggReader.TotalTime) target = _oggReader.TotalTime;
        _oggReader.CurrentTime = target;
    }

    public void StopPlayer()
    {
        try { _waveOut?.Stop(); } catch { }
        try { _waveOut?.Dispose(); } catch { }
        try { _oggReader?.Dispose(); } catch { }
        _waveOut = null;
        _oggReader = null;
    }

    private void OpenRecordingsFolderInExplorer()
    {
        try
        {
            string? selectedFile = _lvRecordings.SelectedItems.Count > 0
                ? _lvRecordings.SelectedItems[0].Tag as string
                : _playingFilePath ?? _engine.CurrentFilePath;

            if (!string.IsNullOrEmpty(selectedFile) && File.Exists(selectedFile))
            {
                Process.Start("explorer.exe", $"/select,\"{selectedFile}\"");
            }
            else
            {
                Directory.CreateDirectory(_config.RecordingsFolder);
                Process.Start("explorer.exe", $"\"{_config.RecordingsFolder}\"");
            }
        }
        catch { }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F0} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    private static Button CreateFlatButton(string text, Point loc, Size size, Color backColor)
    {
        var btn = new Button
        {
            Text = text,
            Location = loc,
            Size = size,
            FlatStyle = FlatStyle.Flat,
            BackColor = backColor,
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _uiTimer.Stop();
            _uiTimer.Dispose();
            StopPlayer();
        }
        base.Dispose(disposing);
    }
}

public sealed class VuMeterControl : Control
{
    private float _level;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BarColor { get; set; } = Color.FromArgb(56, 189, 248);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Level
    {
        get => _level;
        set
        {
            float clamped = Math.Clamp(value, 0f, 1f);
            if (Math.Abs(_level - clamped) > 0.002f)
            {
                _level = clamped;
                Invalidate();
            }
        }
    }

    public VuMeterControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.FromArgb(16, 18, 24));

        // Convert linear peak (0..1) into logarithmic dB scale (-60dB .. 0dB) for natural visual response
        float db = _level <= 0.0001f ? -60f : 20f * MathF.Log10(_level);
        float normalized = Math.Clamp((db + 60f) / 60f, 0f, 1f);

        int fillWidth = (int)(Width * normalized);
        if (fillWidth > 0)
        {
            using var brush = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Height),
                BarColor,
                Color.FromArgb(74, 222, 128),
                LinearGradientMode.Horizontal);
            g.FillRectangle(brush, 0, 0, fillWidth, Height);
        }

        string dbText = _level <= 0.00015f ? "SILÊNCIO" : $"{db:F1} dB";
        TextRenderer.DrawText(
            g,
            dbText,
            new Font("Consolas", 7.5f, FontStyle.Bold),
            new Rectangle(0, 0, Width - 6, Height),
            Color.FromArgb(220, 230, 245),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}
