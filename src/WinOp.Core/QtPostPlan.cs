namespace WinOp.Core;

// Qt windows garble VK_PACKET text: no WM_KEYUP(VK_PACKET) reaches them for non-ASCII, so Qt's KeyRecorder takes the next VK_PACKET as an auto-repeat
// of the previous character (seen with Spy++). For them, characters are posted as WM_CHAR to the focused window instead; Enter and Tab stay real keys.
// A surrogate pair is the exception: Qt drops it from WM_CHAR and WM_IME_CHAR (and takes nothing from WM_UNICHAR), but takes it from SendInput,
// also several in a row and between posted characters (real hardware, Qt 6 widgets and Qt Quick test targets)
public static class QtPostPlan
{
    public abstract record Step
    {
        public sealed record Keys(IReadOnlyList<KeyEvent> Events) : Step;   // SendInput in order
        public sealed record Wait50 : Step;                                 // let the real keys be processed before the next posted character
        public sealed record PostChar(char C) : Step;                       // SendMessageTimeout(WM_CHAR)
    }

    public static bool IsQt(string className) => className.StartsWith("Qt", StringComparison.Ordinal) && className.Contains("QWindow", StringComparison.Ordinal);

    // Unicode key-downs become posted characters (key-ups dropped); other keys go through SendInput in order.
    // Posted messages are retrieved before input messages, so real keys sent so far go first, then a wait.
    // shortcut: a fixed 50 ms wait, not a confirmation; a busy target can still see the next character before Enter/Tab. Upgrade if reordering is seen
    public static List<Step> Split(IReadOnlyList<KeyEvent> events)
    {
        var res = new List<Step>();
        var keys = new List<KeyEvent>();
        foreach (var e in events)
        {
            if (!e.Unicode || char.IsSurrogate((char)e.Scan))
            {
                // Qt Quick still hands sent characters on after this returns, so let them through before a real key (real hardware)
                if (keys.Count == 0 && res.Count > 0 && res[^1] is Step.PostChar) res.Add(new Step.Wait50());
                keys.Add(e); continue;
            }
            if (keys.Count > 0) { res.Add(new Step.Keys(keys)); keys = []; res.Add(new Step.Wait50()); }
            if (!e.Up) res.Add(new Step.PostChar((char)e.Scan));
        }
        if (keys.Count > 0) res.Add(new Step.Keys(keys));
        return res;
    }
}
