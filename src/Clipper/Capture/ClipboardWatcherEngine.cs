using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Clipper.Reporting;

namespace Clipper.Capture;

public sealed partial class ClipboardWatcherEngine : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [GeneratedRegex(@"^https?://\S+$", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"\b(sk-[A-Za-z0-9_\-]{16,}|AIza[A-Za-z0-9_\-]{20,}|ghp_[A-Za-z0-9]{20,}|gho_[A-Za-z0-9]{20,})\b")]
    private static partial Regex SecretTokenRegex();

    private sealed class ListenerWindow : NativeWindow
    {
        private readonly Action _onUpdate;

        public ListenerWindow(Action onUpdate)
        {
            _onUpdate = onUpdate;
            CreateHandle(new CreateParams());
            AddClipboardFormatListener(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmClipboardUpdate)
            {
                _onUpdate();
            }
            base.WndProc(ref m);
        }

        public void Destroy()
        {
            if (Handle != IntPtr.Zero)
            {
                RemoveClipboardFormatListener(Handle);
                DestroyHandle();
            }
        }
    }

    private readonly AppConfig _config;
    private readonly HashSet<string> _ignoredProcesses;
    private readonly object _sync = new();
    private readonly ListenerWindow? _listenerWindow;
    private readonly System.Threading.Timer _flushTimer;
    private readonly EventWaitHandle? _flushEvent;
    private readonly RegisteredWaitHandle? _flushWait;
    private readonly StringBuilder _titleBuf = new(512);

    private ClipperBlockState _currentBlock;
    private string _lastHash = string.Empty;
    private string? _ignoreHashOnce;
    private bool _isPaused;
    private bool _isPrivateMode;
    private bool _dirty;
    private bool _disposed;

    public event Action? OnItemCaptured;

    public bool IsPaused { get { lock (_sync) return _isPaused; } }
    public bool IsPrivateMode { get { lock (_sync) return _isPrivateMode; } }

    public ClipperState State
    {
        get
        {
            lock (_sync)
            {
                if (_isPaused) return ClipperState.Paused;
                if (_isPrivateMode) return ClipperState.PrivateMode;
                return ClipperState.Watching;
            }
        }
    }

    public ClipboardWatcherEngine(AppConfig config, bool installClipboardListener = true)
    {
        _config = config;
        _ignoredProcesses = new HashSet<string>(config.IgnoredProcesses, StringComparer.OrdinalIgnoreCase);
        _currentBlock = InitializeOrRecoverBlock(DateTime.Now);

        if (installClipboardListener)
        {
            _listenerWindow = new ListenerWindow(OnClipboardChanged);
            try
            {
                _flushEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.FlushNowEventName);
                _flushWait = ThreadPool.RegisterWaitForSingleObject(_flushEvent, (_, _) =>
                {
                    lock (_sync)
                    {
                        if (!_disposed)
                        {
                            RolloverIfNeededLocked(DateTime.Now);
                            FlushLocked(writeBlockSnapshot: true);
                        }
                    }
                }, null, -1, false);
            }
            catch { }
        }

        _flushTimer = new System.Threading.Timer(_ =>
        {
            lock (_sync)
            {
                if (_disposed) return;
                bool rolled = RolloverIfNeededLocked(DateTime.Now);
                if (_dirty || rolled)
                    FlushLocked(writeBlockSnapshot: false);
            }
        }, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(_config.FlushIntervalSeconds));
    }

    private ClipperBlockState InitializeOrRecoverBlock(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd");
        int blockIdx = BlockSlotHelper.GetBlockIndex(now);

        foreach (var old in ClipperLogWriter.FindUnfinalizedPreviousLiveStates(_config, today, blockIdx))
        {
            old.IsFinalized = true;
            ClipperLogWriter.WriteBlockReportAndRebuildMarkdown(_config, old, writeFinalJson: true);
            ClipperLogWriter.SaveLiveState(_config, old);
        }

        var existingToday = ClipperLogWriter.TryLoadLiveState(_config, today);
        if (existingToday != null && !existingToday.IsFinalized && existingToday.BlockIndex == blockIdx)
        {
            if (existingToday.Items.Count > 0)
                _lastHash = existingToday.Items[^1].Hash;
            return existingToday;
        }

        return CreateNewBlock(now);
    }

    private static ClipperBlockState CreateNewBlock(DateTime now)
    {
        int idx = BlockSlotHelper.GetBlockIndex(now);
        return new ClipperBlockState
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

    private void OnClipboardChanged()
    {
        if (_disposed || IsPaused || IsPrivateMode) return;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                (string procName, string rawTitle) = GetForegroundInfo();
                if (_ignoredProcesses.Contains(procName) || IsPrivateTitle(rawTitle))
                    return;

                if (Clipboard.ContainsText())
                {
                    string text = Clipboard.GetText();
                    if (!string.IsNullOrWhiteSpace(text))
                        RecordTextClip(DateTime.Now, procName, rawTitle, text);
                    return;
                }

                if (Clipboard.ContainsFileDropList())
                {
                    var files = Clipboard.GetFileDropList();
                    if (files.Count > 0)
                    {
                        var list = files.Cast<string>().Take(25).ToList();
                        string joined = string.Join("\n", list);
                        RecordClipInternal(DateTime.Now, procName, rawTitle, "Files", joined, null);
                    }
                    return;
                }

                if (_config.SaveImages && Clipboard.ContainsImage())
                {
                    using var img = Clipboard.GetImage();
                    if (img != null)
                        RecordImageClip(DateTime.Now, procName, rawTitle, img);
                    return;
                }
                return;
            }
            catch (ExternalException)
            {
                Thread.Sleep(25);
            }
            catch (Exception ex)
            {
                Program.LogFatal("OnClipboardChanged", ex);
                return;
            }
        }
    }

    public void RecordTextClip(DateTime now, string procName, string rawTitle, string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return;
        string cleaned = _config.ScrubSecrets ? SecretTokenRegex().Replace(rawText, "[SECRET_REDACTED]") : rawText;
        if (cleaned.Length > _config.MaxTextLength)
            cleaned = cleaned[.._config.MaxTextLength];

        string kind = ClassifyText(cleaned);
        RecordClipInternal(now, procName, rawTitle, kind, cleaned, null);
    }

    private void RecordImageClip(DateTime now, string procName, string rawTitle, Image img)
    {
        string date = now.ToString("yyyy-MM-dd");
        string imgDir = Path.Combine(ClipperLogWriter.GetDayFolder(_config, date), "images");
        Directory.CreateDirectory(imgDir);

        using var ms = new MemoryStream();
        img.Save(ms, ImageFormat.Png);
        byte[] bytes = ms.ToArray();
        if (bytes.Length > _config.MaxImageSizeMb * 1024 * 1024)
            return;

        string hash = Convert.ToHexString(SHA256.HashData(bytes))[..16];
        string fileName = $"clip_{now:HH-mm-ss}_{hash[..6]}.png";
        string fullPath = Path.Combine(imgDir, fileName);
        if (!File.Exists(fullPath))
            File.WriteAllBytes(fullPath, bytes);

        string preview = $"[Imagem {img.Width}x{img.Height}] {fileName}";
        RecordClipInternal(now, procName, rawTitle, "Image", preview, fullPath, explicitHash: hash);
    }

    private void RecordClipInternal(DateTime now, string procName, string rawTitle, string kind, string content, string? imagePath, string? explicitHash = null)
    {
        string hash = explicitHash ?? ComputeHash(kind + "|" + content);

        lock (_sync)
        {
            if (_disposed || _isPaused || _isPrivateMode) return;
            if (_ignoredProcesses.Contains(procName) || IsPrivateTitle(rawTitle)) return;

            if (_ignoreHashOnce != null && _ignoreHashOnce == hash)
            {
                _ignoreHashOnce = null;
                return;
            }

            RolloverIfNeededLocked(now);

            if (hash == _lastHash && _currentBlock.Items.Count > 0)
            {
                _currentBlock.Items[^1].RepeatCount++;
                _currentBlock.Items[^1].Timestamp = now;
                _currentBlock.LastUpdated = now;
                _dirty = true;
                return;
            }

            _lastHash = hash;
            string projectTag = ClassifyProject(procName, rawTitle);
            string oneLine = content.Replace("\r", " ").Replace("\n", " ↵ ").Trim();
            string preview = oneLine.Length > 120 ? oneLine[..117] + "..." : oneLine;

            var entry = new ClipboardItemEntry
            {
                Timestamp = now,
                Kind = kind,
                Hash = hash,
                ProcessName = procName,
                WindowTitle = rawTitle.Length > 140 ? rawTitle[..137] + "..." : rawTitle,
                ProjectTag = projectTag,
                Content = content,
                Preview = preview,
                ImagePath = imagePath,
                CharCount = content.Length
            };

            _currentBlock.Items.Add(entry);
            if (_currentBlock.Items.Count > _config.MaxItemsPerBlock)
                _currentBlock.Items.RemoveAt(0);

            _currentBlock.TotalClips++;
            if (kind == "URL") _currentBlock.UrlClips++;
            else if (kind == "Image") _currentBlock.ImageClips++;
            else _currentBlock.TextClips++;

            _currentBlock.ByKind[kind] = _currentBlock.ByKind.GetValueOrDefault(kind) + 1;
            _currentBlock.ByProject[projectTag] = _currentBlock.ByProject.GetValueOrDefault(projectTag) + 1;
            _currentBlock.LastUpdated = now;
            _dirty = true;
        }

        OnItemCaptured?.Invoke();
    }

    public void CopyTextWithoutDuplicating(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        string kind = ClassifyText(text);
        lock (_sync)
        {
            _ignoreHashOnce = ComputeHash(kind + "|" + text);
        }
        Clipboard.SetText(text);
    }

    public static string ClassifyText(string text)
    {
        string trimmed = text.Trim();
        if (UrlRegex().IsMatch(trimmed))
            return "URL";
        if (trimmed.Contains("Exception", StringComparison.Ordinal) ||
            trimmed.Contains("Traceback", StringComparison.Ordinal) ||
            trimmed.Contains("error CS", StringComparison.Ordinal) ||
            trimmed.Contains("at line ", StringComparison.OrdinalIgnoreCase))
            return "Error";
        if ((trimmed.StartsWith(@"C:\", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith(@"D:\", StringComparison.OrdinalIgnoreCase)) && !trimmed.Contains('\n'))
            return "Path";
        if (trimmed.Contains('{') && trimmed.Contains('}') || trimmed.Contains("def ") || trimmed.Contains("public class") || trimmed.Contains("SELECT "))
            return "Code";
        return "Text";
    }

    private string ClassifyProject(string processName, string title)
    {
        foreach (var rule in _config.ProjectRules)
        {
            if (string.IsNullOrWhiteSpace(rule.Tag)) continue;
            bool matched = rule.Keywords.Any(kw => !string.IsNullOrWhiteSpace(kw) &&
                (title.Contains(kw, StringComparison.OrdinalIgnoreCase) || processName.Contains(kw, StringComparison.OrdinalIgnoreCase)));
            if (!matched)
                matched = rule.Processes.Any(p => !string.IsNullOrWhiteSpace(p) && processName.Equals(p, StringComparison.OrdinalIgnoreCase));
            if (matched) return rule.Tag;
        }
        return "Outros";
    }

    private bool IsPrivateTitle(string rawTitle)
        => _config.PrivateTitleKeywords.Any(kw => !string.IsNullOrWhiteSpace(kw) && rawTitle.Contains(kw, StringComparison.OrdinalIgnoreCase));

    private (string ProcName, string RawTitle) GetForegroundInfo()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return ("Desktop", "Área de Trabalho");

        GetWindowThreadProcessId(hwnd, out uint pid);
        string procName = "Unknown";
        if (pid != 0)
        {
            try
            {
                using var p = Process.GetProcessById((int)pid);
                procName = p.ProcessName;
            }
            catch { }
        }

        _titleBuf.Clear();
        int len = GetWindowTextLengthW(hwnd);
        if (len > 0)
        {
            if (_titleBuf.Capacity < Math.Min(len + 2, 512))
                _titleBuf.Capacity = Math.Min(len + 2, 512);
            GetWindowTextW(hwnd, _titleBuf, _titleBuf.Capacity);
        }
        string title = _titleBuf.ToString().Trim();
        return (procName, string.IsNullOrEmpty(title) ? $"({procName})" : title);
    }

    private static string ComputeHash(string s)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];

    private bool RolloverIfNeededLocked(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd");
        int blockIdx = BlockSlotHelper.GetBlockIndex(now);
        if (_currentBlock.Date == today && _currentBlock.BlockIndex == blockIdx)
            return false;

        _currentBlock.IsFinalized = true;
        _currentBlock.LastUpdated = _currentBlock.BlockEnd < now ? _currentBlock.BlockEnd : now;
        ClipperLogWriter.WriteBlockReportAndRebuildMarkdown(_config, _currentBlock, writeFinalJson: true);
        ClipperLogWriter.SaveLiveState(_config, _currentBlock);

        _currentBlock = CreateNewBlock(now);
        _dirty = true;
        return true;
    }

    private void FlushLocked(bool writeBlockSnapshot)
    {
        _dirty = false;
        ClipperLogWriter.SaveLiveState(_config, _currentBlock);
        ClipperLogWriter.WriteBlockReportAndRebuildMarkdown(_config, _currentBlock, writeFinalJson: writeBlockSnapshot);
    }

    public string SaveBlockNow()
    {
        lock (_sync)
        {
            FlushLocked(writeBlockSnapshot: true);
            return ClipperLogWriter.GetDayMarkdownPath(_config, _currentBlock.Date);
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_sync) { _isPaused = paused; }
    }

    public void SetPrivateMode(bool privateMode)
    {
        lock (_sync) { _isPrivateMode = privateMode; }
    }

    public LiveClipboardSnapshot GetLiveSnapshot()
    {
        lock (_sync)
        {
            return new LiveClipboardSnapshot
            {
                State = _isPaused ? ClipperState.Paused : (_isPrivateMode ? ClipperState.PrivateMode : ClipperState.Watching),
                IsPaused = _isPaused,
                IsPrivateMode = _isPrivateMode,
                CurrentDate = _currentBlock.Date,
                CurrentBlockSlot = _currentBlock.BlockSlot,
                TotalClips = _currentBlock.TotalClips,
                UrlClips = _currentBlock.UrlClips,
                ImageClips = _currentBlock.ImageClips,
                RecentItems = _currentBlock.Items.AsEnumerable().Reverse().Take(50).ToList()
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
        _listenerWindow?.Destroy();

        lock (_sync)
        {
            _currentBlock.LastUpdated = DateTime.Now;
            FlushLocked(writeBlockSnapshot: true);
        }
    }
}
