using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WinOp.Core;

namespace WinOp.Services.Platform.Uia;

// Turns UIA's RawViewWalker into an ITreeNav. If COM fails (element gone, etc.), treat it as "none" (if the parent cannot be obtained, the parent mismatches and it is rejected)
sealed class UiaNav(IUIAutomation uia) : ITreeNav<IUIAutomationElement>
{
    readonly IUIAutomationTreeWalker w = uia.get_RawViewWalker();
    static T? Try<T>(Func<T> f, T? fallback = default) { try { return f(); } catch (COMException) { return fallback; } }
    public IUIAutomationElement? FirstChild(IUIAutomationElement n) => Try(() => w.GetFirstChildElement(n));
    public IUIAutomationElement? NextSibling(IUIAutomationElement n) => Try(() => w.GetNextSiblingElement(n));
    public IUIAutomationElement? Parent(IUIAutomationElement n) => Try(() => w.GetParentElement(n));
    public bool Same(IUIAutomationElement a, IUIAutomationElement b) => Try(() => uia.CompareElements(a, b) != 0);
    public int ProcessId(IUIAutomationElement n) => Try(n.get_CurrentProcessId, -1);
    public nint WindowHandle(IUIAutomationElement n) => Try(n.get_CurrentNativeWindowHandle);

    // Per-element values. Unreadable items become empty / false (Value is the ValuePattern of Edit / ComboBox / Document, else the TextPattern of Edit / Document. Passwords are not read)
    public ElementInfo Read(IUIAutomationElement e, int depth)
    {
        var ct = Try(e.get_CurrentControlType, -1);
        var pw = Try(e.get_CurrentIsPassword, 1) != 0; // unreadable counts as a password, so its value is not read
        string? value = null;
        if (!pw && ct is SnapshotFormat.Edit or SnapshotFormat.ComboBox or SnapshotFormat.Document) value = Try(() => ReadValue(e));
        if (!pw && value == null && ct is SnapshotFormat.Edit or SnapshotFormat.Document) value = Try(() => ReadText(e)); // things without a ValuePattern, such as RichEdit
        var r = Try(e.get_CurrentBoundingRectangle);
        return new(depth, ct, Try(e.get_CurrentName) ?? "", value, pw, r.L, r.T, r.R - r.L, r.B - r.T,
            Try(e.get_CurrentIsEnabled, 1) != 0, Try(e.get_CurrentIsOffscreen) != 0, Try(e.get_CurrentHasKeyboardFocus) != 0,
            Try(e.get_CurrentAutomationId) ?? "", Try(e.get_CurrentClassName) ?? "", (long)Try(e.get_CurrentNativeWindowHandle));
    }

    internal static string? ReadText(IUIAutomationElement e, int maxLength = SnapshotFormat.MaxText + 1)
    {
        var p = e.GetCurrentPattern(10014 /*UIA_TextPatternId*/);
        if (p == 0) return null;
        try { return ((IUIAutomationTextPattern)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(p, CreateObjectFlags.None)).get_DocumentRange().GetText(maxLength); }
        finally { Marshal.Release(p); }
    }

    internal static string? ReadValue(IUIAutomationElement e)
    {
        var p = e.GetCurrentPattern(10002 /*UIA_ValuePatternId*/);
        if (p == 0) return null;
        try { return ((IUIAutomationValuePattern)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(p, CreateObjectFlags.None)).get_CurrentValue(); }
        finally { Marshal.Release(p); }
    }
}
