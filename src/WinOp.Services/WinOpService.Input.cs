using WinOp.Core;
using WinOp.Core.Contract;
using WinOp.Services.Platform;

namespace WinOp.Services;

// Input operations (focus_window / click / scroll / drag / type_text / press_keys)
public sealed partial class WinOpService
{
    // click / scroll / drag / type_text / press_keys run one at a time (so IME open/close and modifier keys do not mix). focus_window does not take it
    readonly SemaphoreSlim inputGate = new(1);

    partial void InitInput()
    {
        IUserSignal hooks = new InputHooks(Options.Log);
        Signal = Options.UserSignalFilter?.Invoke(hooks) ?? hooks;
        Overlay.Start(() => Signal.Paused, Options.Log, UiLanguage.Japanese);
        ShowRing = Overlay.Show;
        Called = Overlay.Called;
    }

    nint BeforeInput(nint hwnd) => Guard.BeforeInput(hwnd, Signal, ShowRing);

    (nint Hwnd, Func<(int X, int Y)> At) Point(PointTarget at, string what = "") => PointResolver.Resolve(at, Elements, Captures, what);

    public void FocusWindow(nint hwnd)
    {
        Called("focus_window");
        BeforeInput(hwnd);
    }

    public ClickResult Click(PointTarget at, MouseButton button = MouseButton.Left, int count = 1)
    {
        Called("click");
        if (count is < Limits.CountMin or > Limits.CountMax) throw new WinOpException(ErrorCode.NotSupported, "count must be 1 or 2");
        Desktop.Require();
        var p = Point(at);
        inputGate.Wait();
        try
        {
            BeforeInput(p.Hwnd); // restores a minimized window, so the point is computed after it
            var (x, y) = PointResolver.Visible(p);
            InputSender.Click(x, y, button, count);
            InputSender.Drain(0);
            return new(new(x, y));
        }
        finally { inputGate.Release(); }
    }

    public ScrollResult Scroll(PointTarget at, ScrollDirection direction = ScrollDirection.Down, int amount = 3)
    {
        Called("scroll");
        if (amount is < Limits.AmountMin or > Limits.AmountMax) throw new WinOpException(ErrorCode.NotSupported, "amount must be 1-50");
        Desktop.Require();
        var p = Point(at);
        inputGate.Wait();
        try
        {
            var hwnd = BeforeInput(p.Hwnd);
            var (x, y) = PointResolver.Visible(p);
            InputSender.MoveTo(x, y);
            Thread.Sleep(30);
            int done = 0; StopReason? stopped = null;
            for (; done < amount; done++)
            {
                if ((stopped = Guard.Stop(Signal)) != null) break;
                ShowRing(hwnd);
                InputSender.Wheel(direction is ScrollDirection.Left or ScrollDirection.Right, direction is ScrollDirection.Up or ScrollDirection.Right ? 1 : -1);
                Thread.Sleep(40); // some apps merge or drop notches that arrive together
            }
            InputSender.Drain(0);
            return new(new(x, y), done, amount, stopped);
        }
        finally { inputGate.Release(); }
    }

    public DragResult Drag(PointTarget from, PointTarget to, MouseButton button = MouseButton.Left)
    {
        Called("drag");
        if (button is not (MouseButton.Left or MouseButton.Right)) throw new WinOpException(ErrorCode.NotSupported, "button must be left or right");
        Desktop.Require();
        var start = Point(from);
        var end = Point(to, "to_");
        inputGate.Wait();
        try
        {
            var hwnd = BeforeInput(start.Hwnd);
            if (end.Hwnd != start.Hwnd)
            {
                var endRoot = Platform.Windows.Root(end.Hwnd);
                var endPid = endRoot == 0 ? 0 : Platform.Windows.PidOf(endRoot);
                if (endPid == 0) throw new WinOpException(ErrorCode.WindowNotFound, $"no window with hwnd={end.Hwnd}");
                if (!Privilege.Target(endPid).Input) throw new WinOpException(ErrorCode.BlockedByPrivilege, "destination window needs higher privilege than this server");
            }
            var (x1, y1) = PointResolver.Visible(start);
            var (x2, y2) = PointResolver.Visible(end);
            var steps = InputMath.DragSteps(x1, y1, x2, y2);
            StopReason? stopped = null; bool down = false, ok = false;
            try
            {
                InputSender.MoveTo(x1, y1);
                Thread.Sleep(30);
                InputSender.Button(button, true); down = true;
                Thread.Sleep(80);
                for (var i = 1; i <= steps; i++)
                {
                    if ((stopped = Guard.Stop(Signal)) != null) break;
                    ShowRing(hwnd);
                    var (x, y) = InputMath.DragPoint(x1, y1, x2, y2, i, steps);
                    InputSender.MoveTo(x, y);
                    Thread.Sleep(15);
                }
                if (stopped == null) { Thread.Sleep(80); ok = true; } // let the target react (highlight, drop effect) before releasing
            }
            finally
            {
                if (down)
                {
                    // On a stop or an error, go back to the start before releasing so nothing is dropped halfway
                    if (!ok) try { InputSender.MoveTo(x1, y1); Thread.Sleep(30); } catch (WinOpException) { }
                    InputSender.Button(button, false);
                }
            }
            InputSender.Drain(0);
            return new(new(x1, y1), new(x2, y2), stopped == null, stopped);
        }
        finally { inputGate.Release(); }
    }

