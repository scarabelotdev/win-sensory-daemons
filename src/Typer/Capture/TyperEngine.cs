using System.Collections.Concurrent;
using System.Text;
using Typer.Reporting;

namespace Typer.Capture;

public sealed class TyperEngine : IDisposable
{
    private readonly AppConfig _config;
    private readonly Win32KeyApi _winApi;
    private readonly HashSet<string> _ignoredProcesses;
    private readonly BlockingCollection<KeyEventItem> _queue = new(4096);
    private readonly Thread _workerThread;
    private readonly System.Threading.Timer _flushTimer;
    private readonly EventWaitHandle? _flushEvent;
    private readonly RegisteredWaitHandle? _flushWait;
    private readonly object _sync = new();

    private TyperBlockState _currentBlock;
    private TypingSession? _activeSession;
    private readonly StringBuilder _sessionText = new(512);
    private char _pendingDeadKey;

    private bool _isPaused;
    private bool _isPrivateMode;
    private bool _disposed;

    public event Action? OnPrivateModeToggledByHotkey;

    public bool IsPaused { get { lock (_sync) return _isPaused; } }
    public bool IsPrivateMode { get { lock (_sync) return _isPrivateMode; } }

    public TyperState State
    {
        get
        {
            lock (_sync)
            {
                if (_isPaused) return TyperState.Paused;
                if (_isPrivateMode) return TyperState.PrivateMode;
                return TyperState.Capturing;
            }
        }
    }

    public TyperEngine(AppConfig config, bool installGlobalHook = true)
    {
        _config = config;
        _ignoredProcesses = new HashSet<string>(config.IgnoredProcesses, StringComparer.OrdinalIgnoreCase);

        _currentBlock = InitializeOrRecoverBlock(DateTime.Now);

        _winApi = new Win32KeyApi();
        _winApi.OnKeyCaptured += item =>
        {
            if (!_queue.IsAddingCompleted)
                _queue.TryAdd(item);
        };
        _winApi.OnPrivateHotkeyPressed += () =>
        {
            SetPrivateMode(!IsPrivateMode);
            OnPrivateModeToggledByHotkey?.Invoke();
        };

        if (installGlobalHook)
        {
            _winApi.InstallHook();
            try
            {
                _flushEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Typer_24_7_FlushNow_Event");
                _flushWait = ThreadPool.RegisterWaitForSingleObject(_flushEvent, (_, _) => SaveBlockNow(), null, -1, false);
            }
            catch { }
        }

        _workerThread = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "TyperWorker"
        };
        _workerThread.Start();

