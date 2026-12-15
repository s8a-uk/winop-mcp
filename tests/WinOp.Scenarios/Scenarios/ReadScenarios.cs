using System.Diagnostics;
using System.Runtime.InteropServices;
using WinOp.Core;
using WinOp.Core.Contract;
using WinOp.Services;

namespace WinOp.Scenarios;

// Read services (tag `read`; `abandon` runs only with --only abandon --uia-wait-ms 400)
static partial class ReadScenarios
{
    public static Scenario[] All =>
    [
        new("selfcheck", ["read"], SelfCheck),
        new("status", ["read"], Status),
        new("list-windows", ["read"], ListWindows),
        new("snapshot-standard", ["read", "framework"], SnapshotStandard),
        new("snapshot-classic", ["read"], SnapshotClassic),
        new("dropdown-leak", ["read"], DropdownLeak),
        new("big-limits", ["read"], BigLimits),
        new("chromeclass-notice", ["read"], ChromeNotice),
        new("hang", ["read"], Hang),
        new("abandon", ["abandon"], Abandon),
        new("readback-hang", ["read"], ReadBackHang),
        new("stale-ref", ["read"], StaleRef),
        new("screenshot", ["read", "framework"], Screenshot),
        new("screenshot-minimized", ["read"], ScreenshotMinimized),
        new("invoke", ["read", "framework"], Invoke),
        new("invoke-modal", ["read"], InvokeModal),
        new("set-value", ["read", "framework"], SetValue),
        new("minimized-uia", ["read"], MinimizedUia),
        new("errors", ["read"], Errors),
    ];

    static readonly string[] Parts = ["singleLine", "multiLine", "incrementButton", "counterLabel", "itemList", "slider"];
    static readonly string[] Classic = ["--mode", "classic"], Extras = ["--mode", "extras"];

    // ---- helpers

    // Each selected standard target in turn; a failure in one target does not stop the others. uia: the scenario needs refs (skipped where UIA sees no parts)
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

    // One standard target for the scenarios that need only one (Context.Main)
    static void WithMain(Context ctx, string scenario, Action<TargetManifest, RunningTarget, TargetState> body)
    {
        if (ctx.Main is not { } m) { ctx.Skip(scenario, "no standard target with UIA selected"); return; }
        if (m.SkipReason(scenario) is { } reason) { ctx.Skip($"{scenario} {m.Name}", reason); return; }
        using var t = ctx.Start(m);
        body(m, t, t.WaitReady());
    }

    static void WithSpecial(Context ctx, string scenario, string[] mode, Action<TargetManifest, RunningTarget, TargetState> body)
    {
        if (ctx.Find("special") is not { } m) { ctx.Skip(scenario, "special target not selected"); return; }
        if (m.SkipReason(scenario) is { } reason) { ctx.Skip(scenario, reason); return; }
        using var t = ctx.Start(m, extra: mode);
        body(m, t, t.WaitReady());
    }

    static SnapshotLine.Element? Elem(SnapshotResult r, string automationId) => PartFinder.Find(r, automationId);

    static string Need(SnapshotResult r, string automationId) =>
        Elem(r, automationId)?.Ref ?? throw new InvalidOperationException($"no element with id={automationId}");

    static int RefNo(string @ref) => int.Parse(@ref.AsSpan(1));

    static ErrorCode? Code(Action a)
    {
        try { a(); return null; }
        catch (WinOpException e) { return e.Code; }
    }

    static string Head(SnapshotResult r) => $"elements={r.Elements} rejected={r.Rejected} truncated={SnapshotFormat.TruncName(r.Truncated)} ms={r.Ms}";

