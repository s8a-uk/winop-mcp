using System.Runtime.InteropServices;
using WinOp.Core;
using WinOp.Core.Contract;

namespace WinOp.Services.Platform;

// Window queries (BringToForeground lives in Guard)
static unsafe partial class Windows
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> cb, nint lParam);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindow(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool IsWindowVisible(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool IsIconic(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsZoomed(nint h);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint h, out uint pid);
    [LibraryImport("user32.dll")] private static partial int GetWindowTextLengthW(nint h);
    [LibraryImport("user32.dll")] private static partial int GetWindowTextW(nint h, char* buf, int n);
    [LibraryImport("user32.dll")] private static partial int GetClassNameW(nint h, char* buf, int n);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsHungAppWindow(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumChildWindows(nint h, delegate* unmanaged[Stdcall]<nint, nint, int> cb, nint lParam);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)] private static partial nint SendMessageTimeout(nint h, uint msg, nuint w, nint l, uint flags, uint timeoutMs, out nuint result);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint h, int cmd);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint h, int attr, out RECT v, int size);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint h, int attr, out int v, int size);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryFullProcessImageNameW(nint p, uint flags, char* buf, ref int n);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static int Collect(nint h, nint lParam) { ((List<nint>)GCHandle.FromIntPtr(lParam).Target!).Add(h); return 1; }

    [StructLayout(LayoutKind.Sequential)] struct Pt { public int X, Y; }
    [LibraryImport("user32.dll")] private static partial nint WindowFromPoint(Pt p);
    [LibraryImport("user32.dll")] private static partial nint GetAncestor(nint h, uint flags);

    public static nint Root(nint h) => GetAncestor(h, 2 /*GA_ROOT*/);
    public static nint RootOwner(nint h) => GetAncestor(h, 3 /*GA_ROOTOWNER*/);

    // Top-level window (GA_ROOT) at a screen point. 0 if none
    public static nint RootAt(int x, int y) { var h = WindowFromPoint(new Pt { X = x, Y = y }); return h == 0 ? 0 : GetAncestor(h, 2 /*GA_ROOT*/); }

    public static bool IsHung(nint h) => IsHungAppWindow(h);

    [LibraryImport("user32.dll")] private static partial nint MonitorFromPoint(Pt p, uint flags);
    // The point is on a monitor (MONITOR_DEFAULTTONULL)
    public static bool OnMonitor(int x, int y) => MonitorFromPoint(new Pt { X = x, Y = y }, 0) != 0;

    // top is a popup (drop-down, menu) of the process that owns root
    public static bool IsOwnPopup(nint top, nint root) => top != 0 && top != root && PidOf(top) == PidOf(root) && Classify.IsPopupStyle(GetWindowLongPtr(top, -16 /*GWL_STYLE*/));

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint h, int i);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowEnabled(nint h);
    [LibraryImport("user32.dll")] private static partial nint GetParent(nint h);
    [LibraryImport("user32.dll")] private static partial int GetDlgCtrlID(nint h);

    // invoke on a Win32 push button: WM_COMMAND/BN_CLICKED to its parent, which is what the button sends when clicked. UIA's Win32 proxy
    // made the target window foreground on InvokePattern.Invoke (real hardware). false if h is not such a button
    public static bool ClickPushButton(nint h)
    {
        if (h == 0 || !Classify.IsPushButton(Class(h), GetWindowLongPtr(h, -16 /*GWL_STYLE*/))) return false;
        // A click reaches only a shown button whose window chain is enabled (a modal dialog disables its owner); BN_CLICKED would not check
        for (var w = h; w != 0; w = w == Root(h) ? 0 : GetAncestor(w, 1 /*GA_PARENT*/))
        {
            if (!IsWindowVisible(w)) throw new WinOpException(ErrorCode.NotSupported, "the element is not visible");
            if (!IsWindowEnabled(w)) throw new WinOpException(ErrorCode.NotSupported, w == h ? "the element is disabled" : "the element's window is disabled (e.g. a modal dialog is open)");
        }
        // 3 s like the UIA transaction timeout: a handler that opens a modal dialog does not return until it closes
        var parent = GetParent(h);
        if (parent == 0) throw new WinOpException(ErrorCode.WindowNotFound, "the button's parent window no longer exists");
        if (SendMessageTimeout(parent, 0x0111 /*WM_COMMAND*/, (nuint)(GetDlgCtrlID(h) & 0xFFFF) /*HIWORD BN_CLICKED = 0*/, h, 2 /*SMTO_ABORTIFHUNG*/, 3000, out _) == 0)
            throw Marshal.GetLastPInvokeError() == 5 /*ERROR_ACCESS_DENIED: UIPI*/
                ? new WinOpException(ErrorCode.BlockedByPrivilege, "the button's window needs higher privilege than this server")
                : new WinOpException(ErrorCode.Timeout, "the button did not return within 3 s (e.g. it opened a modal dialog)");
        return true;
    }

    public static bool IsForeground(nint h) => GetForegroundWindow() is var fg && (fg == h || IsOwnPopup(fg, h));

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint h, out RECT r);

    // DWMWA_EXTENDED_FRAME_BOUNDS (rectangle without the invisible border). Used for screenshot's origin and the window rectangle.
    // DWM has none for a child window (a child-window snapshot had the header rectangle 0): its window rectangle then
    public static (int L, int T, int R, int B) FrameBounds(nint h)
    {
        if (DwmGetWindowAttribute(h, 9, out RECT r, sizeof(RECT)) != 0) GetWindowRect(h, out r);
        return (r.L, r.T, r.R, r.B);
    }

    static Rect ToRect((int L, int T, int R, int B) r) => new(r.L, r.T, r.R - r.L, r.B - r.T);

    // First line of snapshot (the title is not included)
    public static WindowHeader Header(nint h, uint pid, string integrity, bool fullAccess) =>
        new(h, Class(h), pid, ToRect(FrameBounds(h)), integrity, fullAccess);

    // Strings of child windows. GetWindowText is not used (it returns the string from creation, not the current content).
    // WM_GETTEXT is sent with SMTO_ABORTIFHUNG + 1 second. Empty strings are not included. Limits per call: 500 children / 4000 chars each
    // The window or one of its child windows is Chromium's (Electron, Chrome; WebView2 and Tauri host it in a child)
    public static bool HasChromium(nint top)
    {
        if (Classify.IsChromium(Class(top))) return true;
        var kids = new List<nint>();
        var gc = GCHandle.Alloc(kids);
        try { EnumChildWindows(top, &Collect, GCHandle.ToIntPtr(gc)); } finally { gc.Free(); }
        return kids.Take(500).Any(h => Classify.IsChromium(Class(h)));
    }

    // Restore a minimized window the way the taskbar does (WM_SYSCOMMAND SC_RESTORE): Flutter kept its focused field that way and lost it
    // after ShowWindow(SW_RESTORE) (real hardware). ShowWindow stays as the fallback (a hung window, or UIPI dropping the message)
    public static void Restore(nint h)
    {
        SendMessageTimeout(h, 0x0112 /*WM_SYSCOMMAND*/, 0xF120 /*SC_RESTORE*/, 0, 2 /*SMTO_ABORTIFHUNG*/, 1000, out _);
        if (IsIconic(h)) ShowWindow(h, 9 /*SW_RESTORE*/);
    }

    public static List<ChildText> ChildTexts(nint top)
    {
        const uint WM_GETTEXT = 0x0D, WM_GETTEXTLENGTH = 0x0E, SMTO_ABORTIFHUNG = 2;
        var kids = new List<nint>();
        var gc = GCHandle.Alloc(kids);
        try { EnumChildWindows(top, &Collect, GCHandle.ToIntPtr(gc)); } finally { gc.Free(); }
        var res = new List<ChildText>();
        foreach (var h in kids.Take(500))
        {
            if (SendMessageTimeout(h, WM_GETTEXTLENGTH, 0, 0, SMTO_ABORTIFHUNG, 1000, out var len) == 0 || len == 0) continue;
            var buf = new char[(int)Math.Min(len, 4000) + 1]; // (int) of a huge length from a hostile window went negative
            fixed (char* b = buf)
                if (SendMessageTimeout(h, WM_GETTEXT, (nuint)buf.Length, (nint)b, SMTO_ABORTIFHUNG, 1000, out var got) != 0 && got > 0)
                    res.Add(new(h, Class(h), new string(b, 0, (int)Math.Min(got, (nuint)buf.Length - 1))));
        }
        return res;
    }

    [StructLayout(LayoutKind.Sequential)] struct MonitorInfoEx { public int Size; public RECT Monitor, Work; public uint Flags; public fixed char Device[32]; }
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumDisplayMonitors(nint hdc, nint clip, delegate* unmanaged[Stdcall]<nint, nint, nint, nint, int> cb, nint lParam);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfo(nint m, ref MonitorInfoEx info);
    [LibraryImport("shcore.dll")] private static partial int GetDpiForMonitor(nint m, int type, out uint x, out uint y);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static int CollectMonitor(nint m, nint hdc, nint rc, nint lParam) { ((List<nint>)GCHandle.FromIntPtr(lParam).Target!).Add(m); return 1; }

    // List of monitors (virtual-screen coordinates in physical pixels). Numbered from 1 in EnumDisplayMonitors order. Device (\\.\DISPLAYn) is a clue to the number in Windows settings
    public static List<MonitorInfo> Monitors()
    {
        var hs = new List<nint>();
        var gc = GCHandle.Alloc(hs);
        try { EnumDisplayMonitors(0, 0, &CollectMonitor, GCHandle.ToIntPtr(gc)); } finally { gc.Free(); }
        var res = new List<MonitorInfo>();
        foreach (var m in hs)
        {
            var mi = new MonitorInfoEx { Size = sizeof(MonitorInfoEx) };
            if (!GetMonitorInfo(m, ref mi)) continue;
            var dpi = GetDpiForMonitor(m, 0 /*MDT_EFFECTIVE_DPI*/, out var dx, out _) == 0 ? dx : 0;
            res.Add(new(res.Count + 1, new string(mi.Device).TrimEnd('\0'), (mi.Flags & 1 /*MONITORINFOF_PRIMARY*/) != 0,
                ToRect((mi.Monitor.L, mi.Monitor.T, mi.Monitor.R, mi.Monitor.B)), ToRect((mi.Work.L, mi.Work.T, mi.Work.R, mi.Work.B)), (int)dpi));
        }
        return res;
    }

    // Visible, not cloaked top-level windows. Untitled ones only when asked
    public static List<WindowInfo> List(bool includeUntitled)
    {
        var all = new List<nint>();
        var gc = GCHandle.Alloc(all);
        try { EnumWindows(&Collect, GCHandle.ToIntPtr(gc)); } finally { gc.Free(); }
        var fg = GetForegroundWindow();
        var res = new List<WindowInfo>();
        foreach (var h in all)
        {
            if (!IsWindowVisible(h) || (DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out int cloaked, 4) == 0 && cloaked != 0)) continue;
            var title = Title(h);
            if (title == "" && !includeUntitled) continue;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == Environment.ProcessId && Class(h) is var own && (own == "WinOpBadge" || own.StartsWith("WinOpOverlay", StringComparison.Ordinal))) continue; // our own ring and badge
            var state = IsIconic(h) ? WindowState.Minimized : IsZoomed(h) ? WindowState.Maximized : WindowState.Normal;
            var (integrity, full, _) = Privilege.Target(pid);
            res.Add(new(h, title, Class(h), pid, ProcName(pid), ToRect(FrameBounds(h)), state, h == fg, integrity, full, integrity == "unknown"));
        }
        return res;
    }

    // Process ID of hwnd. 0 if there is no window
    public static uint PidOf(nint h) => IsWindow(h) ? (GetWindowThreadProcessId(h, out var pid) != 0 ? pid : 0) : 0;

    static string Title(nint h)
    {
        var buf = new char[GetWindowTextLengthW(h) + 1];
        fixed (char* b = buf) return new string(b, 0, GetWindowTextW(h, b, buf.Length));
    }

    internal static string Class(nint h)
    {
        var buf = new char[256];
        fixed (char* b = buf) return new string(b, 0, GetClassNameW(h, b, buf.Length));
    }

    static string ProcName(uint pid)
    {
        var p = Privilege.OpenProcess(0x1000, false, pid);
        if (p == 0) return "?";
        try
        {
            var buf = new char[1024]; var n = buf.Length;
            fixed (char* b = buf) return QueryFullProcessImageNameW(p, 0, b, ref n) ? Path.GetFileName(new string(b, 0, n)) : "?";
        }
        finally { CloseHandle(p); }
    }
}
