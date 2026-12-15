using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WinOp.Core;
using WinOp.Core.Contract;

namespace WinOp.Services.Platform.Uia;

// Operations that use a ref (click coordinates, invoke, set_value, type_text read-back). All run on the UIA thread.
// A call that never returns (e.g. Invoke leaves a modal dialog open) times out in UiaThread's wait, and that thread and all refs are discarded.
// paused / showRing are the service's seams, read at call time
sealed class UiaElements(UiaThread uia, Func<bool> paused, Action<nint> showRing, Action<string> log)
{
    const int PatternInvoke = 10000, PatternValue = 10002;
    const int ElementNotEnabled = unchecked((int)0x80040200), ElementNotAvailable = unchecked((int)0x80040201), UiaETimeout = unchecked((int)0x80131505);

    static WinOpException Stale(string why) => new(ErrorCode.StaleElement, why);
    static WinOpException TimedOut() => new(ErrorCode.Timeout, "UIA call timed out (the target did not answer)"); // as UiaThread reports UIA_E_TIMEOUT

    // ref -> (hwnd, element). stale_element if it is not in that hwnd's latest snapshot
    static (nint Hwnd, IUIAutomationElement Element) Find(RefStore<IUIAutomationElement> refs, string @ref) =>
        refs.TryGet(@ref, out var h, out var e) ? (h, e) : throw Stale("ref is not in the latest snapshot of its window, or has expired");

    // Preamble of invoke / set_value: window existence, privilege, hang, stop key. No input is sent, so neither foregrounding nor cursor movement is needed (user_active is not checked either)
    void Check(nint hwnd)
    {
        var pid = Windows.PidOf(hwnd);
        if (pid == 0) throw new WinOpException(ErrorCode.WindowNotFound, "the window of this ref no longer exists");
        if (!Privilege.Target(pid).FullAccess) throw new WinOpException(ErrorCode.BlockedByPrivilege, "target window needs higher privilege than this server");
        if (Windows.IsHung(hwnd)) throw new WinOpException(ErrorCode.HungWindow, "the window is not responding");
        if (paused()) throw WinOpService.PausedByUser();
        showRing(Windows.Root(hwnd));
    }

    // Turn COM failures (element gone, invalid, etc.) into tool errors
    static T Guarded<T>(Func<T> f)
    {
        try { return f(); }
        catch (COMException e) when (e.HResult == ElementNotAvailable) { throw Stale("the element no longer exists"); }
        catch (COMException e) when (e.HResult == ElementNotEnabled) { throw new WinOpException(ErrorCode.NotSupported, "the element is disabled"); }
        catch (COMException e) when (e.HResult == unchecked((int)0x80070005)) { throw new WinOpException(ErrorCode.NotSupported, "access denied (e.g. the value is read-only)"); }
        // Any other failure is the app's provider refusing the operation (Flutter's text field fails ValuePattern.SetValue)
        // UIA_E_TIMEOUT passes on: UiaThread turns it into timeout (a modal dialog opened by invoke blocks the call)
        catch (COMException e) when (e.HResult != UiaETimeout) { throw new WinOpException(ErrorCode.NotSupported, $"the app refused the operation (0x{e.HResult:X8})"); }
    }

    static T Pattern<T>(IUIAutomationElement e, int id, string name) where T : class
    {
        var p = e.GetCurrentPattern(id);
        if (p == 0) throw new WinOpException(ErrorCode.NotSupported, $"the element does not support {name}");
        try { return (T)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(p, CreateObjectFlags.None); }
        finally { Marshal.Release(p); }
    }

    // The window of a ref, without touching the element (a minimized UWP app drops its elements until it is restored)
    public nint WindowOf(string @ref) => uia.Run((_, refs) => Find(refs, @ref).Hwnd, uia.Wait);

    // click(ref): (hwnd, center of the current BoundingRectangle). stale_element if unreadable or the area is empty
    public (nint Hwnd, int X, int Y) Center(string @ref) =>
        uia.Run((_, refs) =>
        {
            var (h, e) = Find(refs, @ref);
            var r = Guarded(e.get_CurrentBoundingRectangle);
            if (r.R <= r.L || r.B <= r.T) throw Stale("the element has no on-screen rectangle");
            // An element scrolled out of view keeps a rectangle, and its center may be another part of the same window. Re-read for a
            // moment: a window just restored from minimized may still report its elements off screen
            for (var i = 0; Guarded(e.get_CurrentIsOffscreen) != 0; i++)
            {
                if (i == 3) throw new WinOpException(ErrorCode.NotSupported, "the element is off screen (scrolled out of view or hidden): scroll it into view and take a new snapshot");
                Thread.Sleep(100);
                r = Guarded(e.get_CurrentBoundingRectangle);
            }
            return (h, (r.L + r.R) / 2, (r.T + r.B) / 2);
        }, uia.Wait);

