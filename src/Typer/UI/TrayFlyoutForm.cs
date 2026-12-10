using System.Diagnostics;
using Typer.Capture;
using Typer.Reporting;

namespace Typer.UI;

public sealed class TrayFlyoutForm : Form
{
    private readonly AppConfig _config;
    private readonly TyperEngine _engine;
    private readonly System.Windows.Forms.Timer _uiTimer;

    private readonly Label _lblStateTitle;
    private readonly Label _lblActiveWindow;
    private readonly Label _lblBlockStats;
    private readonly Button _btnSaveBlock;
    private readonly Button _btnPauseResume;
    private readonly Button _btnPrivateMode;
    private readonly Button _btnOpenMd;
    private readonly Button _btnOpenFolder;

    private readonly Button _tabLive;
    private readonly Button _tabWindows;
    private readonly Button _tabShortcuts;

    private readonly TextBox _txtLivePreview;
    private readonly ListView _lvMain;
    private int _activeTab = 0; // 0 = Live & Sessions, 1 = By Window, 2 = Shortcuts & 6h Blocks

    public event Action? OnStateChanged;

    public TrayFlyoutForm(AppConfig config, TyperEngine engine)
    {
        _config = config;
        _engine = engine;

        Text = "Typer — Digitação & Atalhos 24/7";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(510, 660);
        BackColor = Color.FromArgb(18, 20, 26);
        ForeColor = Color.FromArgb(235, 238, 245);
        Font = new Font("Segoe UI", 9.25f, FontStyle.Regular);
        DoubleBuffered = true;
        ShowInTaskbar = true;

        var pnlHeader = new Panel
        {
            Location = new Point(14, 12),
            Size = new Size(466, 108),
            BackColor = Color.FromArgb(26, 30, 40)
        };

        _lblStateTitle = new Label
        {
            Location = new Point(14, 10),
            Size = new Size(310, 24),
            Font = new Font("Segoe UI Semibold", 11f, FontStyle.Bold),
            ForeColor = Color.FromArgb(74, 222, 128),
            Text = "● CAPTURANDO DIGITAÇÃO"
        };

        _lblActiveWindow = new Label
        {
            Location = new Point(14, 36),
            Size = new Size(310, 36),
            Font = new Font("Segoe UI", 8.75f),
            ForeColor = Color.FromArgb(220, 228, 242),
            Text = "Aguardando digitação..."
        };

        _lblBlockStats = new Label
        {
            Location = new Point(14, 76),
            Size = new Size(438, 22),
            Font = new Font("Segoe UI", 8.25f),
            ForeColor = Color.FromArgb(148, 163, 184),
            Text = "Bloco -- | 0 palavras | 0 teclas | 0 atalhos"
        };

        _btnSaveBlock = CreateFlatButton("⚡ Salvar Bloco", new Point(332, 10), new Size(122, 28), Color.FromArgb(37, 99, 235));
        _btnSaveBlock.Click += (_, _) =>
        {
            string mdPath = _engine.SaveBlockNow();
            RefreshViewNow();
            _lblBlockStats.Text = $"✓ Salvo em {Path.GetFileName(mdPath)} às {DateTime.Now:HH:mm:ss}";
        };

        _btnPauseResume = CreateFlatButton("⏸ Pausar", new Point(332, 42), new Size(122, 28), Color.FromArgb(51, 65, 85));
        _btnPauseResume.Click += (_, _) =>
        {
            _engine.SetPaused(!_engine.IsPaused);
            OnStateChanged?.Invoke();
            RefreshViewNow();
        };

        pnlHeader.Controls.AddRange(new Control[]
        {
            _lblStateTitle, _lblActiveWindow, _lblBlockStats, _btnSaveBlock, _btnPauseResume
        });

        _btnPrivateMode = CreateFlatButton("🔒 Privado (Ctrl+Alt+P)", new Point(14, 128), new Size(172, 30), Color.FromArgb(38, 44, 58));
        _btnPrivateMode.Click += (_, _) =>
        {
            _engine.SetPrivateMode(!_engine.IsPrivateMode);
            OnStateChanged?.Invoke();
            RefreshViewNow();
        };

        _btnOpenMd = CreateFlatButton("📄 Abrir .md Hoje", new Point(194, 128), new Size(140, 30), Color.FromArgb(38, 44, 58));
        _btnOpenMd.Click += (_, _) =>
        {
            string mdPath = _engine.SaveBlockNow();
            if (File.Exists(mdPath))
                Process.Start(new ProcessStartInfo(mdPath) { UseShellExecute = true });
        };

        _btnOpenFolder = CreateFlatButton("📂 Pasta Logs", new Point(342, 128), new Size(138, 30), Color.FromArgb(38, 44, 58));
        _btnOpenFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(_config.LogsFolder);
            Process.Start("explorer.exe", $"\"{_config.LogsFolder}\"");
        };

