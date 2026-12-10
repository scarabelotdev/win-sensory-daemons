using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Typer.Capture;

public readonly record struct KeyEventItem(
    DateTime Timestamp,
    uint VkCode,
    uint ScanCode,
    uint Flags,
    bool Ctrl,
    bool Alt,
    bool Shift,
    bool Win);

public readonly record struct ForegroundContext(
    IntPtr Hwnd,
    uint ThreadId,
    string ProcessName,
    string RawTitle,
    bool IsPasswordField);

public sealed partial class Win32KeyApi : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int GwlStyle = -16;
    private const long EsPassword = 0x0020L;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(
        uint wVirtKey,
        uint wScanCode,
        byte[] lpKeyState,
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff,
        int cchBuff,
        uint wFlags,
        IntPtr dwhkl);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    private readonly LowLevelKeyboardProc _hookProc;
    private IntPtr _hookHandle;

    private readonly StringBuilder _titleBuf = new(512);
    private readonly StringBuilder _unicodeBuf = new(16);
    private readonly byte[] _keyState = new byte[256];
    private readonly Dictionary<uint, (string Name, DateTime CachedAt)> _pidCache = new();
    private DateTime _lastCachePrune = DateTime.UtcNow;

    public event Action<KeyEventItem>? OnKeyCaptured;
    public event Action? OnPrivateHotkeyPressed;

    public Win32KeyApi()
    {
        _hookProc = HookCallback;
    }

    public void InstallHook()
    {
        if (_hookHandle != IntPtr.Zero) return;
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        IntPtr hMod = curMod != null ? GetModuleHandle(curMod.ModuleName) : IntPtr.Zero;
        _hookHandle = SetWindowsHookEx(WhKeyboardLl, _hookProc, hMod, 0);
    }

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    private static bool IsToggled(int vk) => (GetAsyncKeyState(vk) & 0x0001) != 0;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown))
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            uint vk = info.vkCode;

            // Ignore pure modifier presses
            if (vk is not (0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C))
            {
                bool ctrl = IsDown(0x11) || IsDown(0xA2) || IsDown(0xA3);
                bool alt = IsDown(0x12) || IsDown(0xA4) || IsDown(0xA5);
                bool shift = IsDown(0x10) || IsDown(0xA0) || IsDown(0xA1);
                bool win = IsDown(0x5B) || IsDown(0x5C);

                // Global privacy toggle: Ctrl + Alt + P
                if (ctrl && alt && !win && vk == (uint)Keys.P)
                {
                    OnPrivateHotkeyPressed?.Invoke();
                }
                else
                {
                    OnKeyCaptured?.Invoke(new KeyEventItem(
                        DateTime.Now,
                        vk,
                        info.scanCode,
                        info.flags,
                        ctrl,
                        alt,
                        shift,
                        win));
                }
            }
        }

        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    public ForegroundContext GetForegroundContext()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return new ForegroundContext(IntPtr.Zero, 0, "Desktop", "Área de Trabalho", false);

        PrunePidCacheIfNeeded();

        uint tid = GetWindowThreadProcessId(hwnd, out uint pid);
        string procName = pid != 0 ? ResolveProcessName(pid) : "Unknown";

        _titleBuf.Clear();
        int len = GetWindowTextLengthW(hwnd);
        if (len > 0)
        {
            if (_titleBuf.Capacity < Math.Min(len + 2, 512))
                _titleBuf.Capacity = Math.Min(len + 2, 512);
            GetWindowTextW(hwnd, _titleBuf, _titleBuf.Capacity);
        }
        string title = _titleBuf.ToString().Trim();
        if (string.IsNullOrEmpty(title))
            title = $"({procName})";

        bool isPassword = false;
        if (tid != 0)
        {
            var gti = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
            if (GetGUIThreadInfo(tid, ref gti) && gti.hwndFocus != IntPtr.Zero)
            {
                long style = IntPtr.Size == 8
                    ? GetWindowLongPtr64(gti.hwndFocus, GwlStyle).ToInt64()
                    : GetWindowLong32(gti.hwndFocus, GwlStyle);
                if ((style & EsPassword) != 0)
                    isPassword = true;
            }
        }

        return new ForegroundContext(hwnd, tid, procName, title, isPassword);
    }

    public string TranslateKey(in KeyEventItem item, uint threadId)
    {
        Array.Clear(_keyState);
        if (item.Shift) _keyState[0x10] = 0x80;
        if (IsToggled(0x14)) _keyState[0x14] = 0x01; // CapsLock

        // Preserve AltGr (Ctrl+Alt or RMenu) for symbols like ? / °
        if (item.Ctrl && item.Alt)
        {
            _keyState[0x11] = 0x80;
            _keyState[0x12] = 0x80;
        }

        IntPtr hkl = GetKeyboardLayout(threadId);
        _unicodeBuf.Clear();

        // Flag 0x4 (Win10+): do not modify active keyboard dead-key state
        int rc = ToUnicodeEx(item.VkCode, item.ScanCode, _keyState, _unicodeBuf, _unicodeBuf.Capacity, 0x4, hkl);
        if (rc > 0)
            return _unicodeBuf.ToString(0, Math.Min(rc, _unicodeBuf.Length));
        if (rc == -1 && _unicodeBuf.Length > 0)
            return _unicodeBuf[0].ToString(); // dead key char for our local composer
        return string.Empty;
    }

    private string ResolveProcessName(uint pid)
    {
        DateTime now = DateTime.UtcNow;
        if (_pidCache.TryGetValue(pid, out var cached) && (now - cached.CachedAt).TotalSeconds < 60)
            return cached.Name;

        try
        {
            using var p = Process.GetProcessById((int)pid);
            string name = p.ProcessName;
            _pidCache[pid] = (name, now);
            return name;
        }
        catch
        {
            return "Unknown";
        }
    }

    private void PrunePidCacheIfNeeded()
    {
        DateTime now = DateTime.UtcNow;
        if ((now - _lastCachePrune).TotalMinutes < 5)
            return;
        _lastCachePrune = now;
        var stale = _pidCache.Where(kv => (now - kv.Value.CachedAt).TotalMinutes >= 5).Select(kv => kv.Key).ToList();
        foreach (uint pid in stale)
            _pidCache.Remove(pid);
    }

    public void Dispose()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}

