using System.Diagnostics;
using WinOp.Core;
using WinOp.Core.Contract;
using WinOp.Services.Platform;
using WinOp.Services.Platform.Uia;

namespace WinOp.Services;

// Read operations (including --selfcheck)
public sealed partial class WinOpService
{
    internal UiaThread Uia { get; private set; } = null!;
    internal UiaElements Elements { get; private set; } = null!;
    internal CaptureMap Captures { get; } = new();

    readonly HashSet<uint> chromiumTouched = [];

    partial void InitRead()
    {
        Uia = new UiaThread(TimeSpan.FromMilliseconds(Options.UiaWaitMs), Options.Log);
        Elements = new UiaElements(Uia, () => Signal.Paused, h => ShowRing(h), Options.Log);
    }

    // paused_by_user for every refused operation (input side included)
    internal static WinOpException PausedByUser() => new(ErrorCode.PausedByUser, "the user paused AI input with Ctrl+Alt+Shift+Backspace; it stays paused until they press it again. Do not retry: tell the user and wait");

    // Own token, the UIA root element and a D3D device. Starts no hook / overlay thread. The caller prints the version line first
    public static SelfCheckResult SelfCheck()
    {
        var lines = new List<string>();
        var failed = 0;
        void Step(string name, Func<string> f)
        {
            try { lines.Add($"ok   {name}: {f()}"); }
            catch (Exception e) { failed++; lines.Add($"FAIL {name}: {e.GetType().Name} {e.Message}"); }
        }
        Step("token", () => { var s = Privilege.Self(); return $"integrity={s.Integrity} uiAccess={s.UiAccess} elevation={s.ElevationType}"; });
        Step("uia root", () =>
        {
            var cls = new UiaThread(TimeSpan.FromSeconds(5), _ => { }).Run((a, _) => a.GetRootElement().get_CurrentClassName(), TimeSpan.FromSeconds(5));
            return cls == "#32769" ? $"class={cls}" : throw new InvalidOperationException($"unexpected root class {cls}");
        });
        Step("d3d device", () => { Capture.Init(); return "created"; });
        lines.Add(failed == 0 ? "selfcheck: ok" : $"selfcheck: {failed} failed");
        return new(failed == 0, lines);
    }

    public StatusResult Status()
    {
        Called("status");
        var (integrity, uiAccess, elevation) = Privilege.Self();
        return new(integrity, uiAccess, elevation, Desktop.InputName(), Signal.Paused, Signal.SinceLastPhysicalInputMs, Platform.Windows.Monitors(), Signal.HooksInstalled);
    }

    public IReadOnlyList<WindowInfo> ListWindows(bool includeUntitled = false)
    {
        Called("list_windows");
        Desktop.Require();
        return Platform.Windows.List(includeUntitled);
    }

