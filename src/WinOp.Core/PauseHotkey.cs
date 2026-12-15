namespace WinOp.Core;

// Stop key: Ctrl+Alt+Shift+Backspace. The caller has already excluded injected and marked input.
// One press toggles once however long it is held: key repeats and the release of that Backspace only get swallowed.
// held = that Backspace is down as the stop key; the hook keeps it between calls
public static class PauseHotkey
{
    public static (bool Toggle, bool Swallow) Step(nuint message, uint vk, bool ctrl, bool alt, bool shift, ref bool held)
    {
        if (vk != 0x08) return (false, false);
        if (message is 0x100 or 0x104 /*WM_KEYDOWN / WM_SYSKEYDOWN*/ && (held || ctrl && alt && shift)) { var toggle = !held; held = true; return (toggle, true); }
        if (message is 0x101 or 0x105 /*WM_KEYUP / WM_SYSKEYUP*/ && held) { held = false; return (false, true); }
        return (false, false);
    }
}
