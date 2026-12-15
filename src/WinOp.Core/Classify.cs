namespace WinOp.Core;

// Decisions on names and numbers read from Win32
public static class Classify
{
    public enum Win32Kind { None, Tree, Combo, List }

    // Mandatory label RID -> name
    public static string IntegrityName(uint rid) => rid switch { < 0x2000 => "low", < 0x3000 => "medium", < 0x4000 => "high", _ => "system" };

    // Read (UIA): only a target not higher than us. uiAccess does not lift this: Medium+uiAccess read 0 elements of a High window (seen on CI).
    // Input: also with uiAccess, which crosses UIPI. unknown (unreadable target) allows neither, to be safe
    public static (bool Read, bool Input) Access(string selfIntegrity, bool selfUiAccess, string targetIntegrity)
    {
        var read = targetIntegrity != "unknown" && Rank(targetIntegrity) <= Rank(selfIntegrity);
        return (read, read || targetIntegrity != "unknown" && selfUiAccess);
    }

    static int Rank(string n) => n switch { "low" => 0, "medium" => 1, "high" => 2, _ => 3 };

    // Classes the Win32 supplement of snapshot reads. WinForms class names (WindowsForms10.COMBOBOX....) are matched by whether they contain the base name
    public static Win32Kind Win32(string cls) =>
        cls == "SysTreeView32" || Wf(cls, "SysTreeView32") ? Win32Kind.Tree
        : cls == "ComboBox" || Wf(cls, "COMBOBOX") ? Win32Kind.Combo
        : cls == "ListBox" || Wf(cls, "LISTBOX") ? Win32Kind.List
        : Win32Kind.None;

    static bool Wf(string cls, string b) => cls.StartsWith("WindowsForms10.", StringComparison.Ordinal) && cls.Contains(b, StringComparison.OrdinalIgnoreCase);

    // A Win32 BUTTON whose click only notifies its parent (push, default push, owner-draw, split, command link). Check boxes and radio buttons change their own state, so they are not
    public static bool IsPushButton(string cls, long style) => cls == "Button" && (style & 0xF) is 0 or 1 or (>= 0xB and <= 0xF);

    // Chromium enables accessibility on first UIA access and the element count grows late (seen on real hardware)
    // A drop-down, menu or popup of the app itself (WS_POPUP without a caption, e.g. ComboLBox, a WPF Popup, a ToolStripDropDown): not "another window on top"
    public static bool IsPopupStyle(long style) => (style & 0x80000000) != 0 && (style & 0x00C00000) != 0x00C00000;

    public static bool IsChromium(string cls) => cls.StartsWith("Chrome_", StringComparison.Ordinal);
}