    public SnapshotResult Snapshot(nint hwnd, int maxElements = Limits.MaxElementsDefault, int deadlineMs = Limits.DeadlineMsDefault)
    {
        Called("snapshot");
        Desktop.Require();
        maxElements = Math.Clamp(maxElements, Limits.MaxElementsMin, Limits.MaxElementsMax);
        deadlineMs = Math.Clamp(deadlineMs, Limits.DeadlineMsMin, Limits.DeadlineMsMax);
        var pid = Platform.Windows.PidOf(hwnd);
        if (pid == 0) throw new WinOpException(ErrorCode.WindowNotFound, "no such window");
        var (integrity, full, _) = Privilege.Target(pid);
        var win = Platform.Windows.Header(hwnd, pid, integrity, full);
        if (!full)
        {
            // No UIA walk: child-window strings (WM_GETTEXT) and an image. A failed capture still returns the text
            var texts = Platform.Windows.ChildTexts(hwnd);
            ScreenshotResult? image = null; ErrorCode? imageError = null;
            try { image = Shot(hwnd, CaptureMap.DefaultEdge); }
            catch (WinOpException e) { imageError = e.Code; }
            return new(win, true, null, 0, 0, Truncation.None, 0, false, [], texts, image, imageError);
        }
        if (Platform.Windows.IsHung(hwnd)) throw new WinOpException(ErrorCode.HungWindow, "the window is not responding");

        var sw = Stopwatch.StartNew();
        var deadline = TimeSpan.FromMilliseconds(deadlineMs);
        // Chromium enables accessibility on first UIA access and the element count grows late (seen on real hardware). For a pid touched for the first time, re-read every 500ms up to 3 times until the count stops changing
        var firstChrome = Platform.Windows.HasChromium(hwnd) && AddTouched(pid);
        // The window may close between the checks above and the walk; its COM error is then window_not_found, not internal
        try { return Walk(); }
        catch (System.Runtime.InteropServices.COMException) when (Platform.Windows.PidOf(hwnd) == 0) { throw new WinOpException(ErrorCode.WindowNotFound, "the window closed during the snapshot"); }

        SnapshotResult Walk()
        {
        var (lines, count, rejected, trunc, id) = Uia.Run((uia, refs) =>
        {
            sw.Restart(); // the deadline counts from when our turn comes on the UIA thread (it does not include waiting behind concurrent calls)
            var nav = new UiaNav(uia);
            var first = refs.NextRef; // row number. The Add at the end assigns from this number (the UIA thread is single, so no other Add gets in between)
            // One pass of walk + element reads. With Chromium the tree does not grow from walking alone but grows with property reads (real hardware), so a re-read includes the reads
            (List<SnapshotLine> Lines, List<IUIAutomationElement> Els, int Rejected, Truncation Trunc) Pass()
            {
                var res = SafeTreeWalk.Walk(nav, uia.ElementFromHandle(hwnd), maxElements, () => sw.Elapsed > deadline);
                var t = res.Truncated;
                var text = new List<SnapshotLine>();
                var els = new List<IUIAutomationElement>();
                var pending = new Stack<(int Depth, List<string> Lines)>(); // win32 lines go after the element's children
                void Flush(int depth) { while (pending.Count > 0 && pending.Peek().Depth >= depth) text.AddRange(pending.Pop().Lines.Select(l => new SnapshotLine.Win32(l))); }
                foreach (var n in res.Nodes)
                {
                    if (sw.Elapsed > deadline) { t = Truncation.Deadline; break; } // keep reads within the time limit too
                    var info = nav.Read(n.Element, n.Depth);
                    Flush(n.Depth);
                    text.Add(new SnapshotLine.Element($"e{first + els.Count}", info));
                    els.Add(n.Element);
                    if (info.Hwnd != 0 && Win32Read.Read((nint)info.Hwnd, n.Depth * 2 + 2, () => sw.Elapsed > deadline) is { Count: > 0 } extra) pending.Push((n.Depth, extra));
                }
                Flush(0);
                // The check above is at the top of each element only; a read that ran past the deadline cut Win32 lines short
                if (t == Truncation.None && sw.Elapsed > deadline) t = Truncation.Deadline;
                return (text, els, res.Rejected, t);
            }
            var r = Pass();
            for (int i = 0; firstChrome && i < 3 && r.Trunc == Truncation.None && sw.Elapsed + TimeSpan.FromMilliseconds(500) < deadline; i++)
            {
                Thread.Sleep(500);
                var again = Pass();
                if (again.Trunc == Truncation.Deadline) break; // a re-read cut by the deadline would replace a complete read with a partial one: keep the complete one
                var same = again.Els.Count == r.Els.Count;
                r = again;
                if (same) break;
            }
            return (r.Lines, r.Els.Count, r.Rejected, r.Trunc, refs.Add(hwnd, r.Els));
        }, Uia.Wait);
        return new(win, false, id, count, rejected, trunc, sw.ElapsedMilliseconds, firstChrome, lines, [], null, null);
        }
    }

    bool AddTouched(uint pid) { lock (chromiumTouched) return chromiumTouched.Add(pid); }

    public ScreenshotResult Screenshot(nint hwnd, int maxLongEdge = CaptureMap.DefaultEdge)
    {
        Called("screenshot");
        Desktop.Require();
        return Shot(hwnd, maxLongEdge);
    }

    // Capture and register a captureId (screenshot, and a limited snapshot)
    ScreenshotResult Shot(nint hwnd, int maxLongEdge)
    {
        // The minimized procedure changes the target window (restored, transparent, click-through) until it ends; not while the user has paused AI
        var r = Capture.Take(hwnd, maxLongEdge, () => { if (Signal.Paused) throw PausedByUser(); });
        var c = Captures.Add(hwnd, r.OriginX, r.OriginY, r.Scale, r.Width, r.Height, r.Rect);
        return new(r.Png, c.Id, r.Width, r.Height, r.Scale, new(r.OriginX, r.OriginY), r.Minimized, r.AllBlack);
    }

    public void Invoke(string @ref)
    {
        Called("invoke");
        Desktop.Require();
        Elements.Invoke(@ref);
    }

    public SetValueResult SetValue(string @ref, string text)
    {
        Called("set_value");
        Desktop.Require();
        return new(Elements.SetValue(@ref, text));
    }
}
