using System.Diagnostics;
using Seer.Reporting;
using Seer.Tracking;

namespace Seer.UI;

public sealed class TrayFlyoutForm : Form
{
    private readonly AppConfig _config;
    private readonly WindowTrackerEngine _engine;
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
    private readonly Button _tabRanking;
    private readonly Button _tabBlocks;

    private readonly ListView _lvMain;
    private int _activeTab = 0; // 0 = Live, 1 = Ranking, 2 = Interruptions & Blocks

    public event Action? OnStateChanged;

    public TrayFlyoutForm(AppConfig config, WindowTrackerEngine engine)
    {
        _config = config;
        _engine = engine;

        Text = "Seer — 24/7 Window Telemetry";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(510, 650);
        BackColor = Color.FromArgb(18, 20, 26);
        ForeColor = Color.FromArgb(235, 238, 245);
        Font = new Font("Segoe UI", 9.25f, FontStyle.Regular);
        DoubleBuffered = true;
        ShowInTaskbar = true;

        // 1. TOP STATUS CARD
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
            Text = "● WATCHING ACTIVE"
        };

        _lblActiveWindow = new Label
        {
            Location = new Point(14, 36),
            Size = new Size(310, 36),
            Font = new Font("Segoe UI", 8.75f),
            ForeColor = Color.FromArgb(220, 228, 242),
            Text = "Loading windows..."
        };

        _lblBlockStats = new Label
        {
            Location = new Point(14, 76),
            Size = new Size(438, 22),
            Font = new Font("Segoe UI", 8.25f),
            ForeColor = Color.FromArgb(148, 163, 184),
            Text = "Block -- | Active 0s | AFK 0s"
        };

        _btnSaveBlock = CreateFlatButton("Save Block", new Point(332, 10), new Size(122, 28), Color.FromArgb(37, 99, 235));
        _btnSaveBlock.Click += (_, _) =>
        {
            string mdPath = _engine.SaveBlockNow();
            RefreshViewNow();
            _lblBlockStats.Text = $"Saved to {Path.GetFileName(mdPath)} at {DateTime.Now:HH:mm:ss}";
        };

        _btnPauseResume = CreateFlatButton("Pause", new Point(332, 42), new Size(122, 28), Color.FromArgb(51, 65, 85));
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

        // 2. ACTION BAR
        _btnPrivateMode = CreateFlatButton("Private: OFF", new Point(14, 128), new Size(148, 30), Color.FromArgb(38, 44, 58));
        _btnPrivateMode.Click += (_, _) =>
        {
            _engine.SetPrivateMode(!_engine.IsPrivateMode);
            OnStateChanged?.Invoke();
            RefreshViewNow();
        };

        _btnOpenMd = CreateFlatButton("Open Today .md", new Point(170, 128), new Size(152, 30), Color.FromArgb(38, 44, 58));
        _btnOpenMd.Click += (_, _) =>
        {
            string mdPath = _engine.SaveBlockNow();
            if (File.Exists(mdPath))
                Process.Start(new ProcessStartInfo(mdPath) { UseShellExecute = true });
        };

