using Microsoft.Win32;
using Seer.Reporting;

namespace Seer.Tracking;

public sealed class WindowTrackerEngine : IDisposable
{
    private readonly AppConfig _config;
    private readonly Win32WindowApi _winApi = new();
    private readonly HashSet<string> _ignoredProcesses;
    private readonly object _sync = new();
    private readonly System.Threading.Timer _pollTimer;
    private readonly EventWaitHandle? _flushEvent;
    private readonly RegisteredWaitHandle? _flushWait;

    private BlockState _currentBlock;
    private FocusSegment? _activeFocus;
    private AfkPeriod? _activeAfk;
    private List<LiveWindowView> _latestOpenWindows = new();

    private DateTime _lastTickAt;
    private DateTime _lastFlushAt;
    private bool _isPaused;
    private bool _isPrivateMode;
    private bool _isSessionLocked;
    private int _latestIdleSeconds;
    private bool _disposed;

    public bool IsPaused
    {
        get { lock (_sync) return _isPaused; }
    }

    public bool IsPrivateMode
    {
        get { lock (_sync) return _isPrivateMode; }
    }

    public TrackerState State
    {
        get
        {
            lock (_sync)
            {
                if (_isPaused) return TrackerState.Paused;
                if (_isPrivateMode) return TrackerState.PrivateMode;
                if (_isSessionLocked || _activeAfk != null) return TrackerState.AfkIdle;
                return TrackerState.Watching;
            }
        }
    }

    public WindowTrackerEngine(AppConfig config)
    {
        _config = config;
        _ignoredProcesses = new HashSet<string>(config.IgnoredProcesses, StringComparer.OrdinalIgnoreCase);

        DateTime now = DateTime.Now;
        _currentBlock = InitializeOrRecoverBlock(now);
        _lastTickAt = now;
        _lastFlushAt = now.AddSeconds(-_config.FlushIntervalSeconds + 3);

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _pollTimer = new System.Threading.Timer(OnPollTick, null, 250, _config.PollIntervalMs);
        try
        {
            _flushEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Seer_24_7_FlushNow_Event");
            _flushWait = ThreadPool.RegisterWaitForSingleObject(_flushEvent, (_, _) => SaveBlockNow(), null, -1, false);
        }
        catch { }
    }

    private BlockState InitializeOrRecoverBlock(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd");
        int blockIdx = BlockSlotHelper.GetBlockIndex(now);

        // Catch-up: finalize any unclosed previous days or earlier 6h blocks
        var pending = MarkdownLogWriter.FindUnfinalizedPreviousLiveStates(_config, today, blockIdx);
        foreach (var old in pending)
        {
            old.IsFinalized = true;
            MarkdownLogWriter.WriteBlockReportAndRebuildMarkdown(_config, old, writeFinalJson: true);
            MarkdownLogWriter.SaveLiveState(_config, old);
        }

        var existingToday = MarkdownLogWriter.TryLoadLiveState(_config, today);
        if (existingToday != null && !existingToday.IsFinalized && existingToday.BlockIndex == blockIdx)
        {
            foreach (var w in existingToday.Windows.Values)
            {
                w.IsStillOpen = false;
                w.IsFocusedNow = false;
            }
            return existingToday;
        }

        return CreateNewBlock(now);
    }

