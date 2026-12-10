using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Seer.Tracking;

public readonly record struct RawWindowSample(
    IntPtr Hwnd,
    uint Pid,
    string ProcessName,
    string RawTitle,
    bool IsForeground,
    bool IsMinimized);

public sealed class Win32WindowApi
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExNoActivate = 0x08000000L;
    private const int DwmwaCloaked = 14;
    private const uint GaRootOwner = 3;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    // Reused buffers to minimize GC pressure and RAM overhead
    private readonly StringBuilder _titleBuffer = new(512);
    private readonly Dictionary<uint, (string Name, DateTime CachedAt)> _pidCache = new();
    private DateTime _lastCachePrune = DateTime.UtcNow;

    public int GetIdleSeconds()
    {
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii))
            return 0;

        uint tickCount = unchecked((uint)Environment.TickCount);
        uint elapsedMs = unchecked(tickCount - lii.dwTime);
        return (int)(elapsedMs / 1000u);
    }

    public List<RawWindowSample> CaptureVisibleWindows(HashSet<string> ignoredProcesses)
    {
        var results = new List<RawWindowSample>(32);
        IntPtr fgHwnd = GetForegroundWindow();
        IntPtr fgRoot = fgHwnd != IntPtr.Zero ? GetAncestor(fgHwnd, GaRootOwner) : IntPtr.Zero;

        PrunePidCacheIfNeeded();

        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            int textLen = GetWindowTextLengthW(hWnd);
            if (textLen <= 0)
                return true;

            long exStyle = IntPtr.Size == 8
                ? GetWindowLongPtr64(hWnd, GwlExStyle).ToInt64()
                : GetWindowLong32(hWnd, GwlExStyle);

            if ((exStyle & WsExToolWindow) != 0)
                return true;

            // Skip invisible UWP/background cloaked windows
            if (DwmGetWindowAttribute(hWnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            bool isMinimized = IsIconic(hWnd);
            if (!isMinimized && GetWindowRect(hWnd, out RECT rect))
            {
                int width = rect.Right - rect.Left;
                int height = rect.Bottom - rect.Top;
                if (width <= 1 || height <= 1)
                    return true;
            }

            if ((exStyle & WsExNoActivate) != 0 && hWnd != fgHwnd)
                return true;

            _titleBuffer.Clear();
            int needed = Math.Min(textLen + 2, 512);
            if (_titleBuffer.Capacity < needed)
                _titleBuffer.Capacity = needed;

            int copied = GetWindowTextW(hWnd, _titleBuffer, _titleBuffer.Capacity);
            if (copied <= 0)
                return true;

            string title = _titleBuffer.ToString().Trim();
            if (string.IsNullOrEmpty(title))
                return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == 0)
                return true;

            string procName = ResolveProcessName(pid);
            if (string.IsNullOrEmpty(procName) || ignoredProcesses.Contains(procName))
                return true;

            // Skip Windows Desktop shell host ("Program Manager")
            if (procName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase))
                return true;

            bool isFg = hWnd == fgHwnd || (fgRoot != IntPtr.Zero && hWnd == fgRoot);
            results.Add(new RawWindowSample(hWnd, pid, procName, title, isFg, isMinimized));
            return true;
        }, IntPtr.Zero);

        return results;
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
            return string.Empty;
        }
    }

    private void PrunePidCacheIfNeeded()
    {
        DateTime now = DateTime.UtcNow;
        if ((now - _lastCachePrune).TotalMinutes < 5)
            return;

        _lastCachePrune = now;
        var stale = new List<uint>();
        foreach (var kv in _pidCache)
        {
            if ((now - kv.Value.CachedAt).TotalMinutes >= 5)
                stale.Add(kv.Key);
        }
        foreach (uint pid in stale)
            _pidCache.Remove(pid);
    }
}
