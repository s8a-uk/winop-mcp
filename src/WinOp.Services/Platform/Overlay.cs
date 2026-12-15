using System.Runtime.InteropServices;
using WinOp.Core;

namespace WinOp.Services.Platform;

// Visual "AI is operating" indicators:
// - Ring: a click-through, non-activating rounded frame around the target window, hollowed out with SetWindowRgn so it never occludes
//   window content or interferes with WindowFromPoint checks. Its inner edge overlaps the window's 1px border to avoid a visible gap.
//   Turns red around the foreground window while paused, flashes green for 2 s on resume, and fades out over 200 ms.
// - Badge: a status banner at the bottom-right of the primary monitor's work area showing the current action (for 60 s after the last call)
//   or the paused state, along with the pause hotkey.
// Callers write state under `gate`; a dedicated UI thread owns the Win32 windows and handles all painting.
static unsafe partial class Overlay
{
    [StructLayout(LayoutKind.Sequential)] struct WndClass { public uint Size, Style; public nint Proc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background, Menu, ClassName, IconSm; } // WNDCLASSEXW
    [StructLayout(LayoutKind.Sequential)] struct Msg { public nint Hwnd; public uint Message; public nuint W; public nint L; public uint Time; public int X, Y; }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)] private static partial ushort RegisterClassEx(ref WndClass c);
    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW")] private static partial nint CreateWindowEx(uint ex, nint cls, nint title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint h, int cmd);
    [LibraryImport("user32.dll")] private static partial nuint SetTimer(nint h, nuint id, uint ms, nint proc);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")] private static partial int GetMessage(out Msg m, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")] private static partial nint DispatchMessage(in Msg m);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("gdi32.dll")] private static partial nint CreateSolidBrush(uint rgb);
    [LibraryImport("gdi32.dll")] private static partial nint CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [LibraryImport("gdi32.dll")] private static partial int CombineRgn(nint dst, nint a, nint b, int mode);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint o);
    [LibraryImport("user32.dll")] private static partial int SetWindowRgn(nint h, nint rgn, [MarshalAs(UnmanagedType.Bool)] bool redraw);
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsZoomed(nint h);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint h, int attr, out int v, int size);
    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")] private static partial nint DefWindowProc(nint h, uint msg, nuint w, nint l);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandle(string? name);

    public const int Active = 0, Paused = 1, Resumed = 2;
    static readonly uint[] Colors = [0x0000A5FF /*amber RGB(255,165,0)*/, 0x000000E0 /*red*/, 0x0000C000 /*green*/]; // COLORREF is 0x00BBGGRR
    const int HoldMs = 3000, FlashMs = 2000, FadeMs = 200, BadgeFadeInMs = 140;
    const byte RingAlpha = 230, BadgeAlpha = 255;

    static readonly object gate = new();
    static nint target; static int kind; static long until; // window to show, color, time to hide (TickCount64)
    static nint[] rings = [];                               // ring window per color
    static (nint, int, int, int, int, int, int) shown;     // current display (window, color, rect, corner radius; not moved if unchanged)
    static long fadeStart, badgeFadeStart, badgeFadeInStart; // TickCount64 when fading began (0 = not fading)
    static nuint timer; static uint timerMs;                // the thread timer: 100 ms, 20 ms while something fades

    const int BadgeHoldMs = 60_000;
    static string lastTool = ""; static long lastCall;      // last call (TickCount64; 0 = none yet)
    static nint badge;
    static bool badgeReady;
    static OverlayGeometry.Badge badgeGeom;
    static string badgeTitle = "", badgeAction = "", badgeElapsed = "", badgeHint = ""; static int badgeKind = -1; // current display (-1 = hidden)

    static Func<bool> paused = () => false;
    static Action<string> log = _ => { };
    static bool ja, wasPaused;

    // paused: the service's signal (the hooks, or the scenario's substitute). log: one line. japanese: badge language
    public static void Start(Func<bool> isPaused, Action<string> writeLog, bool japanese)
    {
        paused = isPaused; log = writeLog; ja = japanese;
        new Thread(Loop) { IsBackground = true, Name = "Overlay" }.Start();
    }

    // Called from the entry of every operation (only writes values)
    public static void Called(string tool) { lock (gate) { lastTool = tool; lastCall = Environment.TickCount64; } }

    // Called on every input step / invoke / set_value. Shown for 3 seconds after the last call
    public static void Show(nint hwnd) => Set(hwnd, Active, HoldMs);

    static void Set(nint h, int k, int ms) { lock (gate) { target = h; kind = k; until = Environment.TickCount64 + ms; } }

    static void Loop()
    {
        try
        {
            var inst = GetModuleHandle(null);
            var proc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&RingProc; // only the background brush is drawn; the procedure only handles WM_CLOSE
            rings = new nint[Colors.Length];
            for (var c = 0; c < Colors.Length; c++)
            {
                var name = Marshal.StringToHGlobalUni($"WinOpOverlay{c}");
                var wc = new WndClass { Size = (uint)sizeof(WndClass), Proc = proc, Instance = inst, Background = CreateSolidBrush(Colors[c]), ClassName = name };
                if (RegisterClassEx(ref wc) == 0) { log($"overlay RegisterClassEx failed {Marshal.GetLastPInvokeError()}"); return; }
                // WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE, WS_POPUP
                var h = CreateWindowEx(0x8 | 0x80 | 0x80000 | 0x20 | 0x08000000, name, 0, 0x80000000, 0, 0, 1, 1, 0, 0, inst, 0);
                if (h == 0) { log("overlay CreateWindowEx failed"); return; }
                SetLayeredWindowAttributes(h, 0, RingAlpha, 2 /*LWA_ALPHA*/);
                rings[c] = h;
            }
            badgeReady = BadgeRenderer.Init(log);
            var bname = Marshal.StringToHGlobalUni("WinOpBadge");
            var bc = new WndClass { Size = (uint)sizeof(WndClass), Proc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&BadgeProc, Instance = inst, ClassName = bname };
            if (RegisterClassEx(ref bc) == 0) { log($"overlay badge RegisterClassEx failed {Marshal.GetLastPInvokeError()}"); return; }
            badge = CreateWindowEx(0x8 | 0x80 | 0x80000 | 0x20 | 0x08000000, bname, 0, 0x80000000, 0, 0, 1, 1, 0, 0, inst, 0);
            if (badge == 0) { log("overlay badge CreateWindowEx failed"); return; }
            timer = SetTimer(0, 0, timerMs = 100, 0); // thread timer: every 100ms fit the position and hide at expiry (the ring follows even if the window moves)
            while (GetMessage(out var m, 0, 0, 0) > 0)
            {
                if (m.Message == 0x0113 /*WM_TIMER*/ && m.Hwnd == 0) Tick();
                else DispatchMessage(m);
            }
        }
        catch (Exception e) { log($"overlay failed {e.GetType().Name}"); } // a display failure must not stop the tool
    }

    static void Tick()
    {
        // The stop key toggles in the hook callback, which only writes the value; log it and flash here
        var p = paused();
        if (p != wasPaused)
        {
            wasPaused = p;
            log(p ? "paused by user" : "resumed by user");
            Set(GetForegroundWindow(), p ? Paused : Resumed, FlashMs);
        }
        TickBadge(p);
        TickRing(p);
        var ms = fadeStart != 0 || badgeFadeStart != 0 || badgeFadeInStart != 0 ? 20u : 100u;
        if (ms != timerMs) SetTimer(0, timer, timerMs = ms, 0); // same id: changes the interval
    }

    static void TickRing(bool p)
    {
        nint h; int k; long u;
        lock (gate) { h = target; k = kind; u = until; }
        if (p) { h = GetForegroundWindow(); k = Paused; u = long.MaxValue; } // while paused, keep red around the foreground window
        if (h == 0 || Environment.TickCount64 > u || Windows.PidOf(h) == 0 || Windows.IsIconic(h)) { FadeOut(); return; }
        var (l, t, r, b) = Windows.FrameBounds(h);
        var radius = CornerRadius(h);
        var now = (h, k, l, t, r, b, radius);
        if (now == shown) { if (fadeStart != 0) { SetLayeredWindowAttributes(rings[k], 0, RingAlpha, 2); fadeStart = 0; } return; } // an operation during the fade
        Hide();
        var ring = rings[k];
        var g = OverlayGeometry.RingFor(l, t, r, b, radius, IsZoomed(h));
        var outer = CreateRoundRectRgn(g.Outer.L, g.Outer.T, g.Outer.R, g.Outer.B, g.Outer.Ellipse, g.Outer.Ellipse);
        var inner = CreateRoundRectRgn(g.Inner.L, g.Inner.T, g.Inner.R, g.Inner.B, g.Inner.Ellipse, g.Inner.Ellipse);
        CombineRgn(outer, outer, inner, 4 /*RGN_DIFF*/);
        DeleteObject(inner);
        if (SetWindowRgn(ring, outer, true) == 0) DeleteObject(outer); // on success outer belongs to the OS
        SetWindowPos(ring, -1 /*HWND_TOPMOST*/, g.Window.X, g.Window.Y, g.Window.W, g.Window.H, 0x10 | 0x40 /*SWP_NOACTIVATE|SWP_SHOWWINDOW*/);
        shown = now;
    }

    static void TickBadge(bool p)
    {
        if (!badgeReady) return;
        string tool; long at;
        lock (gate) { tool = lastTool; at = lastCall; }
        var now = Environment.TickCount64;
        int kind; string title, action, elapsed, hint;
        if (p)
        {
            kind = Paused;
            title = UiText.BadgePausedTitle(ja);
            action = UiText.BadgePausedDetail(ja);
            elapsed = "";
            hint = UiText.BadgeResumeHint(ja);
        }
        else if (at != 0 && now - at < BadgeHoldMs)
        {
            kind = Active;
            title = UiText.BadgeActiveTitle(ja);
            action = UiText.Action(ja, tool);
            elapsed = UiText.BadgeElapsed(ja, (now - at) / 1000);
            hint = UiText.BadgePauseHint(ja);
        }
        else
        {
            if (badgeKind == -1) return;
            badgeFadeInStart = 0;
            if (badgeFadeStart == 0) badgeFadeStart = now;
            var a = OverlayGeometry.FadeAlpha(BadgeAlpha, now - badgeFadeStart, FadeMs);
            if (a == 0) { ShowWindow(badge, 0); badgeKind = -1; badgeFadeStart = 0; }
            else BadgeRenderer.SetAlpha(badge, a);
            return;
        }

        if (badgeFadeStart != 0)
        {
            badgeFadeStart = 0;
            BadgeRenderer.SetAlpha(badge, BadgeAlpha);
        }

        var appearing = badgeKind == -1;
        var changed = appearing || kind != badgeKind || title != badgeTitle || action != badgeAction || elapsed != badgeElapsed || hint != badgeHint;
        if (changed)
        {
            if (appearing || kind != badgeKind)
            {
                // Bottom right of the main screen's work area (excluding the taskbar). Size follows the screen DPI.
                // No primary monitor for a moment (display switch, resume): state is left unchanged, so the next tick tries again
                if (Windows.Monitors().FirstOrDefault(x => x.Primary) is not { } m) return;
                badgeGeom = OverlayGeometry.BadgeFor(m.WorkArea, m.Dpi);
            }
            if (appearing) badgeFadeInStart = now;
            var alpha = badgeFadeInStart != 0 ? OverlayGeometry.FadeInAlpha(BadgeAlpha, now - badgeFadeInStart, BadgeFadeInMs) : BadgeAlpha;
            if (alpha == BadgeAlpha) badgeFadeInStart = 0;
            BadgeRenderer.Render(badge, badgeGeom, kind == Paused, UiText.Font(ja), title, action, elapsed, hint, UiText.BadgeHotkeyKeys, alpha);
            if (appearing) SetWindowPos(badge, -1 /*HWND_TOPMOST*/, 0, 0, 0, 0, 0x10 | 0x40 | 0x01 | 0x02 /*SWP_NOACTIVATE|SWP_SHOWWINDOW|SWP_NOSIZE|SWP_NOMOVE*/);
            badgeKind = kind; badgeTitle = title; badgeAction = action; badgeElapsed = elapsed; badgeHint = hint;
        }
        else if (badgeFadeInStart != 0)
        {
            var alpha = OverlayGeometry.FadeInAlpha(BadgeAlpha, now - badgeFadeInStart, BadgeFadeInMs);
            BadgeRenderer.SetAlpha(badge, alpha);
            if (alpha == BadgeAlpha) badgeFadeInStart = 0;
        }
    }

    // taskkill without /f sends WM_CLOSE to these top-level windows. Destroying them alone would leave WinOp serving with no ring or badge,
    // so a close request from outside ends the whole process instead: the safety display never disappears while WinOp runs
    static bool CloseRequested(uint msg)
    {
        if (msg != 0x0010 /*WM_CLOSE*/) return false;
        log("overlay WM_CLOSE: exiting");
        Environment.Exit(0);
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static nint RingProc(nint h, uint msg, nuint w, nint l) => CloseRequested(msg) ? 0 : DefWindowProc(h, msg, w, l);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static nint BadgeProc(nint h, uint msg, nuint w, nint l) => CloseRequested(msg) ? 0 : DefWindowProc(h, msg, w, l);

    // Windows 11 corner radius from the window's own settings (OverlayGeometry.CornerRadius)
    static int CornerRadius(nint h) =>
        OverlayGeometry.CornerRadius(Environment.OSVersion.Version.Build, IsZoomed(h),
            DwmGetWindowAttribute(h, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, out var v, 4) == 0 ? v : 0, GetDpiForWindow(h));

    // Fade the shown ring out over FadeMs (Tick runs every 20 ms meanwhile), then hide it. It stays click-through and inactive: only its opacity changes
    static void FadeOut()
    {
        if (shown == default) return;
        var now = Environment.TickCount64;
        if (fadeStart == 0) fadeStart = now;
        var a = OverlayGeometry.FadeAlpha(RingAlpha, now - fadeStart, FadeMs);
        if (a == 0) Hide();
        else SetLayeredWindowAttributes(rings[shown.Item2], 0, a, 2);
    }

    static void Hide()
    {
        if (shown == default) return;
        foreach (var h in rings) ShowWindow(h, 0 /*SW_HIDE*/);
        if (fadeStart != 0) { SetLayeredWindowAttributes(rings[shown.Item2], 0, RingAlpha, 2); fadeStart = 0; }
        shown = default;
    }
}
