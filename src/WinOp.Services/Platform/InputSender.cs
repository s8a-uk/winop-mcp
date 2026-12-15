using System.Runtime.InteropServices;
using WinOp.Core;
using WinOp.Core.Contract;

namespace WinOp.Services.Platform;

// SendInput (keys, mouse, wheel), WM_CHAR for Qt windows, and the wait after sending. Every event carries Limits.Marker
static unsafe partial class InputSender
{
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Inp { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public ushort Vk; [FieldOffset(10)] public ushort Scan; [FieldOffset(12)] public uint Flags; [FieldOffset(16)] public uint Time; [FieldOffset(24)] public nuint Extra; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Mi { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public int Dx; [FieldOffset(12)] public int Dy; [FieldOffset(16)] public int Data; [FieldOffset(20)] public uint Flags; [FieldOffset(32)] public nuint Extra; }

    [LibraryImport("user32.dll")] private static partial uint SendInput(uint n, Inp* inputs, int size);
    [LibraryImport("user32.dll")] private static partial uint SendInput(uint n, Mi* inputs, int size);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static partial uint MapVirtualKey(uint code, uint mapType);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out Point p);
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)] private static partial nint SendMessageTimeout(nint h, uint msg, nuint w, nint l, uint flags, uint timeoutMs, out nuint result);

    // SendInput returns before the target processes the input. Wait before restoring the IME and before the next tool. Without waiting, the tail was lost after the IME was opened,
    // and the order was swapped with the next press_keys (on real hardware). WaitForInputIdle was unusable (it returned 0xFFFFFFFF = failure)
    public static void Drain(int sent) => Thread.Sleep(InputMath.DrainMs(sent));

    // postChars != null (Qt): Unicode key-downs become WM_CHAR sent to the window it returns at that moment (key-ups dropped); other keys go through SendInput in order (QtPostPlan).
    // Sent, not posted: Qt took real keys (an emoji) ahead of characters posted before them (real hardware); a sent WM_CHAR has
    // reached the window before the next step starts. SMTO_ABORTIFHUNG: a hung target fails the step instead of blocking the tool
    public static void Send(IReadOnlyList<KeyEvent> events, Func<nint>? postChars)
    {
        if (postChars == null) { Send(events); return; }
        foreach (var step in QtPostPlan.Split(events))
            switch (step)
            {
                case QtPostPlan.Step.Keys k: Send(k.Events); break;
                case QtPostPlan.Step.Wait50: Thread.Sleep(50); break;
                case QtPostPlan.Step.PostChar c:
                    if (SendMessageTimeout(postChars(), 0x0102 /*WM_CHAR*/, c.C, 1, 2 /*SMTO_ABORTIFHUNG*/, 1000, out _) == 0)
                        throw new WinOpException(ErrorCode.InputBlocked, $"SendMessageTimeout(WM_CHAR) failed (0x{Marshal.GetLastPInvokeError():X8})");
                    break;
            }
    }

    public static void Send(IReadOnlyList<KeyEvent> events)
    {
        if (events.Count == 0) return;
        // On the stack only for a small batch (a chord or a 32-char chunk); anything larger on the heap, so no input can overflow the stack
        Span<Inp> a = events.Count <= 256 ? stackalloc Inp[events.Count] : new Inp[events.Count];
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            // A virtual key also carries its scan code, as a keyboard's does: Flutter tells physical keys apart by it, and with 0 for both
            // ctrl and a it missed ctrl+a (seen on CI). MAPVK_VK_TO_VSC; an unassigned key (the nudge) maps to 0
            var scan = e.Unicode ? e.Scan : (ushort)MapVirtualKey(e.Vk, 0);
            a[i] = new Inp { Type = 1, Vk = e.Vk, Scan = scan, Extra = Limits.Marker, Flags = (e.Unicode ? 0x4u : 0) | (e.Up ? 0x2u : 0) | (e.Extended ? 0x1u : 0) };
        }
        uint sent;
        fixed (Inp* pa = a) sent = SendInput((uint)events.Count, pa, sizeof(Inp));
        if (sent != events.Count) throw new WinOpException(ErrorCode.InputBlocked, $"SendInput accepted {sent}/{events.Count} events (blocked by another input hook or UIPI)");
    }

    // MOUSEEVENTF_MOVE | ABSOLUTE | VIRTUALDESK to (x, y) on the screen (physical px), normalized against the virtual screen
    static Mi Move(int x, int y)
    {
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79); // SM_X/YVIRTUALSCREEN, SM_CX/CYVIRTUALSCREEN
        if (!InputMath.InVirtualScreen(x, y, vx, vy, vw, vh)) throw new WinOpException(ErrorCode.NotSupported, "the point is outside the virtual screen");
        return M(0x1 | 0x8000 | 0x4000, InputMath.Normalize(x, vx, vw), InputMath.Normalize(y, vy, vh));
    }

    static Mi M(uint flags, int dx = 0, int dy = 0, int data = 0) => new() { Type = 0, Dx = dx, Dy = dy, Data = data, Flags = flags, Extra = Limits.Marker };

    static void SendMi(params Mi[] a)
    {
        fixed (Mi* p = a)
        {
            var n = SendInput((uint)a.Length, p, sizeof(Mi));
            if (n != a.Length) throw new WinOpException(ErrorCode.InputBlocked, $"SendInput accepted {n}/{a.Length} events (blocked by another input hook or UIPI)");
        }
    }

    static (uint Down, uint Up) Flags(MouseButton b) => b switch { MouseButton.Left => (0x2u, 0x4u), MouseButton.Right => (0x8u, 0x10u), _ => (0x20u, 0x40u) };

    // Move to (x, y) and press count times (the cursor stays there)
    public static void Click(int x, int y, MouseButton button, int count)
    {
        var (down, up) = Flags(button);
        MoveTo(x, y);
        Thread.Sleep(30); // let the move be processed first
        var clicks = new Mi[count * 2];
        for (var i = 0; i < count; i++) { clicks[2 * i] = M(down); clicks[2 * i + 1] = M(up); }
        SendMi(clicks);
    }

    // Move the real cursor to (x, y) on the screen (physical px)
    // If the cursor is there already, it first steps one pixel aside: a move to the same point sends no WM_MOUSEMOVE, and GTK ignored a click
    // that came with no motion over its new window (the cursor was left there by the previous window, real hardware)
    public static void MoveTo(int x, int y)
    {
        if (GetCursorPos(out var c) && c.X == x && c.Y == y)
            try { SendMi(Move(x - 1, y)); } catch (WinOpException) { SendMi(Move(x + 1, y)); } // x - 1 is off the screen at its left edge
        SendMi(Move(x, y));
    }

    public static void Button(MouseButton button, bool down) { var (d, u) = Flags(button); SendMi(M(down ? d : u)); }

    // One wheel notch at the cursor. Vertical: positive = up (WHEEL_DELTA 120). Horizontal: positive = right
    public static void Wheel(bool horizontal, int notches) => SendMi(M(horizontal ? 0x1000u : 0x0800u, data: notches * 120));

    // From BringToForeground: one key that does nothing, to satisfy the "process that received the last input" condition
    public static void Nudge(ushort vk)
    {
        try { Send([new(vk, 0, true, false)]); } catch (WinOpException) { /* keep trying to bring it to the foreground */ }
    }
}
