using System.Diagnostics;
using Clipper.Capture;
using Clipper.Reporting;

namespace Clipper.UI;

public sealed class TrayFlyoutForm : Form
{
    private readonly AppConfig _config;
    private readonly ClipboardWatcherEngine _engine;
    private readonly System.Windows.Forms.Timer _uiTimer;

    private readonly Label _lblStateTitle;
    private readonly Label _lblBlockStats;
    private readonly Button _btnSaveBlock;
    private readonly Button _btnPauseResume;
    private readonly Button _btnPrivateMode;
    private readonly Button _btnOpenMd;
    private readonly Button _btnOpenFolder;
    private readonly TextBox _txtSearch;
    private readonly ListView _lvItems;
    private readonly TextBox _txtPreview;

    public event Action? OnStateChanged;

    public TrayFlyoutForm(AppConfig config, ClipboardWatcherEngine engine)
    {
        _config = config;
        _engine = engine;

        Text = "Clipper — Histórico de Clipboard 24/7";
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
            Size = new Size(466, 86),
            BackColor = Color.FromArgb(26, 30, 40)
        };

        _lblStateTitle = new Label
        {
            Location = new Point(14, 10),
            Size = new Size(305, 24),
            Font = new Font("Segoe UI Semibold", 11f, FontStyle.Bold),
            ForeColor = Color.FromArgb(74, 222, 128),
            Text = "● CLIPPER ATIVO"
        };

        _lblBlockStats = new Label
        {
            Location = new Point(14, 40),
            Size = new Size(310, 36),
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = Color.FromArgb(165, 175, 195),
            Text = "Bloco -- | 0 itens"
        };

        _btnSaveBlock = CreateFlatButton("⚡ Salvar Bloco", new Point(332, 10), new Size(122, 28), Color.FromArgb(37, 99, 235));
        _btnSaveBlock.Click += (_, _) =>
        {
            string mdPath = _engine.SaveBlockNow();
            RefreshViewNow();
            _lblBlockStats.Text = $"✓ Salvo em {Path.GetFileName(mdPath)} às {DateTime.Now:HH:mm:ss}";
        };

        _btnPauseResume = CreateFlatButton("⏸ Pausar", new Point(332, 44), new Size(122, 28), Color.FromArgb(51, 65, 85));
        _btnPauseResume.Click += (_, _) =>
        {
            _engine.SetPaused(!_engine.IsPaused);
            OnStateChanged?.Invoke();
            RefreshViewNow();
        };

        pnlHeader.Controls.AddRange(new Control[]
        {
            _lblStateTitle, _lblBlockStats, _btnSaveBlock, _btnPauseResume
        });

        _btnPrivateMode = CreateFlatButton("🔒 Privado: OFF", new Point(14, 106), new Size(148, 30), Color.FromArgb(38, 44, 58));
        _btnPrivateMode.Click += (_, _) =>
        {
            _engine.SetPrivateMode(!_engine.IsPrivateMode);
            OnStateChanged?.Invoke();
            RefreshViewNow();
        };

        _btnOpenMd = CreateFlatButton("📄 Abrir .md Hoje", new Point(170, 106), new Size(152, 30), Color.FromArgb(38, 44, 58));
        _btnOpenMd.Click += (_, _) =>
        {
            string mdPath = _engine.SaveBlockNow();
            if (File.Exists(mdPath))
                Process.Start(new ProcessStartInfo(mdPath) { UseShellExecute = true });
        };

