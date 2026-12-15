using System.Runtime.InteropServices;
using WinOp.Core.Contract;
using WinOp.Services;

namespace WinOp.Scenarios;

// Input services. Tags: input, safety (ScriptedSignal), overlay, ime.
// Input goes only to targets this run started; the service itself checks they are foreground (and not covered) before sending
static partial class InputScenarios
{
    public static Scenario[] All =>
    [
        new("focus", ["input", "framework"], Focus),
        new("click-ref", ["input", "framework"], ClickRef),
        new("click-capture", ["input", "framework"], ClickCapture),
        new("stale-capture", ["input"], StaleCapture),
        new("occluded", ["input"], Occluded),
        new("child-hwnd", ["input"], ChildHwnd),
        new("scroll", ["input", "framework"], Scroll),
        new("drag-slider", ["input", "framework"], DragSlider),
        new("drag-title", ["input"], DragTitle),
        new("type-basic", ["input", "framework"], TypeBasic),
        new("type-multiline", ["input", "framework"], TypeMultiline),
        new("type-tab", ["input", "framework"], TypeTab),
        new("type-max3", ["input"], TypeMax3),
        new("type-nofield", ["input"], TypeNoField),
        new("keys", ["input", "framework"], Keys),
        new("rich-keys", ["input"], RichKeys),
        new("qtclass", ["input"], QtClass),
        new("minimized-restore", ["input", "framework"], MinimizedRestore),
        new("guard-order", ["safety"], GuardOrder),
        new("stop-type", ["safety"], StopType),
        new("stop-foreground", ["safety"], StopForeground),
        new("type-pace", ["safety"], TypePace),
        new("stop-scroll", ["safety"], StopScroll),
        new("stop-drag", ["safety"], StopDrag),
        new("gate", ["safety"], Gate),
        new("marker", ["safety"], Marker),
        new("overlay", ["overlay"], Overlay),
        new("ime", ["ime"], Ime),
    ];

    static readonly string[] Extras = ["--mode", "extras"];
    const string Basic = "abcあいう漢字😀-.";
    static readonly string Long = string.Concat(Enumerable.Repeat("あいうえお", 200)); // 1000 UTF-16 units

    // ---- helpers

    // uia: the scenario needs refs (skipped where UIA sees no parts)
    static void ForStandard(Context ctx, string scenario, Action<TargetManifest, RunningTarget, TargetState> body, bool uia = false)
    {
        var any = false;
        foreach (var m in ctx.Standard)
        {
            any = true;
            if ((m.SkipReason(scenario) ?? (uia ? m.NoUia : null)) is { } reason) { ctx.Skip($"{scenario} {m.Name}", reason); continue; }
            try { using var t = ctx.Start(m); body(m, t, t.WaitReady()); }
            catch (Exception e) { ctx.Check($"{scenario} {m.Name}", false, $"{e.GetType().Name}: {e.Message}"); }
        }
        if (!any) ctx.Skip(scenario, "no standard target selected");
    }

    static void WithTarget(Context ctx, string scenario, string? name, Action<TargetManifest, RunningTarget, TargetState> body, params string[] extra)
    {
        var m = name == null ? ctx.Main : ctx.Find(name);
        if (m == null) { ctx.Skip(scenario, $"{name ?? "standard target with UIA"} not selected"); return; }
        if (m.SkipReason(scenario) is { } reason) { ctx.Skip($"{scenario} {m.Name}", reason); return; }
        using var t = ctx.Start(m, extra: extra);
        body(m, t, t.WaitReady());
    }

    static void WithMain(Context ctx, string scenario, Action<TargetManifest, RunningTarget, TargetState> body) => WithTarget(ctx, scenario, null, body);
    static void WithExtras(Context ctx, string scenario, Action<TargetManifest, RunningTarget, TargetState> body) => WithTarget(ctx, scenario, "special", body, Extras);

    static T R<T>(Func<T> op) => Runner.Retry(op);
    static void R(Action op) => Runner.Retry(op);

    static ErrorCode? Code(Action a)
    {
        try { a(); return null; }
        catch (WinOpException e) { return e.Code; }
    }

    static PointTarget Ref(string r) => new PointTarget.ByRef(r);

    // Ref of the element with this AutomationId in a new snapshot of hwnd
    static string Need(Context ctx, nint hwnd, string automationId) => Need(ctx.Service.Snapshot(hwnd), automationId);

    static string Need(SnapshotResult r, string automationId) =>
        PartFinder.Find(r, automationId)?.Ref ?? throw new InvalidOperationException($"no element with id={automationId}");

    static SnapshotLine.Element? Elem(SnapshotResult r, string automationId) => PartFinder.Find(r, automationId);

    static (int X, int Y) Center(Rect r) => (r.X + r.W / 2, r.Y + r.H / 2);

    static Rect RectOf(TargetState s, string name) => s.RectOf(name) ?? throw new InvalidOperationException($"no rect for {name}");

    // Image point of a screen point in a capture
    static PointTarget At(ScreenshotResult shot, (int X, int Y) screen) =>
        new PointTarget.ByCapture(shot.CaptureId, (int)((screen.X - shot.Origin.X) * shot.Scale), (int)((screen.Y - shot.Origin.Y) * shot.Scale));

    // A standard part: its ref, or where UIA sees no parts, its center in a new capture (from the target's rects)
    static PointTarget Part(Context ctx, TargetManifest m, TargetState s, string standardName) =>
        m.NoUia == null ? Ref(Need(ctx, s.Hwnd, m.Id(standardName))) : At(ctx.Service.Screenshot(s.Hwnd), Center(RectOf(s, standardName)));

    // type_text's read-back: true where UIA reads the field, null where it sees no field
    static bool? Readable(TargetManifest m) => m.NoUia == null ? true : null;