    // cancel: the MCP request's token. When the client cancels or goes away, the rest is not typed (checked before each chunk)
    public TypeResult TypeText(nint hwnd, string text, CancellationToken cancel = default)
    {
        Called("type_text");
        var steps = TextPlan.Chunks(text).Select(c => (c.Chars, (IReadOnlyList<KeyEvent>)c.Events, (IReadOnlyList<KeyEvent>?)null)).ToList();
        var r = Typing(hwnd, steps, typed: text, cancel);
        return new(r.Sent, text.Length, r.WasOpen, r.Restored, r.Stopped, r.Landed);
    }

    public KeysResult PressKeys(nint hwnd, string keys, CancellationToken cancel = default)
    {
        Called("press_keys");
        var combos = KeySpec.Parse(keys);
        var r = Typing(hwnd, combos.Select(c => (1, (IReadOnlyList<KeyEvent>)[.. c.Down, .. c.Up], (IReadOnlyList<KeyEvent>?)c.Up)).ToList(), typed: null, cancel);
        return new(r.Sent, combos.Count, r.WasOpen, r.Restored, r.Stopped);
    }

    // Common: gate -> Guard -> (type_text: Qt target, focused field and its text) -> close the IME -> one unit at a time (foreground, pause, physical input) ->
    // drain and restore the IME in finally -> (type_text) read back. typed != null only for type_text.
    // type_text with a readable field waits after each chunk until the field shows what was sent so far, so SendInput does not run ahead of the target
    // (a stop then leaves nothing in flight) and no fixed drain is needed. If a chunk does not show within PaceMs it falls back to sending ahead and the fixed drain
    (int Sent, bool WasOpen, bool Restored, StopReason? Stopped, bool? Landed) Typing(nint hwnd, List<(int Count, IReadOnlyList<KeyEvent> Events, IReadOnlyList<KeyEvent>? Release)> steps, string? typed, CancellationToken cancel)
    {
        inputGate.Wait();
        try
        {
            hwnd = BeforeInput(hwnd);
            // Qt: the focused window is read at each posted character, so a Tab sent as a real key moves the following characters to the new field
            Func<nint>? post = typed != null && QtPostPlan.IsQt(Platform.Windows.Class(hwnd)) ? () => Ime.FocusOf(hwnd) : null;
            var field = typed == null ? null : TryRead(() => Elements.Focused(hwnd));
            var before = field == null ? null : TryRead(() => Elements.Text(field));
            var paced = before != null;
            // false (stop pacing) at once when the field is unreadable, or the part has a Tab (the focus may have moved away for good).
            // A newline is waited for like any text: the first read comes before the target handled the keys, so an early "cannot
            // tell" turned pacing off for every multi-line text. A single-line field that takes Enter as submit costs PaceMs once
            bool Shows(string part)
            {
                for (var sw = System.Diagnostics.Stopwatch.StartNew(); sw.ElapsedMilliseconds < PaceMs; Thread.Sleep(15))
                {
                    if (TryRead(() => Elements.Text(field!)) is not { } now) return false;
                    if (ReadBack.Landed(part, before, now) == true) return true;
                    if (part.Contains('\t')) return false;
                }
                return false;
            }
            int sent = 0; StopReason? stopped = null; bool wasOpen, restored;
            var ime = new Ime.Scope(hwnd);
            try
            {
                for (var i = 0; i < steps.Count; i++)
                {
                    if (cancel.IsCancellationRequested) { stopped = StopReason.Cancelled; break; }
                    if (!Platform.Windows.IsForeground(hwnd)) { stopped = StopReason.ForegroundChanged; break; }
                    if ((stopped = Guard.Stop(Signal)) != null) break;
                    ShowRing(hwnd);
                    try { InputSender.Send(steps[i].Events, post); }
                    catch { if (steps[i].Release is { } rel) try { InputSender.Send(rel); } catch (WinOpException) { } throw; } // release modifier keys even if sending did not complete
                    sent += steps[i].Count;
                    paced = paced && Shows(typed![..sent]);
                    // A Tab moves the focus, and Swing and Qt Quick do that later: characters right after it went to the old field (CI and real hardware,
                    // Qt Quick needed more than 250 ms). shortcut: a fixed 500 ms per Tab in the text, not a confirmation of the move
                    if (typed != null && i + 1 < steps.Count && steps[i].Events is [.., { Vk: 0x09, Up: true }]) Thread.Sleep(500);
                }
            }
            finally { if (!paced) InputSender.Drain(sent); ime.Dispose(); wasOpen = ime.WasOpen; restored = ime.Restored; }
            bool? landed = paced && sent > 0 && sent == typed!.Length ? true : null; // nothing typed is not "landed"
            // Qt gets posted WM_CHAR and other apps may update late, so poll for up to 1 s. A failed read (e.g. the target hangs) ends it: each could take 2 s
            for (var t = 0; !paced && before != null && stopped == null && sent > 0 && t < 10; t++)
            {
                var after = TryRead(() => Elements.Text(field!));
                if (after == null || (landed = ReadBack.Landed(typed!, before, after)) == true) break;
                Thread.Sleep(100);
            }
            return (sent, wasOpen, restored, stopped, landed);
        }
        finally { inputGate.Release(); }
    }

    const int PaceMs = 1000; // longest wait for one chunk to show in the field

    // Read-back must never fail type_text after the keys were sent: any failure only makes the result unknown
    static T? TryRead<T>(Func<T?> read) where T : class { try { return read(); } catch (Exception) { return null; } }
}