        _btnOpenFolder = CreateFlatButton("Logs Folder", new Point(330, 128), new Size(150, 30), Color.FromArgb(38, 44, 58));
        _btnOpenFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(_config.LogsFolder);
            Process.Start("explorer.exe", $"\"{_config.LogsFolder}\"");
        };

        // 3. TABS
        _tabLive = CreateFlatButton("Open Now", new Point(14, 168), new Size(150, 30), Color.FromArgb(14, 116, 144));
        _tabRanking = CreateFlatButton("Block Ranking", new Point(170, 168), new Size(152, 30), Color.FromArgb(30, 35, 48));
        _tabBlocks = CreateFlatButton("Interruptions & 6h", new Point(330, 168), new Size(150, 30), Color.FromArgb(30, 35, 48));

        _tabLive.Click += (_, _) => SwitchTab(0);
        _tabRanking.Click += (_, _) => SwitchTab(1);
        _tabBlocks.Click += (_, _) => SwitchTab(2);

        // 4. LISTVIEW
        _lvMain = new ListView
        {
            Location = new Point(14, 206),
            Size = new Size(466, 392),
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
            _tabLive, _tabRanking, _tabBlocks,
            _lvMain
        });

        _uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _uiTimer.Tick += (_, _) =>
        {
            if (Visible)
                RefreshViewNow();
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
        _tabRanking.BackColor = tab == 1 ? Color.FromArgb(14, 116, 144) : Color.FromArgb(30, 35, 48);
        _tabBlocks.BackColor = tab == 2 ? Color.FromArgb(14, 116, 144) : Color.FromArgb(30, 35, 48);
        ConfigureListColumns();
        RefreshViewNow();
    }

    private void ConfigureListColumns()
    {
        _lvMain.Columns.Clear();
        if (_activeTab == 0 || _activeTab == 1)
        {
            _lvMain.Columns.Add("Process", 95);
            _lvMain.Columns.Add("Window", 175);
            _lvMain.Columns.Add("Project", 88);
            _lvMain.Columns.Add("Focus", 52, HorizontalAlignment.Right);
            _lvMain.Columns.Add("Open", 52, HorizontalAlignment.Right);
        }
        else
        {
            _lvMain.Columns.Add("Time / Block", 92);
            _lvMain.Columns.Add("Type", 96);
            _lvMain.Columns.Add("Details / File", 272);
        }
    }

    public void RefreshViewNow()
    {
        if (IsDisposed) return;

        var snap = _engine.GetLiveSnapshot();

        switch (snap.State)
        {
            case TrackerState.Watching:
                _lblStateTitle.Text = "● WATCHING ACTIVE";
                _lblStateTitle.ForeColor = Color.FromArgb(74, 222, 128);
                break;
            case TrackerState.AfkIdle:
                _lblStateTitle.Text = $"◐ AFK / IDLE ({snap.IdleSeconds}s)";
                _lblStateTitle.ForeColor = Color.FromArgb(251, 191, 36);
                break;
            case TrackerState.PrivateMode:
                _lblStateTitle.Text = "● PRIVATE MODE";
                _lblStateTitle.ForeColor = Color.FromArgb(192, 132, 252);
                break;
            default:
                _lblStateTitle.Text = "⏸ PAUSED";
                _lblStateTitle.ForeColor = Color.FromArgb(148, 163, 184);
                break;
        }

        string titlePreview = snap.ActiveTitle.Length > 52 ? snap.ActiveTitle[..49] + "..." : snap.ActiveTitle;
        _lblActiveWindow.Text = $"Focus: [{snap.ActiveProject}] {snap.ActiveProcess}\n{titlePreview}";
        _lblBlockStats.Text = $"Block {snap.CurrentBlockSlot} ({snap.CurrentDate}) • Active {BlockSlotHelper.FormatDuration(snap.BlockActiveSeconds)} • AFK {BlockSlotHelper.FormatDuration(snap.BlockAfkSeconds)} • {snap.BlockOpenWindowCount} windows";

        _btnPauseResume.Text = snap.IsPaused ? "Resume" : "Pause";
        _btnPrivateMode.Text = snap.IsPrivateMode ? "Private: ON" : "Private: OFF";
        _btnPrivateMode.BackColor = snap.IsPrivateMode ? Color.FromArgb(109, 40, 217) : Color.FromArgb(38, 44, 58);

        _lvMain.BeginUpdate();
        try
        {
            _lvMain.Items.Clear();
            if (_activeTab == 0)
            {
                foreach (var w in snap.OpenWindowsNow)
                {
                    string proc = w.IsFocusedNow ? $"▶ {w.ProcessName}" : w.ProcessName;
                    var item = new ListViewItem(new[]
                    {
                        proc,
                        w.Title,
                        w.ProjectTag,
                        BlockSlotHelper.FormatDuration(w.FocusSeconds),
                        BlockSlotHelper.FormatDuration(w.OpenSeconds)
                    });
                    if (w.IsFocusedNow)
                        item.ForeColor = Color.FromArgb(103, 232, 249);
                    else if (w.IsMinimized)
                        item.ForeColor = Color.FromArgb(148, 163, 184);
                    _lvMain.Items.Add(item);
                }
            }
            else if (_activeTab == 1)
            {
                foreach (var w in snap.TopBlockWindows)
                {
                    var item = new ListViewItem(new[]
                    {
                        w.ProcessName,
                        w.Title,
                        w.ProjectTag,
                        BlockSlotHelper.FormatDuration(w.FocusSeconds),
                        BlockSlotHelper.FormatDuration(w.OpenSeconds)
                    });
                    _lvMain.Items.Add(item);
                }
            }
            else
            {
                string dayDir = MarkdownLogWriter.GetDayFolder(_config, snap.CurrentDate);
                if (Directory.Exists(dayDir))
                {
                    foreach (string file in Directory.GetFiles(dayDir, "block_*.json").OrderBy(f => f))
                    {
                        var fi = new FileInfo(file);
                        var item = new ListViewItem(new[]
                        {
                            fi.LastWriteTime.ToString("HH:mm:ss"),
                            "6h Block",
                            $"{fi.Name} ({fi.Length / 1024.0:F1} KB) — double-click to open"
                        })
                        {
                            Tag = file,
                            ForeColor = Color.FromArgb(96, 165, 250)
                        };
                        _lvMain.Items.Add(item);
                    }
                }

                foreach (var intr in snap.RecentInterruptions)
                {
                    var item = new ListViewItem(new[]
                    {
                        intr.Timestamp.ToString("HH:mm:ss"),
                        intr.Kind,
                        intr.Description
                    });
                    item.ForeColor = intr.Kind == "AfkMidTask"
                        ? Color.FromArgb(251, 191, 36)
                        : Color.FromArgb(248, 113, 113);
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
        {
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
        }
    }

    public void ShowNearTray()
    {
        RefreshViewNow();

        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        Location = new Point(
            workArea.Right - Width - 14,
            workArea.Bottom - Height - 12);

        if (!Visible)
            Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }

    public void HideFlyout()
    {
        Hide();
    }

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