    // Click a field and wait until the target reports it focused
    static void Focus(Context ctx, RunningTarget t, string fieldRef, string standardName) => Focus(ctx, t, Ref(fieldRef), standardName);

    static void Focus(Context ctx, RunningTarget t, PointTarget field, string standardName)
    {
        R(() => ctx.Service.Click(field));
        t.WaitFor(x => x.Str("focused") == standardName, 3000, $"focused={standardName}");
    }

    static void Minimize(nint hwnd)
    {
        // As the minimize button does (WM_SYSCOMMAND SC_MINIMIZE): the dialog manager and SWT save the focused control there, and restore it.
        // ShowWindow minimizes without that message, and SWT and the Win32 target then restored an older control at times (seen on CI).
        // SW_MINIMIZE only if that did not minimize it (the MFC dialog has no minimize box and ignores SC_MINIMIZE)
        W.SendMessageTimeout(hwnd, 0x0112 /*WM_SYSCOMMAND*/, 0xF020 /*SC_MINIMIZE*/, 0, 2, 3000, out _);
        if (!Poll(() => W.IsIconic(hwnd), 1000)) W.ShowWindow(hwnd, 6 /*SW_MINIMIZE*/);
        Until(() => W.IsIconic(hwnd), 3000, "minimized window");
    }