    static void Until(Func<bool> cond, int timeoutMs, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!cond())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException($"no {what} within {timeoutMs} ms");
            Thread.Sleep(50);
        }
    }

    static void Minimize(nint hwnd)
    {
        W.ShowWindow(hwnd, W.SW_SHOWMINNOACTIVE);
        Until(() => W.IsIconic(hwnd), 3000, "minimized window");
    }

    // ---- scenarios

    // COM (UIA), WinRT (D3D / capture interop) from the separate Services assembly under NativeAOT
    static void SelfCheck(Context ctx)
    {
        var r = WinOpService.SelfCheck();
        ctx.Check("selfcheck", r.Ok, string.Join(" | ", r.Lines));
    }

    static void Status(Context ctx)
    {
        var s = ctx.Service.Status();
        var primary = s.Monitors.Count(m => m.Primary);
        // The level this run is expected at (CI runs the same scenarios at each: tests/verify.ps1 -Integrity); a normal desktop run is medium
        var want = Environment.GetEnvironmentVariable("WINOP_EXPECT_INTEGRITY") ?? "medium";
        ctx.Check("status", s.Integrity == want && !s.UiAccess && s.Monitors.Count >= 1 && primary == 1 && s.Monitors.All(m => m.Dpi > 0),
            $"integrity={s.Integrity} uiAccess={s.UiAccess} elevation={s.ElevationType} desktop={s.InputDesktop} monitors={s.Monitors.Count} primary={primary} dpi={string.Join(',', s.Monitors.Select(m => m.Dpi))}");
    }

    // Only our own row is looked at; other windows are neither counted nor printed
    static void ListWindows(Context ctx) => WithMain(ctx, "list-windows", (m, t, s) =>
    {
        var title = $"WinOp Test Target - {m.Framework}";
        var row = ctx.Service.ListWindows().FirstOrDefault(w => w.Hwnd == s.Hwnd);
        ctx.Check($"list-windows {m.Name} row", row != null && row.FullAccess && !row.AccessAssumed && row.Title == title && row.Pid == s.Pid && row.State == WindowState.Normal,
            row == null ? "no row" : $"title=\"{row.Title}\" state={row.State} integrity={row.Integrity} full={row.FullAccess} line={WindowListFormat.Line(row)}");
        Minimize(s.Hwnd);
        row = ctx.Service.ListWindows().FirstOrDefault(w => w.Hwnd == s.Hwnd);
        ctx.Check($"list-windows {m.Name} minimized", row?.State == WindowState.Minimized, $"state={row?.State}");
    });

    // The six parts by AutomationId; the type and name of each part is printed for the record
    static void SnapshotStandard(Context ctx) => ForStandard(ctx, "snapshot-standard", (m, t, s) =>
    {
        var r = ctx.Service.Snapshot(s.Hwnd);
        var missing = Parts.Where(p => Elem(r, m.Id(p)) == null).ToArray();
        ctx.Check($"snapshot-standard {m.Name}", !r.Limited && missing.Length == 0 && r.Rejected == 0 && r.Truncated == Truncation.None,
            $"{Head(r)}{(missing.Length == 0 ? "" : " missing=" + string.Join(',', missing))}");
        Console.WriteLine($"info snapshot-standard {m.Name}: " + string.Join(" ", Parts.Select(p => Elem(r, m.Id(p)) is { } e
            ? $"{p}={SnapshotFormat.ControlTypeName(e.Info.ControlType)}\"{e.Info.Name}\"" : $"{p}=-")));
    }, uia: true);

    static void SnapshotClassic(Context ctx) => WithSpecial(ctx, "snapshot-classic", Classic, (m, t, s) =>
    {
        var r = ctx.Service.Snapshot(s.Hwnd);
        var text = SnapshotFormat.Render(r);
        var lines = text.Split('\n');
        void Has(string what, bool ok) => ctx.Check($"snapshot-classic {what}", ok);
        ctx.Check("snapshot-classic read", !r.Limited && r.Elements > 0, Head(r));
        Has("plain edit value", Elem(r, "101")?.Info.Value == "plain-text");
        Has("password without value", Elem(r, "102") is { Info: { Password: true, Value: null } } && !text.Contains("secret-123"));
        Has("hidden edit absent", Elem(r, "105") == null && !text.Contains("hidden-text"));
        Has("tree tv-root collapsed", lines.Any(l => l.Trim() == "tv-root [collapsed]") && lines.Any(l => l.Trim() == "tv-child"));
        Has("combo items", text.Contains("win32: items=2 selected=0: \"combo-a\" | \"combo-b\""));
        Has("owner-draw itemData", text.Contains("itemData=2001 | 2002"));
        Has("winforms combo", text.Contains("win32: items=2 selected=0: \"wf-a\" | \"wf-b\""));
        Has("winforms tree", lines.Any(l => l.Trim() == "wf-root [collapsed]") && lines.Any(l => l.Trim() == "wf-child"));
        // Whole numbers only: the digits also occur inside hwnd values (e.g. hwnd=38800126)
        Has("no internal item data", !System.Text.RegularExpressions.Regex.IsMatch(text, @"(?<!\d)[45678]001(?!\d)"));
        Thread.Sleep(300); // the target writes its state every 100 ms
        var st = t.TryRead();
        ctx.Check("snapshot-classic tree still collapsed", st?.Bool("treeExpanded") == false, $"treeExpanded={st?.Bool("treeExpanded")}");
    });

    // An open v5-era drop-down makes UIA leak into the desktop; the safe walk must keep only our pid and reject the leak
    static void DropdownLeak(Context ctx) => WithSpecial(ctx, "dropdown-leak", Classic, (m, t, s) =>
    {
        var combo = (nint)(Elem(ctx.Service.Snapshot(s.Hwnd), "wfcombo")?.Info.Hwnd ?? throw new InvalidOperationException("no wfcombo hwnd"));
        W.SendMessageTimeout(combo, W.CB_SHOWDROPDOWN, 1, 0, 2, 2000, out _);
        try
        {
            t.WaitFor(x => x.Bool("comboDropped") == true, 3000, "comboDropped=true");
            var r = ctx.Service.Snapshot(s.Hwnd);
            var foreign = r.Lines.OfType<SnapshotLine.Element>().Count(e => e.Info.Hwnd != 0 && Native.GetWindowThreadProcessId((nint)e.Info.Hwnd, out var p) != 0 && p != s.Pid);
            ctx.Check("dropdown-leak", foreign == 0 && r.Rejected == 1, $"{Head(r)} foreignHwnds={foreign}");
        }
        finally
        {
            W.SendMessageTimeout(combo, W.CB_SHOWDROPDOWN, 0, 0, 2, 2000, out _);
            t.WaitFor(x => x.Bool("comboDropped") == false, 3000, "comboDropped=false");
        }
    });

    static void BigLimits(Context ctx) => WithSpecial(ctx, "big-limits", ["--mode", "big", "--rows", "300"], (m, t, s) =>
    {
        var r = ctx.Service.Snapshot(s.Hwnd, maxElements: 50);
        ctx.Check("big-limits max_elements", r.Elements == 50 && r.Truncated == Truncation.MaxElements, Head(r));
        ctx.Check("big-limits combo 500 of 600", SnapshotFormat.Render(r).Contains("(truncated: first 500 of 600)"));
        r = ctx.Service.Snapshot(s.Hwnd, deadlineMs: 1);
        ctx.Check("big-limits deadline", r.Truncated == Truncation.Deadline, Head(r));
    });

    // Only the class name is Chromium's; checks the notice path, not Chromium itself
    static void ChromeNotice(Context ctx)
    {
        if (ctx.Find("win32-chromeclass") is not { } m) { ctx.Skip("chromeclass-notice", "win32-chromeclass not selected"); return; }
        using var t = ctx.Start(m);
        var s = t.WaitReady();
        var r1 = ctx.Service.Snapshot(s.Hwnd);
        var r2 = ctx.Service.Snapshot(s.Hwnd);
        var line3 = SnapshotFormat.Render(r1).Split('\n')[2];
        ctx.Check("chromeclass-notice", r1.ChromiumNotice && line3 == SnapshotFormat.ChromiumNotice && !r2.ChromiumNotice && !SnapshotFormat.Render(r2).Contains(SnapshotFormat.ChromiumNotice),
            $"first: {Head(r1)} notice={r1.ChromiumNotice}; second: {Head(r2)} notice={r2.ChromiumNotice}");
    }

    // hang --delay 3 --hang 15 hangs the UI thread 3 s after it is ready
    static void Hang(Context ctx) => WithSpecial(ctx, "hang", ["--mode", "hang", "--delay", "3", "--hang", "15"], (m, t, s) =>
    {
        var ready = Stopwatch.StartNew();
        var r = ctx.Service.Snapshot(s.Hwnd);
        ctx.Check("hang before", r.Elements > 0 && ready.ElapsedMilliseconds < 3000, $"{Head(r)} at={ready.ElapsedMilliseconds}ms");
        using var other = ctx.Start(m, 600, 100, Extras);
        var os = other.WaitReady();
        Thread.Sleep((int)Math.Max(0, 10_500 - ready.ElapsedMilliseconds)); // 7.5 s into the hang
        var sw = Stopwatch.StartNew();
        var code = Code(() => ctx.Service.Snapshot(s.Hwnd));
        ctx.Check("hang hung_window", code == ErrorCode.HungWindow, $"code={code} ms={sw.ElapsedMilliseconds}");
        var o = ctx.Service.Snapshot(os.Hwnd);
        ctx.Check("hang other target", o.Elements > 0, Head(o));
    });

    // With --uia-wait-ms 400: a call into the target right after it hangs abandons the UIA thread; the next call gets a new thread and higher refs
    static void Abandon(Context ctx) => WithSpecial(ctx, "abandon", ["--mode", "hang", "--delay", "3", "--hang", "15"], (m, t, s) =>
    {
        var ready = Stopwatch.StartNew();
        using var other = ctx.Start(m, 600, 100, Extras);
        var os = other.WaitReady();
        var before = ctx.Service.Snapshot(os.Hwnd);
        var maxBefore = before.Lines.OfType<SnapshotLine.Element>().Max(e => RefNo(e.Ref));
        ctx.Check("abandon other before", before.Elements > 0 && ready.ElapsedMilliseconds < 3000, $"{Head(before)} at={ready.ElapsedMilliseconds}ms");
        Thread.Sleep((int)Math.Max(0, 3_500 - ready.ElapsedMilliseconds)); // 0.5 s into the hang: not yet IsHungAppWindow
        var sw = Stopwatch.StartNew();
        var code = Code(() => ctx.Service.Snapshot(s.Hwnd));
        ctx.Check("abandon timeout", code == ErrorCode.Timeout, $"code={code} ms={sw.ElapsedMilliseconds}");
        var after = ctx.Service.Snapshot(os.Hwnd);
        var minAfter = after.Lines.OfType<SnapshotLine.Element>().Min(e => RefNo(e.Ref));
        ctx.Check("abandon next snapshot", after.Elements > 0 && minAfter > maxBefore, $"{Head(after)} refsBefore<=e{maxBefore} refsAfter>=e{minAfter}");
    });

    // A type_text read-back that times out (the target hangs on the typed '!') only gives up its own wait: refs of other windows stay valid
    static void ReadBackHang(Context ctx) => WithSpecial(ctx, "readback-hang", ["--mode", "hang", "--delay", "60", "--hang", "8"], (m, t, s) =>
    {
        using var other = ctx.Start(m, 600, 100, Extras);
        var os = other.WaitReady();
        var press = Need(ctx.Service.Snapshot(os.Hwnd), "press");
        Runner.Retry(() => ctx.Service.Click(new PointTarget.ByRef(Need(ctx.Service.Snapshot(s.Hwnd), "hangbox"))));
        var sw = Stopwatch.StartNew();
        var r = Runner.Retry(() => ctx.Service.TypeText(s.Hwnd, "a!"));
        var typeMs = sw.ElapsedMilliseconds;
        var code = Code(() => ctx.Service.Invoke(press));
        var pressed = code == null ? other.WaitFor(x => x.Num("pressed") == 1, 3000, "pressed=1").Num("pressed") : 0;
        ctx.Check("readback-hang", r.Sent == 2 && r.Landed == null && code == null && pressed == 1, $"typeMs={typeMs} landed={(r.Landed?.ToString() ?? "null")} invokeOtherRef={code?.ToString() ?? "ok"} pressed={pressed}");
    });

    static void StaleRef(Context ctx) => WithMain(ctx, "stale-ref", (m, t, s) =>
    {
        var old = Need(ctx.Service.Snapshot(s.Hwnd), m.Id("incrementButton"));
        var fresh = Need(ctx.Service.Snapshot(s.Hwnd), m.Id("incrementButton"));
        var code = Code(() => ctx.Service.Invoke(old));
        ctx.Check($"stale-ref {m.Name}", code == ErrorCode.StaleElement && old != fresh, $"old={old} new={fresh} code={code}");
    });

    static (int W, int H) PngSize(byte[] png) =>
        (png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19], png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23]);

    static void Screenshot(Context ctx) => ForStandard(ctx, "screenshot", (m, t, s) =>
    {
        var f = W.Frame(s.Hwnd);
        var r = ctx.Service.Screenshot(s.Hwnd);
        ctx.Check($"screenshot {m.Name} frame size", r.Width == f.W && r.Height == f.H && PngSize(r.Png) == (r.Width, r.Height) && r.Scale == 1
            && r.Origin == new ScreenPoint(f.X, f.Y) && !r.AllBlack && !r.MinimizedProcedure,
            $"image={r.Width}x{r.Height} frame={f.W}x{f.H} origin=({r.Origin.X},{r.Origin.Y}) scale={r.Scale} allBlack={r.AllBlack} id={r.CaptureId}");
        r = ctx.Service.Screenshot(s.Hwnd, 320);
        ctx.Check($"screenshot {m.Name} 320", Math.Max(r.Width, r.Height) == 320 && PngSize(r.Png) == (r.Width, r.Height) && r.Scale < 1,
            $"image={r.Width}x{r.Height} scale={r.Scale}");
        W.ShowWindow(s.Hwnd, W.SW_HIDE);
        try { var code = Code(() => ctx.Service.Screenshot(s.Hwnd)); ctx.Check($"screenshot {m.Name} hidden", code == ErrorCode.NotSupported, $"code={code}"); }
        finally { W.ShowWindow(s.Hwnd, W.SW_SHOWNOACTIVATE); }
    });

    static void ScreenshotMinimized(Context ctx) => WithMain(ctx, "screenshot-minimized", (m, t, s) =>
    {
        Minimize(s.Hwnd);
        var ex = W.GetWindowLongPtr(s.Hwnd, W.GWL_EXSTYLE);
        var r = ctx.Service.Screenshot(s.Hwnd);
        var exAfter = W.GetWindowLongPtr(s.Hwnd, W.GWL_EXSTYLE);
        ctx.Check($"screenshot-minimized {m.Name}", r.MinimizedProcedure && r.Width > 300 && W.IsIconic(s.Hwnd) && ex == exAfter && !r.AllBlack,
            $"image={r.Width}x{r.Height} procedure={r.MinimizedProcedure} iconic={W.IsIconic(s.Hwnd)} exstyle=0x{ex:X}->0x{exAfter:X}");
    });

    static void Invoke(Context ctx) => ForStandard(ctx, "invoke", (m, t, s) =>
    {
        var fg = Native.GetForegroundWindow();
        var button = Need(ctx.Service.Snapshot(s.Hwnd), m.Id("incrementButton"));
        var c0 = s.Num("counter");
        ctx.Service.Invoke(button);
        var st = t.WaitFor(x => x.Num("counter") == c0 + 1, 3000, "counter+1");
        var now = Native.GetForegroundWindow();
        ctx.Check($"invoke {m.Name}", true, $"counter={st.Num("counter")}");
        if (m.SkipReason("invoke-foreground") is { } reason) ctx.Skip($"invoke-foreground {m.Name}", reason);
        else ctx.Check($"invoke-foreground {m.Name}", now == fg, $"unchanged={now == fg} targetBecameForeground={now == s.Hwnd}");
    }, uia: true);

    // A modal opened by Invoke returns timeout after about 3 s (UIA transaction timeout). The test closes the box
    static void InvokeModal(Context ctx) => WithSpecial(ctx, "invoke-modal", Extras, (m, t, s) =>
    {
        var button = Need(ctx.Service.Snapshot(s.Hwnd), "openModal");
        var sw = Stopwatch.StartNew();
        var code = Code(() => ctx.Service.Invoke(button));
        var ms = sw.ElapsedMilliseconds;
        try
        {
            var st = t.WaitFor(x => x.Bool("modalOpen") == true, 3000, "modalOpen=true");
            ctx.Check("invoke-modal", code == ErrorCode.Timeout && ms is >= 2000 and <= 5000, $"code={code} ms={ms} modalOpen={st.Bool("modalOpen")}");
            // A #32770 dialog of our own target (an earlier version returned internal / ArgumentException 0x80070057 on such a dialog)
            var dlg = W.FindWindow("#32770", "WinOp Test Target - modal");
            string shot;
            var f = W.Frame(dlg);
            try { var r = ctx.Service.Screenshot(dlg); shot = $"image={r.Width}x{r.Height} frame={f.W}x{f.H} origin=({r.Origin.X},{r.Origin.Y}) frameAt=({f.X},{f.Y}) allBlack={r.AllBlack} sameSize={PngSize(r.Png) == (r.Width, r.Height) && (r.Width, r.Height) == (f.W, f.H) && r.Origin == new ScreenPoint(f.X, f.Y) && !r.AllBlack}"; }
            catch (Exception e) { shot = $"{e.GetType().Name} 0x{e.HResult:X8} {e.Message}"; }
            ctx.Check("invoke-modal screenshot #32770", shot.EndsWith("sameSize=True"), shot);
        }
        finally
        {
            var box = W.FindWindow("#32770", "WinOp Test Target - modal");
            if (box != 0 && Native.GetWindowThreadProcessId(box, out var pid) != 0 && pid == s.Pid) Native.PostMessage(box, Native.WM_CLOSE, 0, 0);
            t.WaitFor(x => x.Bool("modalOpen") == false, 5000, "modalOpen=false");
        }
    });


    static void SetValue(Context ctx)
    {
        const string text = "セット値 😀";
        ForStandard(ctx, "set-value", (m, t, s) =>
        {
            var r = ctx.Service.Snapshot(s.Hwnd);
            var v = ctx.Service.SetValue(Need(r, m.Id("singleLine")), text);
            var st = t.WaitFor(x => x.Str("singleLine") == text, 3000, "singleLine set");
            ctx.Check($"set-value {m.Name}", v.Value == text, $"readBack={(v.Value == text ? "same" : v.Value == null ? "null" : $"different ({string.Join(',', v.Value.Select(c => ((int)c).ToString("x4")))}) snapshotSame={Elem(ctx.Service.Snapshot(s.Hwnd), m.Id("singleLine"))?.Info.Value == text}")}");
            // A button usually has no ValuePattern (not_supported). Qt gives its widgets one; then set_value must not have changed the
            // button or pressed it (framework nature, not a fault): the name stays and the counter does not move
            var c0 = t.TryRead()?.Num("counter");
            var code = Code(() => ctx.Service.SetValue(Need(r, m.Id("incrementButton")), "x"));
            var after = Elem(ctx.Service.Snapshot(s.Hwnd), m.Id("incrementButton"));
            var harmless = code == null && after?.Info.Name == "Increment" && t.TryRead()?.Num("counter") == c0;
            ctx.Check($"set-value {m.Name} button", code == ErrorCode.NotSupported || harmless, $"code={code} name={after?.Info.Name} counter={c0}->{t.TryRead()?.Num("counter")}");
        }, uia: true);
        WithSpecial(ctx, "set-value", Classic, (m, t, s) =>
        {
            var v = ctx.Service.SetValue(Need(ctx.Service.Snapshot(s.Hwnd), "102"), "pw-new");
            ctx.Check("set-value classic password", v.Value == null);
        });
    }

    static void MinimizedUia(Context ctx) => WithMain(ctx, "minimized-uia", (m, t, s) =>
    {
        Minimize(s.Hwnd);
        var r = ctx.Service.Snapshot(s.Hwnd);
        ctx.Check($"minimized-uia {m.Name} snapshot", r.Elements > 0 && Elem(r, m.Id("singleLine")) != null && W.IsIconic(s.Hwnd), Head(r));
        ctx.Service.SetValue(Need(r, m.Id("singleLine")), "最小化テスト");
        t.WaitFor(x => x.Str("singleLine") == "最小化テスト", 3000, "singleLine set");
        ctx.Check($"minimized-uia {m.Name} set_value", W.IsIconic(s.Hwnd));
        var c0 = t.TryRead()?.Num("counter");
        ctx.Service.Invoke(Need(r, m.Id("incrementButton")));
        t.WaitFor(x => x.Num("counter") == c0 + 1, 3000, "counter+1");
        ctx.Check($"minimized-uia {m.Name} invoke", W.IsIconic(s.Hwnd));
    });

    static void Errors(Context ctx)
    {
        var a = Code(() => ctx.Service.Snapshot(1));
        var b = Code(() => ctx.Service.Screenshot(1));
        ctx.Check("errors window_not_found", a == ErrorCode.WindowNotFound && b == ErrorCode.WindowNotFound, $"snapshot={a} screenshot={b}");
    }

    // Win32 used only by these scenarios
    static partial class W
    {
        public const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7, GWL_EXSTYLE = -20;
        public const uint CB_SHOWDROPDOWN = 0x14F;

        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShowWindow(nint h, int cmd);
        [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsIconic(nint h);
        [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static partial nint GetWindowLongPtr(nint h, int i);
        [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindow(string? cls, string? title);
        [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] public static partial nint SendMessageTimeout(nint h, uint msg, nuint w, nint l, uint flags, uint ms, out nuint result);
        [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint h, int attr, out Native.RECT v, int size);

        // DWMWA_EXTENDED_FRAME_BOUNDS, the rectangle the service captures
        public static Rect Frame(nint h)
        {
            DwmGetWindowAttribute(h, 9, out var r, Marshal.SizeOf<Native.RECT>());
            return new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }
    }
}