        _tabLive = CreateFlatButton("⌨️ Ao Vivo & Sessões", new Point(14, 168), new Size(154, 30), Color.FromArgb(14, 116, 144));
        _tabWindows = CreateFlatButton("📊 Por Janela", new Point(174, 168), new Size(148, 30), Color.FromArgb(30, 35, 48));
        _tabShortcuts = CreateFlatButton("⚡ Atalhos & 6h", new Point(328, 168), new Size(152, 30), Color.FromArgb(30, 35, 48));

        _tabLive.Click += (_, _) => SwitchTab(0);
        _tabWindows.Click += (_, _) => SwitchTab(1);
        _tabShortcuts.Click += (_, _) => SwitchTab(2);

        _txtLivePreview = new TextBox
        {
            Location = new Point(14, 206),
            Size = new Size(466, 92),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(13, 16, 23),
            ForeColor = Color.FromArgb(125, 211, 252),
            Font = new Font("Consolas", 9f),
            Text = "(O texto reconstruído da janela atual aparece aqui...)"
        };

        _lvMain = new ListView
        {
            Location = new Point(14, 306),
            Size = new Size(466, 302),
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(24, 28, 38),
            ForeColor = Color.FromArgb(228, 234, 245),
            Font = new Font("Segoe UI", 8.75f)
        };
        _lvMain.DoubleClick += OnListDoubleClick;

        ConfigureListColumns();

        Controls.AddRange(new Control[]
        {
            pnlHeader,
            _btnPrivateMode, _btnOpenMd, _btnOpenFolder,
            _tabLive, _tabWindows, _tabShortcuts,
            _txtLivePreview,
            _lvMain
        });