    static void Until(Func<bool> cond, int timeoutMs, string what)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException($"no {what} within {timeoutMs} ms");
            Thread.Sleep(50);
        }
    }

    // A second target to take the foreground from the first one
    static RunningTarget StartOther(Context ctx) =>
        ctx.Find("special") is { } sp ? ctx.Start(sp, 700, 100, Extras) : throw new InvalidOperationException("special target not selected");

    // ---- input

    // The targets come up without taking the foreground; the first FocusWindow is recorded with its attempts
    static void Focus(Context ctx) => ForStandard(ctx, "focus", (m, t, s) =>
    {
        using var other = StartOther(ctx);
        var os = other.WaitReady();
        int a1 = 0, a2 = 0;
        R(() => { a1++; ctx.Service.FocusWindow(os.Hwnd); });
        var fg1 = Native.GetForegroundWindow() == os.Hwnd;
        R(() => { a2++; ctx.Service.FocusWindow(s.Hwnd); });
        var fg2 = Native.GetForegroundWindow() == s.Hwnd;
        ctx.Check($"focus {m.Name}", fg1 && fg2, $"other={fg1} target={fg2} attempts={a1},{a2}");
    });

    // Focus by click, +1, double click +2, right click no change
    static void ClickRef(Context ctx) => ForStandard(ctx, "click-ref", (m, t, s) =>
    {
        var r = ctx.Service.Snapshot(s.Hwnd);
        string single = Need(r, m.Id("singleLine")), button = Need(r, m.Id("incrementButton"));
        var c = R(() => ctx.Service.Click(Ref(single)));
        var st = t.WaitFor(x => x.Str("focused") == "singleLine", 3000, "focused=singleLine");
        ctx.Check($"click-ref {m.Name} focus", true, $"at=({c.At.X},{c.At.Y})");
        var c0 = st.Num("counter");
        R(() => ctx.Service.Click(Ref(button)));
        t.WaitFor(x => x.Num("counter") == c0 + 1, 3000, "counter+1");
        Thread.Sleep(600); // past the double-click time, so the next click is not paired with this one
        R(() => ctx.Service.Click(Ref(button), count: 2));
        t.WaitFor(x => x.Num("counter") == c0 + 3, 3000, "counter+2 (double click)");
        Thread.Sleep(600);
        R(() => ctx.Service.Click(Ref(button), MouseButton.Right));
        Thread.Sleep(500);
        var after = t.TryRead()?.Num("counter");
        ctx.Check($"click-ref {m.Name} counter", after == c0 + 3, $"counter {c0} -> {after} (left, double, right)");
        ctx.Check($"click-ref {m.Name} count range", Code(() => ctx.Service.Click(Ref(button), count: 3)) == ErrorCode.NotSupported);
    }, uia: true);

    // A point in a 320-px image, outside the image, unknown capture id
    static void ClickCapture(Context ctx) => ForStandard(ctx, "click-capture", (m, t, s) =>
    {
        var shot = ctx.Service.Screenshot(s.Hwnd, 320);
        var c0 = s.Num("counter");
        var at = At(shot, Center(RectOf(s, "incrementButton")));
        var c = R(() => ctx.Service.Click(at));
        var counted = Poll(() => t.TryRead()?.Num("counter") == c0 + 1, 3000);
        Native.GetWindowRect(s.Hwnd, out var wr);
        // On failure also: where the button is by the target's own report, the window, and whether it stayed in front (it failed on CI only)
        ctx.Check($"click-capture {m.Name}", counted, $"image=({((PointTarget.ByCapture)at).X},{((PointTarget.ByCapture)at).Y}) scale={shot.Scale:0.###} screen=({c.At.X},{c.At.Y})"
            + (counted ? "" : $" button={RectOf(s, "incrementButton")} window=({wr.Left},{wr.Top},{wr.Right - wr.Left},{wr.Bottom - wr.Top}) foreground={Native.GetForegroundWindow() == s.Hwnd} counter={t.TryRead()?.Num("counter")}"));
        var outside = Code(() => R(() => ctx.Service.Click(new PointTarget.ByCapture(shot.CaptureId, shot.Width + 5, 5))));
        var unknown = Code(() => ctx.Service.Click(new PointTarget.ByCapture("c999999", 1, 1)));
        ctx.Check($"click-capture {m.Name} errors", outside == ErrorCode.NotSupported && unknown == ErrorCode.StaleCapture, $"outside={outside} unknown={unknown}");
    });

    // The window moved after the screenshot
    static void StaleCapture(Context ctx) => WithMain(ctx, "stale-capture", (m, t, s) =>
    {
        var shot = ctx.Service.Screenshot(s.Hwnd);
        Native.GetWindowRect(s.Hwnd, out var wr);
        W.SetWindowPos(s.Hwnd, 0, wr.Left + 30, wr.Top + 20, 0, 0, W.SWP_NOSIZE | W.SWP_NOZORDER | W.SWP_NOACTIVATE);
        var code = Code(() => R(() => ctx.Service.Click(new PointTarget.ByCapture(shot.CaptureId, 10, 10))));
        ctx.Check("stale-capture", code == ErrorCode.StaleCapture, $"code={code}");
    });

    // The TopMost occluder over the button
    static void Occluded(Context ctx) => WithMain(ctx, "occluded", (m, t, s) =>
    {
        var button = Need(ctx, s.Hwnd, m.Id("incrementButton"));
        var b = RectOf(s, "incrementButton");
        using var occ = ctx.Start(ctx.Find("special") ?? throw new InvalidOperationException("special target not selected"), b.X - 50, b.Y - 50, "--mode", "occluder");
        occ.WaitReady();
        var code = Code(() => R(() => ctx.Service.Click(Ref(button))));
        Thread.Sleep(300);
        ctx.Check("occluded", code == ErrorCode.Occluded && t.TryRead()?.Num("counter") == s.Num("counter"), $"code={code}");
    });

    // A ref from a snapshot of the child window's hwnd, and type_text given that hwnd
    static void ChildHwnd(Context ctx) => WithExtras(ctx, "child-hwnd", (m, t, s) =>
    {
        var box = (nint)(Elem(ctx.Service.Snapshot(s.Hwnd), "box")?.Info.Hwnd ?? throw new InvalidOperationException("no box hwnd"));
        var snap = ctx.Service.Snapshot(box);
        var boxRef = Need(snap, "box");
        Native.GetWindowRect(box, out var br);
        var header = snap.Window.Bounds;
        ctx.Check("child-hwnd header rect", header == new Rect(br.Left, br.Top, br.Right - br.Left, br.Bottom - br.Top) && header.W > 0, $"header={header}");
        var c = R(() => ctx.Service.Click(Ref(boxRef)));
        var r = R(() => ctx.Service.TypeText(box, "child"));
        t.WaitFor(x => x.Str("box") == "child", 3000, "box=child");
        ctx.Check("child-hwnd", r.Sent == r.Total && box != s.Hwnd, $"boxHwnd!=top at=({c.At.X},{c.At.Y}) sent={r.Sent}/{r.Total} landed={r.Landed}");
    });

    static void Scroll(Context ctx) => ForStandard(ctx, "scroll", (m, t, s) =>
    {
        var list = Part(ctx, m, s, "itemList");
        var down = R(() => ctx.Service.Scroll(list, ScrollDirection.Down, 3));
        var st = t.WaitFor(x => x.Num("listTop") > 0, 3000, "listTop>0");
        ctx.Check($"scroll {m.Name} down", down.Scrolled == 3 && down.Amount == 3 && down.Stopped == null, $"scrolled={down.Scrolled} listTop={st.Num("listTop")}");
        var up = R(() => ctx.Service.Scroll(list, ScrollDirection.Up, 3));
        t.WaitFor(x => x.Num("listTop") == 0, 3000, "listTop=0");
        ctx.Check($"scroll {m.Name} up", up.Scrolled == 3 && up.Stopped == null);
        ctx.Check($"scroll {m.Name} amount range", Code(() => ctx.Service.Scroll(list, amount: 51)) == ErrorCode.NotSupported);
    });

    // The slider thumb to 3/4 of the track, by image points (scale 1)
    static void DragSlider(Context ctx) => ForStandard(ctx, "drag-slider", (m, t, s) =>
    {
        var shot = ctx.Service.Screenshot(s.Hwnd);
        var (tx, ty) = Center(RectOf(s, "sliderThumb"));
        var track = RectOf(s, "slider");
        var r = R(() => ctx.Service.Drag(At(shot, (tx, ty)), At(shot, (track.X + track.W * 3 / 4, ty))));
        var st = t.WaitFor(x => x.Num("slider") > 0, 3000, "slider>0");
        ctx.Check($"drag-slider {m.Name}", r.Completed && r.Stopped == null, $"from=({r.From.X},{r.From.Y}) to=({r.To.X},{r.To.Y}) slider={st.Num("slider")}");
    });

    // The title bar (40,30) (image scale 1)
    static void DragTitle(Context ctx) => WithMain(ctx, "drag-title", (m, t, s) =>
    {
        var shot = ctx.Service.Screenshot(s.Hwnd, 3840);
        Native.GetWindowRect(s.Hwnd, out var w0);
        var r = R(() => ctx.Service.Drag(new PointTarget.ByCapture(shot.CaptureId, 60, 10), new PointTarget.ByCapture(shot.CaptureId, 100, 40)));
        Native.GetWindowRect(s.Hwnd, out var w1);
        ctx.Check("drag-title", r.Completed && w1.Left - w0.Left == 40 && w1.Top - w0.Top == 30, $"moved=({w1.Left - w0.Left},{w1.Top - w0.Top}) scale={shot.Scale}");
    });

    // Japanese, emoji; the same text again still lands
    static void TypeBasic(Context ctx) => ForStandard(ctx, "type-basic", (m, t, s) =>
    {
        Focus(ctx, t, Part(ctx, m, s, "singleLine"), "singleLine");
        // GTK takes a surrogate pair only from an IME / TSF commit (the emoji panel works); it drops one sent as keys, WM_CHAR, WM_IME_CHAR or
        // WM_UNICHAR, and that commit runs in the target's own input context, out of WinOp's reach (real hardware). The rest must land
        var want = m.Name == "gtk" ? Basic.Replace("😀", "") : Basic;
        var r = R(() => ctx.Service.TypeText(s.Hwnd, Basic));
        t.WaitFor(x => x.Str("singleLine") == want, 3000, "singleLine=text");
        ctx.Check($"type-basic {m.Name}", r.Sent == r.Total && r.Total == Basic.Length && r.Landed == Readable(m) && r.Stopped == null, $"sent={r.Sent}/{r.Total} landed={r.Landed} ime={r.ImeWasOpen}");
        r = R(() => ctx.Service.TypeText(s.Hwnd, Basic));
        t.WaitFor(x => x.Str("singleLine") == want + want, 3000, "singleLine=text twice");
        ctx.Check($"type-basic {m.Name} again", r.Landed == Readable(m), $"landed={r.Landed}");
    });

    static void TypeMultiline(Context ctx) => ForStandard(ctx, "type-multiline", (m, t, s) =>
    {
        const string text = "一行目\n二行目";
        Focus(ctx, t, Part(ctx, m, s, "multiLine"), "multiLine");
        var r = R(() => ctx.Service.TypeText(s.Hwnd, text));
        t.WaitFor(x => x.Str("multiLine") == text, 3000, "multiLine=text");
        ctx.Check($"type-multiline {m.Name}", r.Sent == r.Total && r.Stopped == null, $"sent={r.Sent}/{r.Total} landed={r.Landed}");
    });

    // Tab moves to multiLine; the text left the field, so landed is null
    static void TypeTab(Context ctx) => ForStandard(ctx, "type-tab", (m, t, s) =>
    {
        Focus(ctx, t, Part(ctx, m, s, "singleLine"), "singleLine");
        var r = R(() => ctx.Service.TypeText(s.Hwnd, "前\t後"));
        TargetState? st = null;
        var split = Poll(() => (st = t.TryRead()) is { } x && x.Str("singleLine") == "前" && x.Str("multiLine") == "後", 3000);
        ctx.Check($"type-tab {m.Name}", split && r.Landed == null && r.Sent == r.Total,
            $"landed={(r.Landed?.ToString() ?? "null")} focused={st?.Str("focused")} singleLineLength={st?.Str("singleLine")?.Length} multiLineLength={st?.Str("multiLine")?.Length}");
    });

    // A 3-character field drops the rest
    static void TypeMax3(Context ctx) => WithExtras(ctx, "type-max3", (m, t, s) =>
    {
        R(() => ctx.Service.Click(Ref(Need(ctx, s.Hwnd, "max3"))));
        var r = R(() => ctx.Service.TypeText(s.Hwnd, "abcdef"));
        t.WaitFor(x => x.Str("max3") == "abc", 3000, "max3=abc");
        ctx.Check("type-max3", r.Landed == false, $"landed={(r.Landed?.ToString() ?? "null")} sent={r.Sent}/{r.Total}");
    });

    // The focused element has no readable text
    static void TypeNoField(Context ctx) => WithExtras(ctx, "type-nofield", (m, t, s) =>
    {
        R(() => ctx.Service.Click(Ref(Need(ctx, s.Hwnd, "press"))));
        t.WaitFor(x => x.Num("pressed") == 1, 3000, "pressed=1");
        var r = R(() => ctx.Service.TypeText(s.Hwnd, "a"));
        ctx.Check("type-nofield", r.Landed == null && r.Sent == 1, $"landed={(r.Landed?.ToString() ?? "null")}");
    });

    static void Keys(Context ctx) => ForStandard(ctx, "keys", (m, t, s) =>
    {
        Focus(ctx, t, Part(ctx, m, s, "singleLine"), "singleLine");
        R(() => ctx.Service.TypeText(s.Hwnd, "keys-test"));
        t.WaitFor(x => x.Str("singleLine") == "keys-test", 3000, "singleLine=keys-test");
        var r = R(() => ctx.Service.PressKeys(s.Hwnd, "ctrl+a delete"));
        t.WaitFor(x => x.Str("singleLine") == "", 3000, "singleLine empty");
        ctx.Check($"keys {m.Name}", r.Sent == 2 && r.Total == 2 && r.Stopped == null, $"sent={r.Sent}/{r.Total}");
        ctx.Check($"keys {m.Name} hankaku", Code(() => ctx.Service.PressKeys(s.Hwnd, "hankaku")) == ErrorCode.NotSupported);
    });

    // Key steps on the RichEdit of `big`
    static void RichKeys(Context ctx) => WithTarget(ctx, "rich-keys", "special", (m, t, s) =>
    {
        R(() => ctx.Service.Click(Ref(Need(ctx, s.Hwnd, "rich"))));
        R(() => ctx.Service.TypeText(s.Hwnd, "リッチ abc\n二行目😀"));
        R(() => ctx.Service.PressKeys(s.Hwnd, "ctrl+home right right right x end shift+left delete"));
        var st = t.WaitFor(x => x.Str("rich")?.TrimEnd('\n') == "リッチx ab\n二行目😀", 3000, "rich text");
        var value = Elem(ctx.Service.Snapshot(s.Hwnd, 50), "rich")?.Info.Value;
        ctx.Check("rich-keys", value == "リッチx ab\r二行目😀\r", $"snapshotValueMatches={value == "リッチx ab\r二行目😀\r"}");
    }, "--mode", "big", "--rows", "300");

    // The WM_CHAR path (class name Qt*QWindow*) with Enter as a real key in between
    static void QtClass(Context ctx) => WithTarget(ctx, "qtclass", "win32-qtclass", (m, t, s) =>
    {
        const string text = "zzあ\nいう";
        Focus(ctx, t, Need(ctx, s.Hwnd, m.Id("multiLine")), "multiLine");
        var r = R(() => ctx.Service.TypeText(s.Hwnd, text));
        t.WaitFor(x => x.Str("multiLine") == text, 3000, "multiLine=text in order");
        ctx.Check("qtclass", r.Landed == true && r.Sent == r.Total, $"landed={r.Landed} sent={r.Sent}/{r.Total}");
    });

    // focus / click(ref) / click(image of the minimized window) / type_text restore the window first
    static void MinimizedRestore(Context ctx) => ForStandard(ctx, "minimized-restore", (m, t, s) =>
    {
        var r = ctx.Service.Snapshot(s.Hwnd);
        string single = Need(r, m.Id("singleLine")), button = Need(r, m.Id("incrementButton"));
        var buttonCenter = Center(RectOf(s, "incrementButton"));
        bool Restored() => !W.IsIconic(s.Hwnd) && Native.GetForegroundWindow() == s.Hwnd;

        Minimize(s.Hwnd);
        R(() => ctx.Service.FocusWindow(s.Hwnd));
        ctx.Check($"minimized-restore {m.Name} focus", Restored());

        Minimize(s.Hwnd);
        var c0 = t.TryRead()?.Num("counter");
        R(() => ctx.Service.Click(Ref(button)));
        t.WaitFor(x => x.Num("counter") == c0 + 1, 3000, "counter+1 (ref)");
        ctx.Check($"minimized-restore {m.Name} click ref", Restored());

        Minimize(s.Hwnd);
        var shot = ctx.Service.Screenshot(s.Hwnd);
        Thread.Sleep(600);
        R(() => ctx.Service.Click(At(shot, buttonCenter)));
        t.WaitFor(x => x.Num("counter") == c0 + 2, 3000, "counter+1 (capture)");
        ctx.Check($"minimized-restore {m.Name} click capture", Restored() && shot.MinimizedProcedure);

        Focus(ctx, t, single, "singleLine");
        Minimize(s.Hwnd);
        var tr = R(() => ctx.Service.TypeText(s.Hwnd, "最小化から"));
        TargetState? st = null;
        var typed = Poll(() => (st = t.TryRead())?.Str("singleLine") == "最小化から", 3000);
        ctx.Check($"minimized-restore {m.Name} type", typed && Restored(),
            $"sent={tr.Sent}/{tr.Total} stopped={tr.Stopped} landed={tr.Landed} focused={st?.Str("focused")} singleLineLength={st?.Str("singleLine")?.Length} restored={Restored()}");
    }, uia: true);

    // ---- safety (ScriptedSignal; no retries where the signal is scripted)

    static void GuardOrder(Context ctx) => WithMain(ctx, "guard-order", (m, t, s) =>
    {
        var svc = ctx.Service;
        var sig = ctx.Signal ?? throw new InvalidOperationException("no scripted signal");
        var r = ctx.Service.Snapshot(s.Hwnd);
        string single = Need(r, m.Id("singleLine")), button = Need(r, m.Id("incrementButton")), list = Need(r, m.Id("itemList"));
        (string Name, Action Op)[] inputs =
        [
            ("focus_window", () => svc.FocusWindow(s.Hwnd)),
            ("click", () => svc.Click(Ref(button))),
            ("scroll", () => svc.Scroll(Ref(list))),
            ("drag", () => svc.Drag(Ref(button), Ref(list))),
            ("type_text", () => svc.TypeText(s.Hwnd, "x")),
            ("press_keys", () => svc.PressKeys(s.Hwnd, "a")),
        ];
        string Codes(IEnumerable<(string Name, Action Op)> ops) => string.Join(' ', ops.Select(o => $"{o.Name}={Code(o.Op)?.ToString() ?? "ok"}"));

        sig.PausedNow = () => true;
        var paused = Codes([.. inputs, ("invoke", () => svc.Invoke(button)), ("set_value", () => svc.SetValue(single, "x"))]);
        var reads = Codes([("status", () => svc.Status()), ("list_windows", () => svc.ListWindows()), ("snapshot", () => svc.Snapshot(s.Hwnd)), ("screenshot", () => svc.Screenshot(s.Hwnd))]);
        var statusPaused = svc.Status().Paused;
        var missing = Code(() => svc.FocusWindow(1));
        sig.PausedNow = null;
        ctx.Check("guard-order paused", paused.Split(' ').All(x => x.EndsWith("=PausedByUser")), paused);
        ctx.Check("guard-order paused reads", reads.Split(' ').All(x => x.EndsWith("=ok")) && statusPaused, $"{reads} status.paused={statusPaused}");
        ctx.Check("guard-order paused missing window", missing == ErrorCode.WindowNotFound, $"code={missing}");

        var c0 = t.TryRead()?.Num("counter");
        r = svc.Snapshot(s.Hwnd); // the snapshot above (while paused) replaced the refs
        single = Need(r, m.Id("singleLine")); button = Need(r, m.Id("incrementButton")); list = Need(r, m.Id("itemList"));
        sig.ActiveNow = () => true;
        var active = Codes(inputs);
        var invoke = Code(() => svc.Invoke(button));
        sig.ActiveNow = null;
        t.WaitFor(x => x.Num("counter") == c0 + 1, 3000, "counter+1 (invoke)");
        ctx.Check("guard-order user_active", active.Split(' ').All(x => x.EndsWith("=UserActive")), active);
        ctx.Check("guard-order user_active invoke", invoke == null, $"code={invoke}");
    });

    // Stops at the check after 64 units were sent (2 chunks), for a physical input and for a pause.
    // The checks are counted, not the field: the target processes far slower than SendInput queues (864 units were sent before it showed 64).
    // Order of one check: Paused, then the physical input time; check 1 is the Guard's
    static void StopType(Context ctx) => WithMain(ctx, "stop-type", (m, t, s) =>
    {
        var sig = ctx.Signal ?? throw new InvalidOperationException("no scripted signal");
        var single = Need(ctx, s.Hwnd, m.Id("singleLine"));
        foreach (var (how, expected) in new[] { ("active", StopReason.UserActive), ("paused", StopReason.PausedByUser) })
        {
            Focus(ctx, t, single, "singleLine");
            R(() => ctx.Service.PressKeys(s.Hwnd, "ctrl+a delete"));
            t.WaitFor(x => x.Str("singleLine") == "", 3000, "singleLine empty");
            var checks = 0;
            if (how == "active") sig.ActiveNow = () => ++checks >= 4;
            else { sig.ActiveNow = () => { checks++; return false; }; sig.PausedNow = () => checks >= 3; } // the overlay thread also reads Paused, so only ActiveNow counts
            TypeResult r;
            try { r = R(() => { checks = 0; return ctx.Service.TypeText(s.Hwnd, Long); }); }
            finally { sig.Reset(); }
            var st = t.WaitFor(x => x.Str("singleLine")?.Length == r.Sent, 10_000, $"singleLine length={r.Sent}");
            ctx.Check($"stop-type {how}", r.Stopped == expected && r.Sent == 64 && r.Sent < r.Total && r.Landed == null,
                $"sent={r.Sent}/{r.Total} stopped={r.Stopped} length={st.Str("singleLine")?.Length} imeRestored={r.ImeRestored}");
        }
    });

    // Sending does not run ahead of the target: at each check the field already holds what was sent (WM_GETTEXTLENGTH is answered by the target thread
    // between messages, so it counts only processed keys). Check j (j >= 2) comes after 32 * (j - 2) units; stops at check 20 (576 units)
    static void TypePace(Context ctx) => WithMain(ctx, "type-pace", (m, t, s) =>
    {
        var sig = ctx.Signal ?? throw new InvalidOperationException("no scripted signal");
        var snap = ctx.Service.Snapshot(s.Hwnd);
        var edit = (nint)(Elem(snap, m.Id("singleLine"))?.Info.Hwnd ?? throw new InvalidOperationException("singleLine has no hwnd"));
        Focus(ctx, t, Need(snap, m.Id("singleLine")), "singleLine");
        int checks = 0, inFlight = 0;
        sig.ActiveNow = () => { if (++checks >= 2) inFlight = Math.Max(inFlight, 32 * (checks - 2) - W.TextLength(edit)); return checks >= 20; };
        TypeResult r;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { r = R(() => { checks = 0; inFlight = 0; sw.Restart(); return ctx.Service.TypeText(s.Hwnd, Long); }); }
        finally { sig.Reset(); }
        var ms = sw.ElapsedMilliseconds;
        var atReturn = W.TextLength(edit);
        ctx.Check("type-pace", r.Stopped == StopReason.UserActive && r.Sent == 576 && inFlight <= 32 && atReturn == r.Sent,
            $"sent={r.Sent}/{r.Total} stopped={r.Stopped} maxInFlight={inFlight} lengthAtReturn={atReturn} ms={ms}");
    });

    // Another thread brings another target to the front while typing
    static void StopForeground(Context ctx) => WithMain(ctx, "stop-foreground", (m, t, s) =>
    {
        using var other = StartOther(ctx);
        var os = other.WaitReady();
        Focus(ctx, t, Need(ctx, s.Hwnd, m.Id("singleLine")), "singleLine");
        Exception? error = null;
        var th = new Thread(() =>
        {
            try
            {
                Until(() => (t.TryRead()?.Str("singleLine")?.Length ?? 0) >= 64, 20_000, "64 characters");
                R(() => ctx.Service.FocusWindow(os.Hwnd));
            }
            catch (Exception e) { error = e; }
        });
        th.Start();
        var r = R(() => ctx.Service.TypeText(s.Hwnd, string.Concat(Enumerable.Repeat(Long, 4)))); // 4000 units: sending outruns the target, so leave room before the end
        th.Join();
        ctx.Check("stop-foreground", error == null && r.Stopped == StopReason.ForegroundChanged && r.Sent < r.Total,
            $"sent={r.Sent}/{r.Total} stopped={r.Stopped} imeRestored={r.ImeRestored}{(error == null ? "" : " thread: " + error.Message)}");
    });

    // The 1st check (Guard) and the 1st notch pass, the 2nd notch's check stops
    static void StopScroll(Context ctx) => WithMain(ctx, "stop-scroll", (m, t, s) =>
    {
        var sig = ctx.Signal ?? throw new InvalidOperationException("no scripted signal");
        var list = Need(ctx, s.Hwnd, m.Id("itemList"));
        var n = 0;
        sig.ActiveNow = () => ++n >= 3;
        ScrollResult r;
        try { r = R(() => { n = 0; return ctx.Service.Scroll(Ref(list), ScrollDirection.Down, 5); }); }
        finally { sig.Reset(); }
        ctx.Check("stop-scroll", r.Scrolled == 1 && r.Stopped == StopReason.UserActive, $"scrolled={r.Scrolled}/{r.Amount} stopped={r.Stopped}");
    });

    // Stopped after 10 moves (of about 24; long enough for the 100-ms state file to see the thumb move): back to the start, then released
    static void StopDrag(Context ctx) => WithMain(ctx, "stop-drag", (m, t, s) =>
    {
        var sig = ctx.Signal ?? throw new InvalidOperationException("no scripted signal");
        var shot = ctx.Service.Screenshot(s.Hwnd);
        var (tx, ty) = Center(RectOf(s, "sliderThumb"));
        var track = RectOf(s, "slider");
        var s0 = s.Num("slider");
        var n = 0;
        int maxSeen = 0;
        sig.ActiveNow = () => { if (t.TryRead()?.Num("slider") is { } v) maxSeen = Math.Max(maxSeen, (int)v); return ++n >= 12; };
        DragResult r;
        try { r = R(() => { n = 0; return ctx.Service.Drag(At(shot, (tx, ty)), At(shot, (track.X + track.W * 3 / 4, ty))); }); }
        finally { sig.Reset(); }
        var buttonDown = W.GetAsyncKeyState(W.VK_LBUTTON) < 0;
        W.GetCursorPos(out var cur);
        Thread.Sleep(500);
        var s1 = t.TryRead()?.Num("slider");
        ctx.Check("stop-drag", !r.Completed && r.Stopped == StopReason.UserActive && maxSeen > s0 && s1 == s0 && !buttonDown && cur.X == r.From.X && cur.Y == r.From.Y,
            $"completed={r.Completed} stopped={r.Stopped} slider {s0} -> (max {maxSeen} while dragging) -> {s1} buttonDown={buttonDown} cursor=({cur.X},{cur.Y}) start=({r.From.X},{r.From.Y})");
    });

    // Two threads type at once; the texts do not mix
    static void Gate(Context ctx) => WithMain(ctx, "gate", (m, t, s) =>
    {
        Focus(ctx, t, Need(ctx, s.Hwnd, m.Id("singleLine")), "singleLine");
        string a = new('a', 100), b = new('b', 100);
        var errors = new List<string>();
        var threads = new[] { a, b }.Select(text => new Thread(() =>
        {
            try { R(() => ctx.Service.TypeText(s.Hwnd, text)); }
            catch (Exception e) { lock (errors) errors.Add(e.Message); }
        })).ToList();
        threads.ForEach(x => x.Start());
        threads.ForEach(x => x.Join());
        var st = t.WaitFor(x => x.Str("singleLine")?.Length == 200, 5000, "200 characters");
        var v = st.Str("singleLine");
        ctx.Check("gate", errors.Count == 0 && (v == a + b || v == b + a), $"order={(v == a + b ? "a,b" : v == b + a ? "b,a" : "mixed")} errors={string.Join(';', errors)}");
    });

    // Our own input is not physical input
    static void Marker(Context ctx) => WithMain(ctx, "marker", (m, t, s) =>
    {
        var single = Need(ctx, s.Hwnd, m.Id("singleLine"));
        string detail = "";
        var ok = false;
        for (var attempt = 1; attempt <= 3 && !ok; attempt++) // a smaller value means the user touched the PC meanwhile
        {
            var l0 = ctx.Service.Status().LastPhysicalInputMs;
            R(() => ctx.Service.Click(Ref(single)));
            R(() => ctx.Service.TypeText(s.Hwnd, "marker"));
            R(() => ctx.Service.PressKeys(s.Hwnd, "ctrl+a delete"));
            var l1 = ctx.Service.Status().LastPhysicalInputMs;
            ok = l0 == null ? l1 == null : l1 >= l0;
            detail = $"lastPhysicalInputMs {l0?.ToString() ?? "null"} -> {l1?.ToString() ?? "null"} attempt={attempt}";
        }
        ctx.Check("marker", ok, detail);
    });

    // ---- overlay

    static void Overlay(Context ctx) => WithMain(ctx, "overlay", (m, t, s) =>
    {
        var sig = ctx.Signal ?? throw new InvalidOperationException("no scripted signal");
        var single = Need(ctx, s.Hwnd, m.Id("singleLine"));
        R(() => ctx.Service.FocusWindow(s.Hwnd));
        nint ring = 0; // looked up inside the poll, the ring window may be created after the focus returns
        var f = W.Frame(s.Hwnd);
        var want = new Rect(f.X - 6, f.Y - 6, f.W + 12, f.H + 12);
        Rect got = default;
        var shown = Poll(() => (ring = W.Own("WinOpOverlay0")) != 0 && W.IsWindowVisible(ring) && (got = W.WindowRect(ring)) == want, 1000);
        ctx.Check("overlay ring", shown, $"ring={got} frame={f}");
        // It fades out (partly transparent before it hides); set_value during the fade shows it at full opacity again
        bool Fading() => W.IsWindowVisible(ring) && W.Alpha(ring) < 230;
        var fading = Poll(Fading, 4500);
        ctx.Service.SetValue(single, "fade");
        var again = Poll(() => W.IsWindowVisible(ring) && W.Alpha(ring) == 230, 500);
        ctx.Check("overlay ring fades, an operation shows it again", fading && again, $"fading={fading} opaqueAgain={again}");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var fadeSeen = Poll(Fading, 4500);
        var seenAt = sw.ElapsedMilliseconds;
        var hidden = Poll(() => !W.IsWindowVisible(ring), 1000);
        ctx.Check("overlay ring hides", fadeSeen && hidden, $"fadeSeenAfter={seenAt}ms hiddenAfter={sw.ElapsedMilliseconds - seenAt}ms");

        sig.PausedNow = () => true;
        var redShown = Poll(() => W.Own("WinOpOverlay1") is not 0 and var red && W.IsWindowVisible(red), 1000);
        sig.PausedNow = null;
        ctx.Check("overlay paused ring", redShown);

        ctx.Service.Status();
        nint badge = 0;
        ctx.Check("overlay badge", Poll(() => (badge = W.Own("WinOpBadge")) != 0 && W.IsWindowVisible(badge), 1000));

        // Put the button under the badge; the ring is up after the focus. Neither may make the click occluded
        var b = W.WindowRect(badge);
        var (bx, by) = Center(RectOf(t.TryRead() ?? s, "incrementButton"));
        Native.GetWindowRect(s.Hwnd, out var wr);
        W.SetWindowPos(s.Hwnd, 0, wr.Left + (b.X + b.W / 2 - bx), wr.Top + (b.Y + b.H / 2 - by), 0, 0, W.SWP_NOSIZE | W.SWP_NOZORDER | W.SWP_NOACTIVATE);
        var st = t.WaitFor(x => x.RectOf("incrementButton") is { } rb && Center(rb) == (b.X + b.W / 2, b.Y + b.H / 2), 3000, "button under the badge");
        var c0 = st.Num("counter");
        var button = Need(ctx, s.Hwnd, m.Id("incrementButton"));
        R(() => ctx.Service.FocusWindow(s.Hwnd));
        var code = Code(() => R(() => ctx.Service.Click(Ref(button))));
        var counted = code == null && t.WaitFor(x => x.Num("counter") == c0 + 1, 3000, "counter+1") != null;
        ctx.Check("overlay click under ring and badge", counted && W.IsWindowVisible(badge), $"code={code}");

        // A maximized window's frame is the work area: its ring is drawn inside the frame (outside, it was off-screen)
        R(() => ctx.Service.FocusWindow(s.Hwnd));
        if (Native.GetForegroundWindow() == s.Hwnd) W.ShowWindow(s.Hwnd, W.SW_MAXIMIZE); // already foreground: maximizing takes nothing from the user
        try
        {
            R(() => ctx.Service.FocusWindow(s.Hwnd));
            var fz = W.Frame(s.Hwnd);
            var inside = Poll(() => W.IsWindowVisible(ring) && W.WindowRect(ring) == fz, 1000);
            ctx.Check("overlay maximized ring inside", inside && W.IsZoomed(s.Hwnd), $"ring={W.WindowRect(ring)} frame={fz} zoomed={W.IsZoomed(s.Hwnd)}");
        }
        finally { W.ShowWindow(s.Hwnd, W.SW_RESTORE); }
    });

    static bool Poll(Func<bool> cond, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond()) { if (sw.ElapsedMilliseconds > timeoutMs) return false; Thread.Sleep(50); }
        return true;
    }

    // ---- ime: the test opens the target's IME; machines where it cannot be opened skip

    static void Ime(Context ctx) => WithMain(ctx, "ime", (m, t, s) =>
    {
        Focus(ctx, t, Need(ctx, s.Hwnd, m.Id("singleLine")), "singleLine");
        var ime = W.ImmGetDefaultIMEWnd(W.FocusOf(s.Hwnd));
        if (ime == 0 || !W.SetImeOpen(ime, true)) { ctx.Skip("ime", "the target's IME could not be opened (no IME window or IMC_SETOPENSTATUS had no effect)"); return; }
        try
        {
            var r = R(() => ctx.Service.TypeText(s.Hwnd, Basic));
            t.WaitFor(x => x.Str("singleLine") == Basic, 3000, "singleLine=text");
            ctx.Check("ime", r.ImeWasOpen && r.ImeRestored && r.Sent == r.Total && W.ImeOpen(ime), $"imeWasOpen={r.ImeWasOpen} imeRestored={r.ImeRestored} openAfter={W.ImeOpen(ime)} landed={r.Landed}");
        }
        finally { W.SetImeOpen(ime, false); }
    });

    // Win32 used only by these scenarios
    static unsafe partial class W
    {
        public const int SW_MAXIMIZE = 3, SW_SHOWMINNOACTIVE = 7, SW_RESTORE = 9, VK_LBUTTON = 0x01;
        public const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        const uint WM_IME_CONTROL = 0x283, IMC_GETOPENSTATUS = 5, IMC_SETOPENSTATUS = 6;

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct GuiThreadInfo { public uint Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int L, T, R, B; }

        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShowWindow(nint h, int cmd);
        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsIconic(nint h);
        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowVisible(nint h);
        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsZoomed(nint h);
        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);
        public static byte Alpha(nint h) => GetLayeredWindowAttributes(h, out _, out var a, out _) ? a : (byte)0;
        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetCursorPos(out POINT p);
        [LibraryImport("user32.dll")] public static partial short GetAsyncKeyState(int vk);
        [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint FindWindowEx(nint parent, nint after, string? cls, string? title);
        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetGUIThreadInfo(uint tid, ref GuiThreadInfo info);
        [LibraryImport("imm32.dll")] public static partial nint ImmGetDefaultIMEWnd(nint h);
        [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] public static partial nint SendMessageTimeout(nint h, uint msg, nuint w, nint l, uint flags, uint ms, out nuint result);
        [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint h, int attr, out Native.RECT v, int size);

        // A top-level window of this process with the class name (the service's overlay windows)
        public static nint Own(string cls)
        {
            for (nint h = FindWindowEx(0, 0, cls, null); h != 0; h = FindWindowEx(0, h, cls, null))
                if (Native.GetWindowThreadProcessId(h, out var pid) != 0 && pid == Environment.ProcessId) return h;
            return 0;
        }

        public static Rect WindowRect(nint h) { Native.GetWindowRect(h, out var r); return new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top); }

        // DWMWA_EXTENDED_FRAME_BOUNDS, the rectangle the ring surrounds
        public static Rect Frame(nint h)
        {
            DwmGetWindowAttribute(h, 9, out var r, sizeof(Native.RECT));
            return new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        public static nint FocusOf(nint top)
        {
            var gti = new GuiThreadInfo { Size = (uint)sizeof(GuiThreadInfo) };
            return GetGUIThreadInfo(Native.GetWindowThreadProcessId(top, out _), ref gti) && gti.Focus != 0 ? gti.Focus : top;
        }

        public static int TextLength(nint h) => SendMessageTimeout(h, 0x000E /*WM_GETTEXTLENGTH*/, 0, 0, 2, 1000, out var r) != 0 ? (int)r : -1;

        public static bool ImeOpen(nint ime) => SendMessageTimeout(ime, WM_IME_CONTROL, IMC_GETOPENSTATUS, 0, 2, 1000, out var r) != 0 && r != 0;

        // True when the open status is now the requested one
        public static bool SetImeOpen(nint ime, bool open)
        {
            SendMessageTimeout(ime, WM_IME_CONTROL, IMC_SETOPENSTATUS, open ? 1 : 0, 2, 1000, out _);
            Thread.Sleep(100);
            return ImeOpen(ime) == open;
        }
    }
}