        _flushTimer = new System.Threading.Timer(_ =>
        {
            lock (_sync)
            {
                if (_disposed) return;
                RolloverIfNeededLocked(DateTime.Now);
                FlushLocked(writeBlockSnapshot: false);
            }
        }, null, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(_config.FlushIntervalSeconds));
    }

    private TyperBlockState InitializeOrRecoverBlock(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd");
        int blockIdx = BlockSlotHelper.GetBlockIndex(now);

        foreach (var old in TyperLogWriter.FindUnfinalizedPreviousLiveStates(_config, today, blockIdx))
        {
            old.IsFinalized = true;
            TyperLogWriter.WriteBlockReportAndRebuildMarkdown(_config, old, writeFinalJson: true);
            TyperLogWriter.SaveLiveState(_config, old);
        }

        var existingToday = TyperLogWriter.TryLoadLiveState(_config, today);
        if (existingToday != null && !existingToday.IsFinalized && existingToday.BlockIndex == blockIdx)
        {
            return existingToday;
        }

        return CreateNewBlock(now);
    }

    private static TyperBlockState CreateNewBlock(DateTime now)
    {
        int idx = BlockSlotHelper.GetBlockIndex(now);
        return new TyperBlockState
        {
            Date = now.ToString("yyyy-MM-dd"),
            BlockIndex = idx,
            BlockSlot = BlockSlotHelper.GetBlockSlot(idx),
            BlockLabel = BlockSlotHelper.GetBlockLabel(idx),
            BlockStart = BlockSlotHelper.GetBlockStart(now, idx),
            BlockEnd = BlockSlotHelper.GetBlockEnd(now, idx),
            LastUpdated = now,
            IsFinalized = false
        };
    }

    private void WorkerLoop()
    {
        foreach (var item in _queue.GetConsumingEnumerable())
        {
            try
            {
                var fg = _winApi.GetForegroundContext();
                string typedText = _winApi.TranslateKey(item, fg.ThreadId);
                ProcessKeyItem(item, fg, typedText);
            }
            catch (Exception ex)
            {
                Program.LogFatal("WorkerLoop", ex);
            }
        }
    }

    public void ProcessKeyItem(KeyEventItem item, ForegroundContext fg, string translatedChars)
    {
        lock (_sync)
        {
            if (_disposed) return;

            RolloverIfNeededLocked(item.Timestamp);

            if (_isPaused || _isPrivateMode)
                return;

            if (_ignoredProcesses.Contains(fg.ProcessName))
                return;

            if (_config.BlockPasswordFields && (fg.IsPasswordField || TextSanitizer.IsPrivateWindow(fg.RawTitle, fg.ProcessName, _config)))
                return;

            string normTitle = TextSanitizer.NormalizeTitle(fg.RawTitle, fg.ProcessName, _config, privateMode: false);
            string projectTag = TextSanitizer.ClassifyProject(fg.ProcessName, normTitle, _config);
            string winKey = $"{fg.ProcessName.ToLowerInvariant()}|{normTitle}";

            bool needNewSession = _activeSession == null
                || _activeSession.WindowKey != winKey
                || (item.Timestamp - _activeSession.End).TotalSeconds > _config.SessionGapSeconds
                || _sessionText.Length >= _config.MaxCharsPerSession;

            if (needNewSession)
            {
                CommitActiveSessionLocked();
                _activeSession = new TypingSession
                {
                    WindowKey = winKey,
                    ProcessName = fg.ProcessName,
                    Title = normTitle,
                    ProjectTag = projectTag,
                    Start = item.Timestamp,
                    End = item.Timestamp
                };
                _sessionText.Clear();
                _pendingDeadKey = '\0';
            }

            var sess = _activeSession!;
            sess.End = item.Timestamp;
            sess.KeystrokeCount++;
            _currentBlock.TotalKeystrokes++;

            if (!_currentBlock.Windows.TryGetValue(winKey, out var winStats))
            {
                winStats = new WindowTypingSummary
                {
                    WindowKey = winKey,
                    ProcessName = fg.ProcessName,
                    Title = normTitle,
                    ProjectTag = projectTag,
                    FirstTypedAt = item.Timestamp,
                    LastTypedAt = item.Timestamp
                };
                _currentBlock.Windows[winKey] = winStats;
            }
            winStats.LastTypedAt = item.Timestamp;
            winStats.KeystrokeCount++;

            // 1. Detect shortcuts (Ctrl / Alt / Win or Function keys F1-F12)
            // Note: AltGr in PT-BR reports Ctrl+Alt simultaneously; if ToUnicodeEx produced a printable symbol (e.g. ?, /, °), treat as char!
            bool isShortcut = (item.Ctrl || item.Alt || item.Win)
                && !(item.Ctrl && item.Alt && !item.Win && !string.IsNullOrEmpty(translatedChars) && !char.IsControl(translatedChars[0]));

            if (isShortcut || (item.VkCode >= 0x70 && item.VkCode <= 0x7B))
            {
                if (_config.RecordShortcuts)
                {
                    string shortcutName = FormatShortcut(item);
                    sess.ShortcutCount++;
                    winStats.ShortcutCount++;
                    _currentBlock.TotalShortcuts++;

                    sess.Shortcuts[shortcutName] = sess.Shortcuts.GetValueOrDefault(shortcutName) + 1;
                    _currentBlock.ShortcutTotals[shortcutName] = _currentBlock.ShortcutTotals.GetValueOrDefault(shortcutName) + 1;

                    if (sess.ShortcutEvents.Count < 80)
                        sess.ShortcutEvents.Add($"{item.Timestamp:HH:mm:ss} [{shortcutName}]");

                    // Inline marker for important editing/nav shortcuts
                    if (shortcutName is "Ctrl+C" or "Ctrl+V" or "Ctrl+X" or "Ctrl+S" or "Ctrl+Z" or "Alt+Tab")
                    {
                        AppendToSessionText($" [{shortcutName}] ");
                    }
                }
                _pendingDeadKey = '\0';
            }
            else if (item.VkCode == (uint)Keys.Back)
            {
                _pendingDeadKey = '\0';
                if (_sessionText.Length > 0 && _sessionText[^1] != '\n')
                    _sessionText.Length--;
            }
            else if (item.VkCode == (uint)Keys.Return)
            {
                _pendingDeadKey = '\0';
                AppendToSessionText("\n");
            }
            else if (item.VkCode == (uint)Keys.Tab)
            {
                _pendingDeadKey = '\0';
                AppendToSessionText("  ");
            }
            else if (!string.IsNullOrEmpty(translatedChars))
            {
                foreach (char rawCh in translatedChars)
                {
                    if (char.IsControl(rawCh)) continue;

                    if (IsDeadAccentChar(rawCh) && _pendingDeadKey == '\0')
                    {
                        _pendingDeadKey = rawCh;
                        continue;
                    }

                    string finalStr = ComposeDeadKey(_pendingDeadKey, rawCh);
                    _pendingDeadKey = '\0';
                    AppendToSessionText(finalStr);
                }
            }

            string scrubbed = TextSanitizer.ScrubSecretsIfEnabled(_sessionText.ToString(), _config.ScrubSecrets);
            sess.Text = scrubbed;
            sess.CharCount = scrubbed.Length;
            sess.WordCount = BlockSlotHelper.CountWords(scrubbed);
            sess.EstimatedWpm = BlockSlotHelper.EstimateWpm(sess.CharCount, sess.Start, sess.End);

            winStats.RecentSnippet = scrubbed.Length > 160 ? "..." + scrubbed[^157..] : scrubbed;
            _currentBlock.LastUpdated = item.Timestamp;
        }
    }

    private void AppendToSessionText(string s)
    {
        if (_sessionText.Length + s.Length <= _config.MaxCharsPerSession)
            _sessionText.Append(s);
    }

    private static bool IsDeadAccentChar(char c)
        => c is '´' or '`' or '~' or '^' or '¨';

    private static bool IsAlreadyComposedAccent(char c)
        => "áàâãéêíóôõúüÁÀÂÃÉÊÍÓÔÕÚÜñÑçÇ".Contains(c);

    private static string ComposeDeadKey(char dead, char ch)
    {
        if (dead == '\0') return ch.ToString();
        if (IsAlreadyComposedAccent(ch)) return ch.ToString();
        char? combined = (dead, ch) switch
        {
            ('´', 'a') => 'á', ('´', 'A') => 'Á',
            ('´', 'e') => 'é', ('´', 'E') => 'É',
            ('´', 'i') => 'í', ('´', 'I') => 'Í',
            ('´', 'o') => 'ó', ('´', 'O') => 'Ó',
            ('´', 'u') => 'ú', ('´', 'U') => 'Ú',
            ('´', 'c') => 'ć', ('´', ' ') => '´',
            ('`', 'a') => 'à', ('`', 'A') => 'À',
            ('`', 'e') => 'è', ('`', ' ') => '`',
            ('~', 'a') => 'ã', ('~', 'A') => 'Ã',
            ('~', 'o') => 'õ', ('~', 'O') => 'Õ',
            ('~', 'n') => 'ñ', ('~', 'N') => 'Ñ',
            ('~', ' ') => '~',
            ('^', 'a') => 'â', ('^', 'A') => 'Â',
            ('^', 'e') => 'ê', ('^', 'E') => 'Ê',
            ('^', 'i') => 'î', ('^', 'I') => 'Î',
            ('^', 'o') => 'ô', ('^', 'O') => 'Ô',
            ('^', 'u') => 'û', ('^', 'U') => 'Û',
            ('^', ' ') => '^',
            ('¨', 'u') => 'ü', ('¨', 'U') => 'Ü',
            ('¨', ' ') => '¨',
            _ => null
        };
        return combined.HasValue ? combined.Value.ToString() : $"{dead}{ch}";
    }

    private static string FormatShortcut(in KeyEventItem item)
    {
        var parts = new List<string>(4);
        if (item.Ctrl) parts.Add("Ctrl");
        if (item.Alt) parts.Add("Alt");
        if (item.Shift) parts.Add("Shift");
        if (item.Win) parts.Add("Win");

        Keys k = (Keys)item.VkCode;
        string keyName = k switch
        {
            Keys.Return => "Enter",
            Keys.Back => "Backspace",
            Keys.Escape => "Esc",
            Keys.Capital => "CapsLock",
            Keys.Prior => "PageUp",
            Keys.Next => "PageDown",
            Keys.OemPeriod => ".",
            Keys.Oemcomma => ",",
            Keys.OemMinus => "-",
            Keys.Oemplus => "+",
            _ => k.ToString()
        };
        parts.Add(keyName);
        return string.Join("+", parts);
    }

    private void CommitActiveSessionLocked()
    {
        if (_activeSession == null) return;

        if (_activeSession.KeystrokeCount > 0)
        {
            _currentBlock.Sessions.Add(_activeSession);
            if (_currentBlock.Sessions.Count > _config.MaxSessionsPerBlock)
                _currentBlock.Sessions.RemoveAt(0);

            if (_currentBlock.Windows.TryGetValue(_activeSession.WindowKey, out var ws))
            {
                ws.SessionCount++;
            }

            RecalculateBlockTotalsLocked();
        }
        _activeSession = null;
        _sessionText.Clear();
    }

    private void RecalculateBlockTotalsLocked()
    {
        // Sum across sessions + active session
        var allSessions = new List<TypingSession>(_currentBlock.Sessions);
        if (_activeSession != null) allSessions.Add(_activeSession);

        _currentBlock.TotalChars = allSessions.Sum(s => s.CharCount);
        _currentBlock.TotalWords = allSessions.Sum(s => s.WordCount);

        foreach (var ws in _currentBlock.Windows.Values)
        {
            ws.CharCount = 0;
            ws.WordCount = 0;
        }
        foreach (var s in allSessions)
        {
            if (_currentBlock.Windows.TryGetValue(s.WindowKey, out var ws))
            {
                ws.CharCount += s.CharCount;
                ws.WordCount += s.WordCount;
            }
        }
    }

    private void RolloverIfNeededLocked(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd");
        int blockIdx = BlockSlotHelper.GetBlockIndex(now);
        if (_currentBlock.Date == today && _currentBlock.BlockIndex == blockIdx)
            return;

        CommitActiveSessionLocked();
        _currentBlock.IsFinalized = true;
        _currentBlock.LastUpdated = _currentBlock.BlockEnd < now ? _currentBlock.BlockEnd : now;

        TyperLogWriter.WriteBlockReportAndRebuildMarkdown(_config, _currentBlock, writeFinalJson: true);
        TyperLogWriter.SaveLiveState(_config, _currentBlock);

        _currentBlock = CreateNewBlock(now);
    }

    private TyperBlockState CreateSnapshotBlockLocked()
    {
        RecalculateBlockTotalsLocked();
        var sessionsCopy = new List<TypingSession>(_currentBlock.Sessions);
        if (_activeSession != null && _activeSession.KeystrokeCount > 0)
            sessionsCopy.Add(_activeSession);

        return new TyperBlockState
        {
            Date = _currentBlock.Date,
            BlockIndex = _currentBlock.BlockIndex,
            BlockSlot = _currentBlock.BlockSlot,
            BlockLabel = _currentBlock.BlockLabel,
            BlockStart = _currentBlock.BlockStart,
            BlockEnd = _currentBlock.BlockEnd,
            LastUpdated = _currentBlock.LastUpdated,
            IsFinalized = _currentBlock.IsFinalized,
            TotalKeystrokes = _currentBlock.TotalKeystrokes,
            TotalChars = _currentBlock.TotalChars,
            TotalWords = _currentBlock.TotalWords,
            TotalShortcuts = _currentBlock.TotalShortcuts,
            ShortcutTotals = new Dictionary<string, int>(_currentBlock.ShortcutTotals, StringComparer.OrdinalIgnoreCase),
            Windows = _currentBlock.Windows,
            Sessions = sessionsCopy
        };
    }

    private void FlushLocked(bool writeBlockSnapshot)
    {
        var snap = CreateSnapshotBlockLocked();
        TyperLogWriter.SaveLiveState(_config, snap);
        TyperLogWriter.WriteBlockReportAndRebuildMarkdown(_config, snap, writeFinalJson: writeBlockSnapshot);
    }

    public string SaveBlockNow()
    {
        lock (_sync)
        {
            FlushLocked(writeBlockSnapshot: true);
            return TyperLogWriter.GetDayMarkdownPath(_config, _currentBlock.Date);
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_sync)
        {
            if (_isPaused == paused) return;
            _isPaused = paused;
            if (paused) CommitActiveSessionLocked();
        }
    }

    public void SetPrivateMode(bool privateMode)
    {
        lock (_sync)
        {
            if (_isPrivateMode == privateMode) return;
            _isPrivateMode = privateMode;
            if (privateMode) CommitActiveSessionLocked();
        }
    }

    public LiveTypingSnapshot GetLiveSnapshot()
    {
        lock (_sync)
        {
            var snap = CreateSnapshotBlockLocked();
            return new LiveTypingSnapshot
            {
                State = _isPaused ? TyperState.Paused : (_isPrivateMode ? TyperState.PrivateMode : TyperState.Capturing),
                IsPaused = _isPaused,
                IsPrivateMode = _isPrivateMode,
                CurrentDate = snap.Date,
                CurrentBlockSlot = snap.BlockSlot,
                TotalKeystrokes = snap.TotalKeystrokes,
                TotalChars = snap.TotalChars,
                TotalWords = snap.TotalWords,
                TotalShortcuts = snap.TotalShortcuts,
                ActiveProcess = _activeSession?.ProcessName ?? "-",
                ActiveTitle = _activeSession?.Title ?? "Aguardando digitação...",
                ActiveProject = _activeSession?.ProjectTag ?? "-",
                LiveBufferPreview = _activeSession?.Text ?? string.Empty,
                RecentSessions = snap.Sessions.TakeLast(15).Reverse().ToList(),
                TopWindows = snap.Windows.Values.OrderByDescending(w => w.KeystrokeCount).Take(20).ToList(),
                TopShortcuts = snap.ShortcutTotals.OrderByDescending(kv => kv.Value).Take(20).ToDictionary(kv => kv.Key, kv => kv.Value)
            };
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _flushWait?.Unregister(null); } catch { }
        try { _flushEvent?.Dispose(); } catch { }
        _flushTimer.Dispose();
        _winApi.Dispose();
        _queue.CompleteAdding();
        try { _workerThread.Join(1000); } catch { }

        lock (_sync)
        {
            CommitActiveSessionLocked();
            _currentBlock.LastUpdated = DateTime.Now;
            FlushLocked(writeBlockSnapshot: true);
        }
        _queue.Dispose();
    }
}
