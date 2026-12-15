using System.Runtime.InteropServices;
using WinOp.Core;
using WinOp.Core.Contract;

namespace WinOp.Services.Platform;

// Common preamble of the input operations (focus_window / click / scroll / drag / type_text / press_keys) and the per-step stop check
static partial class Guard
{
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint h, int cmd);

    // Even if given a child window (e.g. an Edit that a snapshot ref points to), foreground and overlap are compared by top-level window, so return the top-level one
    public static nint BeforeInput(nint hwnd, IUserSignal signal, Action<nint> showRing)
    {
        Desktop.Require();
        var pid = Windows.PidOf(hwnd);
        if (pid == 0) throw new WinOpException(ErrorCode.WindowNotFound, $"no window with hwnd={hwnd}");
        hwnd = Windows.Root(hwnd);
        var rootPid = hwnd == 0 ? 0 : Windows.PidOf(hwnd);
        if (rootPid == 0) throw new WinOpException(ErrorCode.WindowNotFound, "target window no longer exists");
        if (!Privilege.Target(rootPid).Input || (rootPid != pid && !Privilege.Target(pid).Input))
            throw new WinOpException(ErrorCode.BlockedByPrivilege, "target window needs higher privilege than this server");
        if (!signal.HooksInstalled) throw new WinOpException(ErrorCode.InputBlocked, "the input hooks are not installed, so physical input and the stop key cannot be watched; restart WinOp");
        if (signal.Paused) throw WinOpService.PausedByUser();
        if (Active(signal)) throw new WinOpException(ErrorCode.UserActive, $"physical input within the last {Limits.UserActiveMs} ms");
        if (!BringToForeground(hwnd))
        {
            // The integrity of what kept the foreground (no title): a higher one drops our foreground-lock nudge through UIPI
            var fg = GetForegroundWindow();
            // The window's own (modal) dialog took the foreground: say so, the dialog is what to operate
            if (fg != 0 && fg != hwnd && Windows.RootOwner(fg) == hwnd)
                throw new WinOpException(ErrorCode.ForegroundDenied, $"a dialog of this window is in front (hwnd={fg}): operate on the dialog (list_windows) or close it first");
            var holder = fg == 0 ? "none" : Privilege.Target(Windows.PidOf(fg)).Integrity;
            throw new WinOpException(ErrorCode.ForegroundDenied, $"SetForegroundWindow did not make the window foreground (the foreground window's integrity: {holder})");
        }
        showRing(hwnd);
        return hwnd;
    }

    // Checked before every step (chunk, notch, drag move)
    public static StopReason? Stop(IUserSignal signal) => signal.Paused ? StopReason.PausedByUser : Active(signal) ? StopReason.UserActive : null;

    static bool Active(IUserSignal signal) => signal.SinceLastPhysicalInputMs is { } ms && ms < Limits.UserActiveMs;

    // A minimized window is restored first, before any input
    static bool BringToForeground(nint h)
    {
        if (Windows.IsIconic(h)) Windows.Restore(h);
        // Its own open popup in front is fine: making h foreground would close it
        else if (GetForegroundWindow() is var fg && (fg == h || Windows.IsOwnPopup(fg, h))) return true;
        // Foreground-lock workaround: send one marked key release of the unassigned VK 0x88. It worked on real hardware
        InputSender.Nudge(0x88);
        SetForegroundWindow(h);
        Thread.Sleep(300);
        return GetForegroundWindow() == h && !Windows.IsIconic(h);
    }
}