    public void Invoke(string @ref) =>
        uia.Run((_, refs) =>
        {
            var (h, e) = Find(refs, @ref);
            Check(h);
            Guarded(() =>
            {
                var p = Pattern<IUIAutomationInvokePattern>(e, PatternInvoke, "InvokePattern");
                if (!Windows.ClickPushButton(e.get_CurrentNativeWindowHandle())) p.Invoke();
                return 0;
            });
            return 0;
        }, uia.Wait);

    // type_text read-back. Short waits: a slow answer only makes the result "unknown", it must not hold the input gate for 10 s, nor discard the thread and all refs
    static readonly TimeSpan ReadWait = TimeSpan.FromSeconds(2);

    // The focused element if it belongs to the top-level window root and is not a password field; otherwise null.
    // Walks ancestors to the nearest element with a window handle and checks Windows.Root(h) == root, which handles both
    // multi-window single-process apps and cross-process embedded views (such as WebView2's msedgewebview2.exe).
    public IUIAutomationElement? Focused(nint root) =>
        uia.Run((u, _) =>
        {
            if (Windows.PidOf(root) == 0) return null;
            if (u.GetFocusedElement() is not { } e) return null; // no focused element
            if (e.get_CurrentIsPassword() != 0) return null;
            var nav = new UiaNav(u);
            for (var (n, i) = (e, 0); n != null && i < 64; n = nav.Parent(n), i++) // bounded: a broken provider may loop
                if (nav.WindowHandle(n) is not 0 and var h) return Windows.Root(h) == root ? e : null;
            return null;
        }, ReadWait, keep: true);

    // Value (ValuePattern), else the document text (TextPattern). null if neither, or if longer than ReadBack.MaxChars
    public string? Text(IUIAutomationElement e) =>
        uia.Run((_, _) => (ValueOrNull(e) ?? UiaNav.ReadText(e, ReadBack.MaxChars + 1)) is { Length: <= ReadBack.MaxChars } v ? v : null, ReadWait, keep: true);

    // A ValuePattern that fails to answer falls back to the TextPattern, as a missing one does (UIA_E_TIMEOUT still ends the read)
    static string? ValueOrNull(IUIAutomationElement e)
    {
        try { return UiaNav.ReadValue(e); }
        catch (COMException x) when (x.HResult != UiaETimeout) { return null; }
    }

    // Read back and return the value after setting. Password fields are not read back (null)
    public string? SetValue(string @ref, string text) =>
        uia.Run((_, refs) =>
        {
            var (h, e) = Find(refs, @ref);
            Check(h);
            return Guarded(() =>
            {
                var p = Pattern<IUIAutomationValuePattern>(e, PatternValue, "ValuePattern");
                // Qt raises its UIA events inside SetValue, and the first set of a session took 2.7-3.1 s on CI,
                // past TransactionTimeout, with the value already set. A timed-out set counts only when the value reads back as set
                var timedOut = false;
                try { p.SetValue(text); }
                catch (COMException x) when (x.HResult == UiaETimeout) { timedOut = true; }
                if (e.get_CurrentIsPassword() != 0) { if (timedOut) throw TimedOut(); return null; } // a password cannot be read back to confirm it
                // Chromium (Electron, WebView2) updates the value it reports a little later: an immediate read gave the old one.
                // shortcut: re-read for up to 1 s while it differs; a field that changes the text (e.g. a max length) costs that second
                var v = p.get_CurrentValue();
                for (var sw = System.Diagnostics.Stopwatch.StartNew(); v != text && sw.ElapsedMilliseconds < 1000; v = p.get_CurrentValue()) Thread.Sleep(50);
                if (timedOut && v != text) throw TimedOut();
                if (timedOut) log("set_value: SetValue timed out but the value reads back as set");
                return v;
            });
        }, uia.Wait);
}