        _uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _uiTimer.Tick += (_, _) =>
        {
            if (Visible) RefreshViewNow();
        };
        _uiTimer.Start();

        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideFlyout();
            }
        };
    }

    private void SwitchTab(int tab)
    {
        _activeTab = tab;
        _tabLive.BackColor = tab == 0 ? Color.FromArgb(14, 116, 144) : Color.FromArgb(30, 35, 48);
        _tabWindows.BackColor = tab == 1 ? Color.FromArgb(14, 116, 144) : Color.FromArgb(30, 35, 48);
        _tabShortcuts.BackColor = tab == 2 ? Color.FromArgb(14, 116, 144) : Color.FromArgb(30, 35, 48);

        _txtLivePreview.Visible = tab == 0;
        if (tab == 0)
        {
            _lvMain.Location = new Point(14, 306);
            _lvMain.Size = new Size(466, 302);
        }
        else
        {
            _lvMain.Location = new Point(14, 206);
            _lvMain.Size = new Size(466, 402);
        }

        ConfigureListColumns();
        RefreshViewNow();
    }

    private void ConfigureListColumns()
    {
        _lvMain.Columns.Clear();
        if (_activeTab == 0)
        {
            _lvMain.Columns.Add("Hora", 64);
            _lvMain.Columns.Add("Janela / Projeto", 156);
            _lvMain.Columns.Add("Texto / Atalhos", 240);
        }
        else if (_activeTab == 1)
        {
            _lvMain.Columns.Add("Processo", 90);
            _lvMain.Columns.Add("Janela", 160);
            _lvMain.Columns.Add("Projeto", 88);
            _lvMain.Columns.Add("Pal.", 46, HorizontalAlignment.Right);
            _lvMain.Columns.Add("Teclas", 48, HorizontalAlignment.Right);
            _lvMain.Columns.Add("Atal.", 42, HorizontalAlignment.Right);
        }
        else
        {
            _lvMain.Columns.Add("Atalho / Bloco", 150);
            _lvMain.Columns.Add("Tipo", 80);
            _lvMain.Columns.Add("Contagem / Arquivo", 230);
        }
    }

    public void RefreshViewNow()
    {
        if (IsDisposed) return;

        var snap = _engine.GetLiveSnapshot();
        switch (snap.State)
        {
            case TyperState.Capturing:
                _lblStateTitle.Text = "● GRAVANDO DIGITAÇÃO";
                _lblStateTitle.ForeColor = Color.FromArgb(74, 222, 128);
                break;
            case TyperState.PrivateMode:
                _lblStateTitle.Text = "🔒 MODO PRIVADO (Ctrl+Alt+P)";
                _lblStateTitle.ForeColor = Color.FromArgb(192, 132, 252);
                break;
            default:
                _lblStateTitle.Text = "⏸ CAPTURA PAUSADA";
                _lblStateTitle.ForeColor = Color.FromArgb(148, 163, 184);
                break;
        }

        string titlePreview = snap.ActiveTitle.Length > 52 ? snap.ActiveTitle[..49] + "..." : snap.ActiveTitle;
        _lblActiveWindow.Text = $"Janela: [{snap.ActiveProject}] {snap.ActiveProcess}\n{titlePreview}";
        _lblBlockStats.Text = $"Bloco {snap.CurrentBlockSlot} ({snap.CurrentDate}) • {snap.TotalWords} palavras • {snap.TotalKeystrokes} teclas • {snap.TotalShortcuts} atalhos";

        _btnPauseResume.Text = snap.IsPaused ? "▶ Retomar" : "⏸ Pausar";
        _btnPrivateMode.Text = snap.IsPrivateMode ? "🔒 Privado: ON" : "🔒 Privado (Ctrl+Alt+P)";
        _btnPrivateMode.BackColor = snap.IsPrivateMode ? Color.FromArgb(109, 40, 217) : Color.FromArgb(38, 44, 58);

        if (_activeTab == 0)
        {
            string preview = string.IsNullOrEmpty(snap.LiveBufferPreview)
                ? "(Aguardando digitação na janela ativa...)"
                : snap.LiveBufferPreview.Replace("\n", Environment.NewLine);
            if (_txtLivePreview.Text != preview)
            {
                _txtLivePreview.Text = preview;
                _txtLivePreview.SelectionStart = _txtLivePreview.TextLength;
                _txtLivePreview.ScrollToCaret();
            }
        }

        _lvMain.BeginUpdate();
        try
        {
            _lvMain.Items.Clear();
            if (_activeTab == 0)
            {
                foreach (var s in snap.RecentSessions)
                {
                    string snippet = s.Text.Replace("\r", " ").Replace("\n", " ↵ ").Trim();
                    if (snippet.Length > 75) snippet = snippet[..72] + "...";
                    if (string.IsNullOrEmpty(snippet) && s.Shortcuts.Count > 0)
                        snippet = string.Join(" ", s.Shortcuts.Select(kv => $"[{kv.Key}×{kv.Value}]"));
                    var item = new ListViewItem(new[]
                    {
                        s.Start.ToString("HH:mm:ss"),
                        $"{s.ProcessName} ({s.ProjectTag})",
                        snippet
                    });
                    _lvMain.Items.Add(item);
                }
            }
            else if (_activeTab == 1)
            {
                foreach (var w in snap.TopWindows)
                {
                    var item = new ListViewItem(new[]
                    {
                        w.ProcessName,
                        w.Title,
                        w.ProjectTag,
                        w.WordCount.ToString(),
                        w.KeystrokeCount.ToString(),
                        w.ShortcutCount.ToString()
                    });
                    _lvMain.Items.Add(item);
                }
            }
            else
            {
                string dayDir = TyperLogWriter.GetDayFolder(_config, snap.CurrentDate);
                if (Directory.Exists(dayDir))
                {
                    foreach (string file in Directory.GetFiles(dayDir, "block_*.json").OrderBy(f => f))
                    {
                        var fi = new FileInfo(file);
                        var item = new ListViewItem(new[]
                        {
                            fi.Name,
                            "Bloco 6h",
                            $"{fi.Length / 1024.0:F1} KB — 2x clique p/ abrir"
                        })
                        {
                            Tag = file,
                            ForeColor = Color.FromArgb(96, 165, 250)
                        };
                        _lvMain.Items.Add(item);
                    }
                }

                foreach (var kv in snap.TopShortcuts)
                {
                    var item = new ListViewItem(new[]
                    {
                        kv.Key,
                        "Atalho",
                        $"{kv.Value}x neste bloco"
                    });
                    _lvMain.Items.Add(item);
                }
            }
        }
        finally
        {
            _lvMain.EndUpdate();
        }
    }

    private void OnListDoubleClick(object? sender, EventArgs e)
    {
        if (_lvMain.SelectedItems.Count == 0) return;
        if (_lvMain.SelectedItems[0].Tag is string filePath && File.Exists(filePath))
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
    }

    public void ShowNearTray()
    {
        RefreshViewNow();
        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        Location = new Point(workArea.Right - Width - 14, workArea.Bottom - Height - 12);
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    public void HideFlyout() => Hide();

    private static Button CreateFlatButton(string text, Point loc, Size size, Color bg)
    {
        var btn = new Button
        {
            Text = text,
            Location = loc,
            Size = size,
            FlatStyle = FlatStyle.Flat,
            BackColor = bg,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold),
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
        }
        base.Dispose(disposing);
    }
}