public static partial class TextSanitizer
{
    [GeneratedRegex(@"^\(\d+\+?\)\s*")]
    private static partial Regex LeadingBadgeRegex();

    [GeneratedRegex(@"^[●•\*]\s+")]
    private static partial Regex LeadingDotRegex();

    [GeneratedRegex(@"\b(sk-[A-Za-z0-9_\-]{16,}|AIza[A-Za-z0-9_\-]{20,}|ghp_[A-Za-z0-9]{20,}|gho_[A-Za-z0-9]{20,})\b")]
    private static partial Regex SecretTokenRegex();

    public static string NormalizeTitle(string rawTitle, string processName, AppConfig config, bool privateMode)
    {
        if (privateMode)
            return "[Modo Privado]";

        string title = rawTitle.Trim();
        if (string.IsNullOrEmpty(title))
            return $"({processName})";

        foreach (string kw in config.PrivateTitleKeywords)
        {
            if (!string.IsNullOrWhiteSpace(kw) &&
                title.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                return $"[Privado: {processName}]";
            }
        }

        title = LeadingBadgeRegex().Replace(title, string.Empty);
        title = LeadingDotRegex().Replace(title, string.Empty).Trim();
        return title.Length > 140 ? title[..137] + "..." : title;
    }

    public static bool IsPrivateWindow(string rawTitle, string processName, AppConfig config)
    {
        foreach (string kw in config.PrivateTitleKeywords)
        {
            if (!string.IsNullOrWhiteSpace(kw) &&
                rawTitle.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static string ClassifyProject(string processName, string title, AppConfig config)
    {
        foreach (var rule in config.ProjectRules)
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

    public static string ScrubSecretsIfEnabled(string text, bool scrub)
    {
        if (!scrub || string.IsNullOrEmpty(text))
            return text;
        return SecretTokenRegex().Replace(text, "[SECRET_REDACTED]");
    }
}
