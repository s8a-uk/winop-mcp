using System.Runtime.InteropServices;

namespace WinOp.Services.Platform;

// The focused window of the target thread, and closing/restoring its IME around type_text / press_keys
static unsafe partial class Ime
{
    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo { public uint Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int L, T, R, B; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetGUIThreadInfo(uint tid, ref GuiThreadInfo info);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint h, out uint pid);
    [LibraryImport("imm32.dll")] private static partial nint ImmGetDefaultIMEWnd(nint h);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] private static partial nint SendMessageTimeout(nint h, uint msg, nuint w, nint l, uint flags, uint timeoutMs, out nuint result);

    public static nint FocusOf(nint top)
    {
        var gti = new GuiThreadInfo { Size = (uint)sizeof(GuiThreadInfo) };
        if (GetGUIThreadInfo(GetWindowThreadProcessId(top, out _), ref gti) && gti.Focus != 0) return gti.Focus;
        // The focus is in a child window of another thread or process (WebView2's msedgewebview2.exe, UWP's CoreWindow): ask the
        // foreground thread (the target was just made foreground), and take its focus only when it is inside the target
        gti = new GuiThreadInfo { Size = (uint)sizeof(GuiThreadInfo) };
        return GetGUIThreadInfo(0, ref gti) && gti.Focus != 0 && Windows.Root(gti.Focus) == Windows.Root(top) ? gti.Focus : top;
    }

    const uint WM_IME_CONTROL = 0x283, IMC_GETOPENSTATUS = 5, IMC_SETOPENSTATUS = 6, SMTO_ABORTIFHUNG = 2;

    // The IME of the focused child window of the target thread. If open, close it and restore it on Dispose.
    // If there is text being composed, it is committed on closing (cannot be known beforehand)
    public sealed class Scope : IDisposable
    {
        readonly nint ime;
        public bool WasOpen { get; }
        public bool Restored { get; private set; }

        public Scope(nint top)
        {
            ime = ImmGetDefaultIMEWnd(FocusOf(top));
            WasOpen = ime != 0 && Control(IMC_GETOPENSTATUS, 0) is { } o && o != 0;
            if (WasOpen) { Control(IMC_SETOPENSTATUS, 0); Thread.Sleep(50); }
            Restored = !WasOpen;
        }

        nuint? Control(uint cmd, nint arg) => SendMessageTimeout(ime, WM_IME_CONTROL, cmd, arg, SMTO_ABORTIFHUNG, 1000, out var r) != 0 ? r : null;

        public void Dispose()
        {
            if (!WasOpen) return;
            Control(IMC_SETOPENSTATUS, 1);
            Restored = Control(IMC_GETOPENSTATUS, 0) is { } o && o != 0;
        }
    }
}