        _btnOpenFolder = CreateFlatButton("📂 Pasta Logs", new Point(330, 106), new Size(150, 30), Color.FromArgb(38, 44, 58));
        _btnOpenFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(_config.LogsFolder);
            Process.Start("explorer.exe", $"\"{_config.LogsFolder}\"");
        };

        _txtSearch = new TextBox
        {
            Location = new Point(14, 144),
            Size = new Size(466, 26),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(24, 28, 38),
            ForeColor = Color.FromArgb(228, 234, 245),
            PlaceholderText = "Filtrar itens copiados (URL, código, projeto, janela)..."
        };
        _txtSearch.TextChanged += (_, _) => RefreshViewNow();

        _lvItems = new ListView
        {
            Location = new Point(14, 178),
            Size = new Size(466, 310),
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(24, 28, 38),
            ForeColor = Color.FromArgb(228, 234, 245),
            Font = new Font("Segoe UI", 8.75f)
        };
        _lvItems.Columns.Add("Hora", 64);
        _lvItems.Columns.Add("Tipo", 62);
        _lvItems.Columns.Add("Projeto / App", 112);
        _lvItems.Columns.Add("Prévia (2x clique = copiar)", 222);

        _txtPreview = new TextBox
        {
            Location = new Point(14, 496),
            Size = new Size(466, 112),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(13, 16, 23),
            ForeColor = Color.FromArgb(125, 211, 252),
            Font = new Font("Consolas", 8.75f),
            Text = "(Selecione um item acima para ver o conteúdo completo; 2x clique re-copia)"
        };

        _lvItems.SelectedIndexChanged += (_, _) =>
        {
            if (_lvItems.SelectedItems.Count > 0 && _lvItems.SelectedItems[0]?.Tag is ClipboardItemEntry entry)
            {
                _txtPreview.Text = entry.ImagePath != null
                    ? $"{entry.Preview}\r\nArquivo: {entry.ImagePath}"
                    : entry.Content.Replace("\n", Environment.NewLine);
            }
        };

        _lvItems.DoubleClick += (_, _) =>
        {
            if (_lvItems.SelectedItems.Count > 0 && _lvItems.SelectedItems[0]?.Tag is ClipboardItemEntry entry)
            {
                if (!string.IsNullOrEmpty(entry.ImagePath) && File.Exists(entry.ImagePath))
                {
                    Process.Start(new ProcessStartInfo(entry.ImagePath) { UseShellExecute = true });
                }
                else
                {
                    _engine.CopyTextWithoutDuplicating(entry.Content);
                    _lblBlockStats.Text = $"✓ Re-copiado para o Ctrl+C ({entry.Kind})!";
                }
            }
        };

        Controls.AddRange(new Control[]
        {
            pnlHeader,
            _btnPrivateMode, _btnOpenMd, _btnOpenFolder,
            _txtSearch,
            _lvItems,
            _txtPreview
        });

        _uiTimer = new System.Windows.Forms.Timer { Interval = 2000 };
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

    public void RefreshViewNow()
    {
        if (IsDisposed) return;

        var snap = _engine.GetLiveSnapshot();
        switch (snap.State)
        {
            case ClipperState.Watching:
                _lblStateTitle.Text = "● CLIPPER ATIVO";
                _lblStateTitle.ForeColor = Color.FromArgb(74, 222, 128);
                break;
            case ClipperState.PrivateMode:
                _lblStateTitle.Text = "🔒 MODO PRIVADO";
                _lblStateTitle.ForeColor = Color.FromArgb(192, 132, 252);
                break;
            default:
                _lblStateTitle.Text = "⏸ PAUSADO";
                _lblStateTitle.ForeColor = Color.FromArgb(148, 163, 184);
                break;
        }

        _lblBlockStats.Text = $"Bloco {snap.CurrentBlockSlot} ({snap.CurrentDate})\n{snap.TotalClips} itens • {snap.UrlClips} URLs • {snap.ImageClips} imagens";
        _btnPauseResume.Text = snap.IsPaused ? "▶ Retomar" : "⏸ Pausar";
        _btnPrivateMode.Text = snap.IsPrivateMode ? "🔒 Privado: ON" : "🔒 Privado: OFF";
        _btnPrivateMode.BackColor = snap.IsPrivateMode ? Color.FromArgb(109, 40, 217) : Color.FromArgb(38, 44, 58);

        string q = _txtSearch.Text.Trim();
        _lvItems.BeginUpdate();
        try
        {
            _lvItems.Items.Clear();
            foreach (var item in snap.RecentItems)
            {
                if (!string.IsNullOrEmpty(q) &&
                    !item.Content.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !item.ProjectTag.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !item.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !item.WindowTitle.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var row = new ListViewItem(new[]
                {
                    item.Timestamp.ToString("HH:mm:ss"),
                    item.Kind,
                    $"{item.ProjectTag} ({item.ProcessName})",
                    item.Preview
                })
                {
                    Tag = item
                };
                if (item.Kind == "URL") row.ForeColor = Color.FromArgb(96, 165, 250);
                else if (item.Kind == "Error") row.ForeColor = Color.FromArgb(248, 113, 113);
                else if (item.Kind == "Image") row.ForeColor = Color.FromArgb(192, 132, 252);
                _lvItems.Items.Add(row);
            }
        }
        finally
        {
            _lvItems.EndUpdate();
        }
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
