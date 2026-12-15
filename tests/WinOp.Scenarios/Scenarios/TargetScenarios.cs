namespace WinOp.Scenarios;

// Checks the targets themselves, without the WinOp service (tag `targets`)
static class TargetScenarios
{
    public static Scenario[] All => [new("targets", ["targets", "framework"], Run)];

    static readonly string[] StandardParts = ["singleLine", "multiLine", "incrementButton", "counterLabel", "itemList", "slider", "sliderThumb"];

    // special has no standard screen: each mode is started once. hang gets a long delay so it still answers WM_CLOSE
    static readonly string[][] SpecialModes =
    [
        ["--mode", "classic"], ["--mode", "big", "--rows", "300"], ["--mode", "hang", "--delay", "60", "--hang", "1"],
        ["--mode", "occluder"], ["--mode", "extras"],
    ];

    static void Run(Context ctx)
    {
        if (ctx.Targets.Count == 0) { ctx.Check("targets", false, "no target.json in the targets folder"); return; }
        foreach (var m in ctx.Targets)
        {
            if (m.SkipReason("targets") is { } reason) { ctx.Skip($"targets {m.Name}", reason); continue; }
            if (m.Standard) One(ctx, m, m.Name, []);
            else foreach (var mode in SpecialModes) One(ctx, m, $"{m.Name}/{mode[1]}", mode);
        }
    }

    static string? previous; // the target checked before this one, in this run

    static string Describe(nint h, uint targetPid)
    {
        if (h == 0) return "0";
        Native.GetWindowThreadProcessId(h, out var pid);
        var owner = pid == targetPid ? "target" : pid == Environment.ProcessId ? "tests" : "other";
        return $"{h}({Native.ClassOf(h)},{owner})";
    }

    static void One(Context ctx, TargetManifest m, string label, string[] extra)
    {
        var name = $"targets {label}";
        var foreground = Native.GetForegroundWindow();
        using var t = ctx.Start(m, extra: extra);
        TargetState s;
        var ready = System.Diagnostics.Stopwatch.StartNew();
        try { s = t.WaitReady(); ready.Restart(); }
        catch (TimeoutException e) { ctx.Check($"{name} ready", false, e.Message); return; }
        ctx.Check($"{name} ready", true, $"seq={s.Seq}");
        ctx.Check($"{name} protocol", s.Protocol == 1, $"protocol={s.Protocol}");
        Native.GetWindowThreadProcessId(s.Hwnd, out var owner);
        if (m.SkipReason("targets-owner") is { } ownerReason) ctx.Skip($"{name} pid/hwnd", ownerReason);
        else ctx.Check($"{name} pid/hwnd", Native.IsWindow(s.Hwnd) && owner == s.Pid, $"pid={s.Pid} hwnd={s.Hwnd} owner={owner}");

        if (m.Standard)
        {
            ctx.Check($"{name} initial state",
                s.Str("singleLine") == "" && s.Str("multiLine") == "" && s.Num("counter") == 0 && s.Num("listTop") == 0 && s.Num("slider") == 0,
                $"counter={s.Num("counter")} listTop={s.Num("listTop")} slider={s.Num("slider")}");
            if (!s.HasRects) ctx.Skip($"{name} rects", "the target reports rects=null");
            else
            {
                Native.GetWindowRect(s.Hwnd, out var w);
                var outside = StandardParts.Where(p => s.RectOf(p) is not { } r
                    || r.W <= 0 || r.H <= 0 || r.X < w.Left || r.Y < w.Top || r.X + r.W > w.Right || r.Y + r.H > w.Bottom).ToArray();
                ctx.Check($"{name} rects inside the window", outside.Length == 0,
                    outside.Length == 0 ? "" : $"window=({w.Left},{w.Top},{w.Right - w.Left},{w.Bottom - w.Top}) bad={string.Join(',', outside)}");
            }
        }

        // Only compares handles; a window we did not start is neither named nor printed
        if (m.SkipReason("targets-foreground") is { } fgReason) ctx.Skip($"{name} foreground unchanged", fgReason);
        else
        {
            var after = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(after, out var afterPid);
            // Fails only when the target took the foreground. Another process's window may come forward on its own: on CI, Windows
            // brings the runner's terminal back after the previous target (uwp) closed, in 5 of 9 runs (before = a window with no class)
            // On a change, what winop-ui-targets asked for: both handles, their class and owner (this target, this test process or another;
            // no title), how long after ready, and the target before
            ctx.Check($"{name} foreground unchanged", after == foreground || afterPid != s.Pid, after == foreground ? "" :
                $"before={Describe(foreground, s.Pid)} after={Describe(after, s.Pid)} msAfterReady={ready.ElapsedMilliseconds} previousTarget={previous ?? "none"}");
        }
        previous = label;
        ctx.Check($"{name} closes on WM_CLOSE within 3 s", t.Close());
    }
}
