using System.Runtime.InteropServices;
using WinOp.Core;

namespace WinOp.Services.Platform;

// Low-level keyboard and mouse hooks on their own thread: the time of the last physical input (neither injected nor marked)
// and the stop key. The callbacks only write values (a slow callback makes the OS remove the hook); the log line and the ring's flash on a toggle
// are done by the overlay thread when it sees the change.
// The values are static because the callbacks are; one WinOpService (and so one InputHooks) per process
sealed unsafe partial class InputHooks : IUserSignal
{
    [StructLayout(LayoutKind.Sequential)] struct KbdLl { public uint Vk, Scan, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct MsLl { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public nint Hwnd; public uint Message; public nuint W; public nint L; public uint Time; public int X, Y; }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW")] private static partial nint SetWindowsHookEx(int id, delegate* unmanaged[Stdcall]<int, nuint, nint, nint> proc, nint mod, uint tid);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] private static partial nint CallNextHookEx(nint hook, int code, nuint w, nint l);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")] private static partial int GetMessage(out Msg m, nint hwnd, uint min, uint max);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandle(string? name);
    [LibraryImport("user32.dll")] private static partial short GetAsyncKeyState(int vk);

    static long last;  // Environment.TickCount64. 0 = none yet
    static bool held;  // the stop key's Backspace is down (PauseHotkey.Step)
    static volatile bool installed;
    static int paused; // 1 = paused. Toggled by Ctrl+Alt+Shift+Backspace (physical input); not saved, so a restart resumes

    public InputHooks(Action<string> log)
    {
        using var ready = new ManualResetEventSlim();
        new Thread(() =>
        {
            var mod = GetModuleHandle(null);
            var hk = SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, &Keyboard, mod, 0);
            var hm = SetWindowsHookEx(14 /*WH_MOUSE_LL*/, &Mouse, mod, 0);
            installed = hk != 0 && hm != 0;
            if (!installed)
            {
                if (hk != 0) UnhookWindowsHookEx(hk);
                if (hm != 0) UnhookWindowsHookEx(hm);
                log($"hook install failed kbd={hk != 0} mouse={hm != 0}");
            }
            ready.Set();
            if (!installed) return;
            while (GetMessage(out _, 0, 0, 0) > 0) { } // the low-level hook is called from this thread's message loop
        }) { IsBackground = true, Name = "InputHooks" }.Start();
        ready.Wait(); // ensure HooksInstalled is populated before any early tool call runs
    }

    // Whether the user has stopped the AI's operation with the stop key. While stopped, operations that change state refuse with paused_by_user
    public bool Paused => Volatile.Read(ref paused) != 0;

    // Without both hooks neither physical input nor the stop key is seen, so input operations are refused (Guard)
    public bool HooksInstalled => installed;

    // null if there has been no physical input since startup
    public long? SinceLastPhysicalInputMs { get { var t = Volatile.Read(ref last); return t == 0 ? null : Environment.TickCount64 - t; } }

    static bool Down(int vk) => GetAsyncKeyState(vk) < 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static nint Keyboard(int code, nuint w, nint l)
    {
        if (code >= 0)
        {
            var k = (KbdLl*)l;
            if ((k->Flags & 0x10 /*LLKHF_INJECTED*/) == 0 && k->Extra != Limits.Marker)
            {
                Volatile.Write(ref last, Environment.TickCount64);
                // Stop key: toggled once per Ctrl+Alt+Shift+Backspace press, and not passed to the app (so Backspace does not delete characters).
                // The next hooks still get it, so every running WinOp toggles together; returning 1 keeps it from the app
                var (toggle, swallow) = k->Vk == 0x08 ? PauseHotkey.Step(w, k->Vk, Down(0x11), Down(0x12), Down(0x10), ref held) : (false, false);
                if (toggle) Volatile.Write(ref paused, 1 - paused); // only the hook thread writes
                if (swallow) { CallNextHookEx(0, code, w, l); return 1; }
            }
        }
        return CallNextHookEx(0, code, w, l);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static nint Mouse(int code, nuint w, nint l)
    {
        if (code >= 0) { var m = (MsLl*)l; if ((m->Flags & 0x1 /*LLMHF_INJECTED*/) == 0 && m->Extra != Limits.Marker) Volatile.Write(ref last, Environment.TickCount64); }
        return CallNextHookEx(0, code, w, l);
    }
}