    private static BlockState CreateNewBlock(DateTime now)
    {
        int idx = BlockSlotHelper.GetBlockIndex(now);
        return new BlockState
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

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        lock (_sync)
        {
            DateTime now = DateTime.Now;
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            {
                _isSessionLocked = true;
                EnterAfkLocked(now, "SessionLock");
            }
            else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
            {
                _isSessionLocked = false;
                ExitAfkLocked(now);
            }
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        lock (_sync)
        {
            DateTime now = DateTime.Now;
            if (e.Mode == PowerModes.Suspend)
            {
                EnterAfkLocked(now, "Sleep");
                FlushLocked(now, writeBlockSnapshot: true);
            }
            else if (e.Mode == PowerModes.Resume)
            {
                _lastTickAt = now;
                RolloverIfNeededLocked(now);
                ExitAfkLocked(now);
            }
        }
    }

    private void OnPollTick(object? _)
    {
        if (_disposed) return;

        try
        {
            PollTickCore();
        }
        catch (Exception ex)
        {
            Program.LogFatal("OnPollTick", ex);
        }
    }

    private void PollTickCore()
    {
        lock (_sync)
        {
            if (_disposed) return;

            DateTime now = DateTime.Now;
            double rawDelta = (now - _lastTickAt).TotalSeconds;
            _lastTickAt = now;

            // Clamp large gaps (e.g. PC slept) so sleep time isn't credited as open/focus
            int deltaSec = rawDelta is >= 0.5 and <= 5.0 ? (int)Math.Round(rawDelta) : 1;
            if (deltaSec < 1) deltaSec = 1;

            RolloverIfNeededLocked(now);

            if (_isPaused)
            {
                CloseActiveFocusLocked(now, "Paused");
                _latestOpenWindows.Clear();
                return;
            }

            _latestIdleSeconds = _winApi.GetIdleSeconds();
            bool isAfk = _isSessionLocked || _latestIdleSeconds >= _config.IdleThresholdSeconds;

            List<RawWindowSample> rawSamples = _winApi.CaptureVisibleWindows(_ignoredProcesses);
            var seenKeysThisTick = new HashSet<string>(StringComparer.Ordinal);
            var liveList = new List<LiveWindowView>(rawSamples.Count);

            string? focusedKey = null;
            string? focusedProcess = null;
            string? focusedTitle = null;
            string? focusedProject = null;

            foreach (var w in _currentBlock.Windows.Values)
            {
                w.IsFocusedNow = false;
                w.IsStillOpen = false;
            }

            foreach (var sample in rawSamples)
            {
                string normTitle = TitleNormalizer.NormalizeTitle(sample.RawTitle, sample.ProcessName, _config, _isPrivateMode);
                string key = TitleNormalizer.BuildWindowKey(sample.ProcessName, normTitle);

                if (!seenKeysThisTick.Add(key))
                {
                    if (sample.IsForeground)
                        focusedKey = key;
                    continue;
                }

                string projectTag = TitleNormalizer.ClassifyProject(sample.ProcessName, normTitle, _config);

                if (!_currentBlock.Windows.TryGetValue(key, out var stats))
                {
                    stats = new WindowStats
                    {
                        Key = key,
                        ProcessName = sample.ProcessName,
                        Title = normTitle,
                        ProjectTag = projectTag,
                        FirstSeen = now,
                        LastSeen = now
                    };
                    _currentBlock.Windows[key] = stats;
                }

                stats.LastSeen = now;
                stats.IsStillOpen = true;
                if (!isAfk)
                {
                    stats.OpenSeconds += deltaSec;
                }

                if (sample.IsForeground)
                {
                    focusedKey = key;
                    focusedProcess = sample.ProcessName;
                    focusedTitle = normTitle;
                    focusedProject = projectTag;
                    stats.IsFocusedNow = !isAfk;
                }

                liveList.Add(new LiveWindowView
                {
                    ProcessName = stats.ProcessName,
                    Title = stats.Title,
                    ProjectTag = stats.ProjectTag,
                    OpenSeconds = stats.OpenSeconds,
                    FocusSeconds = stats.FocusSeconds,
                    IsFocusedNow = sample.IsForeground && !isAfk,
                    IsMinimized = sample.IsMinimized
                });
            }

            liveList.Sort((a, b) =>
            {
                int fgCmp = b.IsFocusedNow.CompareTo(a.IsFocusedNow);
                if (fgCmp != 0) return fgCmp;
                int fCmp = b.FocusSeconds.CompareTo(a.FocusSeconds);
                return fCmp != 0 ? fCmp : b.OpenSeconds.CompareTo(a.OpenSeconds);
            });
            _latestOpenWindows = liveList;

            if (isAfk)
            {
                _currentBlock.AfkSeconds += deltaSec;
                if (_activeAfk == null)
                {
                    EnterAfkLocked(now, _isSessionLocked ? "SessionLock" : "Idle");
                }
                else
                {
                    _activeAfk.End = now;
                    _activeAfk.DurationSeconds = Math.Max(1, (int)(now - _activeAfk.Start).TotalSeconds);
                }
            }
            else
            {
                ExitAfkLocked(now);
                _currentBlock.ActiveSeconds += deltaSec;

                if (focusedKey != null && _currentBlock.Windows.TryGetValue(focusedKey, out var fgStats))
                {
                    fgStats.FocusSeconds += deltaSec;
                    fgStats.LastFocusAt = now;

                    if (_activeFocus != null && _activeFocus.WindowKey == focusedKey)
                    {
                        _activeFocus.End = now;
                        _activeFocus.DurationSeconds += deltaSec;
                    }
                    else
                    {
                        if (_activeFocus != null)
                        {
                            string endReason = seenKeysThisTick.Contains(_activeFocus.WindowKey) ? "Switched" : "Closed";
                            CloseActiveFocusLocked(now, endReason);
                            _currentBlock.ContextSwitchCount++;
                        }

                        fgStats.FocusCount++;
                        _activeFocus = new FocusSegment
                        {
                            Start = now,
                            End = now,
                            WindowKey = focusedKey,
                            ProcessName = focusedProcess ?? fgStats.ProcessName,
                            Title = focusedTitle ?? fgStats.Title,
                            ProjectTag = focusedProject ?? fgStats.ProjectTag,
                            DurationSeconds = deltaSec
                        };
                    }
                }
                else if (_activeFocus != null)
                {
                    string endReason = seenKeysThisTick.Contains(_activeFocus.WindowKey) ? "Switched" : "Closed";
                    CloseActiveFocusLocked(now, endReason);
                }
            }

            _currentBlock.LastUpdated = now;

            if ((now - _lastFlushAt).TotalSeconds >= _config.FlushIntervalSeconds)
            {
                FlushLocked(now, writeBlockSnapshot: false);
            }
        }
    }

    private void EnterAfkLocked(DateTime now, string triggerType)
    {
        if (_activeAfk != null)
            return;

        string? intrTitle = _activeFocus?.Title;
        string? intrProc = _activeFocus?.ProcessName;
        string? intrProj = _activeFocus?.ProjectTag;

        CloseActiveFocusLocked(now, "Afk");

        _activeAfk = new AfkPeriod
        {
            Start = now,
            End = now,
            DurationSeconds = 1,
            TriggerType = triggerType,
            InterruptedWindowTitle = intrTitle,
            InterruptedProcess = intrProc,
            InterruptedProject = intrProj
        };
    }

    private void ExitAfkLocked(DateTime now)
    {
        if (_activeAfk == null)
            return;

        _activeAfk.End = now;
        _activeAfk.DurationSeconds = Math.Max(1, (int)(now - _activeAfk.Start).TotalSeconds);
        if (_activeAfk.DurationSeconds >= _config.IdleThresholdSeconds || _activeAfk.TriggerType != "Idle")
        {
            _currentBlock.AfkPeriods.Add(_activeAfk);
        }
        _activeAfk = null;
    }

    private void CloseActiveFocusLocked(DateTime now, string endReason)
    {
        if (_activeFocus == null)
            return;

        _activeFocus.End = now;
        _activeFocus.EndReason = endReason;
        if (_activeFocus.DurationSeconds > 0)
        {
            _currentBlock.FocusSegments.Add(_activeFocus);
            if (_currentBlock.FocusSegments.Count > _config.MaxTimelineSegmentsPerBlock)
            {
                _currentBlock.FocusSegments.RemoveAt(0);
            }
        }
        _activeFocus = null;
    }

    private void RolloverIfNeededLocked(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd");
        int blockIdx = BlockSlotHelper.GetBlockIndex(now);

        if (_currentBlock.Date == today && _currentBlock.BlockIndex == blockIdx)
            return;

        // Finalize previous block
        DateTime prevEnd = _currentBlock.BlockEnd < now ? _currentBlock.BlockEnd : now;
        CloseActiveFocusLocked(prevEnd, "BlockEnd");
        ExitAfkLocked(prevEnd);

        _currentBlock.IsFinalized = true;
        _currentBlock.LastUpdated = prevEnd;

        MarkdownLogWriter.WriteBlockReportAndRebuildMarkdown(_config, _currentBlock, writeFinalJson: true);
        MarkdownLogWriter.SaveLiveState(_config, _currentBlock);

        _currentBlock = CreateNewBlock(now);
        _lastFlushAt = now;
    }

    private void FlushLocked(DateTime now, bool writeBlockSnapshot)
    {
        _lastFlushAt = now;
        var tempCopy = CreateSnapshotBlockForReportingLocked();
        MarkdownLogWriter.SaveLiveState(_config, tempCopy);
        MarkdownLogWriter.WriteBlockReportAndRebuildMarkdown(_config, tempCopy, writeFinalJson: writeBlockSnapshot);
    }

    private BlockState CreateSnapshotBlockForReportingLocked()
    {
        var copy = new BlockState
        {
            Date = _currentBlock.Date,
            BlockIndex = _currentBlock.BlockIndex,
            BlockSlot = _currentBlock.BlockSlot,
            BlockLabel = _currentBlock.BlockLabel,
            BlockStart = _currentBlock.BlockStart,
            BlockEnd = _currentBlock.BlockEnd,
            LastUpdated = _currentBlock.LastUpdated,
            IsFinalized = _currentBlock.IsFinalized,
            ActiveSeconds = _currentBlock.ActiveSeconds,
            AfkSeconds = _currentBlock.AfkSeconds,
            ContextSwitchCount = _currentBlock.ContextSwitchCount,
            Windows = _currentBlock.Windows,
            FocusSegments = new List<FocusSegment>(_currentBlock.FocusSegments),
            AfkPeriods = new List<AfkPeriod>(_currentBlock.AfkPeriods)
        };

        if (_activeFocus != null && _activeFocus.DurationSeconds > 0)
            copy.FocusSegments.Add(_activeFocus);
        if (_activeAfk != null)
            copy.AfkPeriods.Add(_activeAfk);

        return copy;
    }

    public string SaveBlockNow()
    {
        lock (_sync)
        {
            DateTime now = DateTime.Now;
            FlushLocked(now, writeBlockSnapshot: true);
            return MarkdownLogWriter.GetDayMarkdownPath(_config, _currentBlock.Date);
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_sync)
        {
            if (_isPaused == paused) return;
            _isPaused = paused;
            if (paused)
            {
                CloseActiveFocusLocked(DateTime.Now, "Paused");
            }
        }
    }

    public void SetPrivateMode(bool privateMode)
    {
        lock (_sync)
        {
            _isPrivateMode = privateMode;
        }
    }

    public LiveSnapshot GetLiveSnapshot()
    {
        lock (_sync)
        {
            var blockCopy = CreateSnapshotBlockForReportingLocked();
            var report = BlockAnalyzer.Analyze(blockCopy, _config);

            string activeProc = _activeFocus?.ProcessName ?? "-";
            string activeTitle = _isPaused
                ? "Monitoring paused"
                : (_activeAfk != null ? $"AFK / Idle ({_latestIdleSeconds}s)" : (_activeFocus?.Title ?? "Desktop / No focus"));
            string activeProj = _activeFocus?.ProjectTag ?? "-";

            return new LiveSnapshot
            {
                State = _isPaused ? TrackerState.Paused : (_isPrivateMode ? TrackerState.PrivateMode : (_activeAfk != null || _isSessionLocked ? TrackerState.AfkIdle : TrackerState.Watching)),
                IsPaused = _isPaused,
                IsPrivateMode = _isPrivateMode,
                CurrentDate = _currentBlock.Date,
                CurrentBlockSlot = _currentBlock.BlockSlot,
                CurrentBlockLabel = _currentBlock.BlockLabel,
                BlockActiveSeconds = _currentBlock.ActiveSeconds,
                BlockAfkSeconds = _currentBlock.AfkSeconds,
                BlockOpenWindowCount = _latestOpenWindows.Count,
                ActiveProcess = activeProc,
                ActiveTitle = activeTitle,
                ActiveProject = activeProj,
                IdleSeconds = _latestIdleSeconds,
                OpenWindowsNow = new List<LiveWindowView>(_latestOpenWindows),
                TopBlockWindows = report.TopWindowsByFocus.Take(20).ToList(),
                RecentInterruptions = report.Interruptions.Take(15).ToList()
            };
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        try { _flushWait?.Unregister(null); } catch { }
        try { _flushEvent?.Dispose(); } catch { }
        _pollTimer.Dispose();

        lock (_sync)
        {
            DateTime now = DateTime.Now;
            CloseActiveFocusLocked(now, "Closed");
            ExitAfkLocked(now);
            _currentBlock.LastUpdated = now;
            FlushLocked(now, writeBlockSnapshot: true);
        }
    }
}
