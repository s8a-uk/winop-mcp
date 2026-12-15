using WinOp.Core.Contract;
using WinOp.Services;

namespace WinOp.Scenarios;

sealed record Scenario(string Name, string[] Tags, Action<Context> Body);

// Prints one PASS / FAIL / SKIP line per check (and appends it to the report). The exit code is the number of failures
sealed class Runner(TextWriter? report)
{
    // Tags that run only when named in --only (abandon needs --uia-wait-ms)
    static readonly string[] ExplicitOnly = ["abandon"];

    int passed, failed, skipped;
    public int Failed => failed;

    public static IEnumerable<Scenario> Select(IEnumerable<Scenario> all, string[]? only) =>
        only == null ? all.Where(s => !s.Tags.Any(ExplicitOnly.Contains)) : all.Where(s => s.Tags.Any(only.Contains) || only.Contains(s.Name)); // a tag or a scenario name

    public void Check(string name, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Write($"{(ok ? "PASS" : "FAIL")} {name}{(detail == "" ? "" : " " + detail)}");
    }

    public void Skip(string name, string reason)
    {
        skipped++;
        Write($"SKIP {name} ({reason})");
    }

    public void Write(string line)
    {
        Console.WriteLine(line);
        report?.WriteLine(line);
        report?.Flush();
    }

    public void Run(IEnumerable<Scenario> scenarios, Context ctx)
    {
        foreach (var s in scenarios)
        {
            try { s.Body(ctx); }
            catch (Exception e) { Check(s.Name, false, $"{e.GetType().Name}: {e.Message}"); }
            finally { ctx.ResetSignal(); }
        }
        Write($"passed={passed} failed={failed} skipped={skipped}");
    }

    // Input refused because of user activity or a fight over the foreground: wait 1.5 s and retry, 3 attempts in all.
    // Not for scenarios that drive ScriptedSignal
    public static T Retry<T>(Func<T> op)
    {
        for (var i = 1; ; i++)
            try { return op(); }
            catch (WinOpException e) when (i < 3 && e.Code is ErrorCode.UserActive or ErrorCode.ForegroundDenied) { Thread.Sleep(1500); }
    }

    public static void Retry(Action op) => Retry(() => { op(); return 0; });
}

// What a scenario body gets: the checks, the selected targets, the service (created on first use) and the scripted signal
sealed class Context
{
    readonly Runner runner;
    readonly int? uiaWaitMs;
    readonly string runDir;
    WinOpService? service;

    public Context(Runner runner, List<TargetManifest> manifests, string[]? frameworks, int? uiaWaitMs, string runDir)
    {
        this.runner = runner;
        this.uiaWaitMs = uiaWaitMs;
        this.runDir = runDir;
        Targets = frameworks == null ? manifests : [.. manifests.Where(m => frameworks.Contains(m.Name))];
        if (frameworks?.Except(manifests.Select(m => m.Name)).ToArray() is [_, ..] unknown)
            runner.Check("frameworks", false, $"no target.json for: {string.Join(',', unknown)}");
    }

    public IReadOnlyList<TargetManifest> Targets { get; }
    public IEnumerable<TargetManifest> Standard => Targets.Where(m => m.Standard);
    public TargetManifest? Find(string name) => Targets.FirstOrDefault(m => m.Name == name);
    // The standard target for scenarios that need only one: winforms if selected, else the first whose parts UIA sees (they use refs)
    public TargetManifest? Main => Find("winforms") ?? Standard.FirstOrDefault(m => m.NoUia == null);

    // Set when the service wires its hooks (InitInput), so reading it creates the service
    public ScriptedSignal? Signal { get { _ = Service; return signal; } }
    ScriptedSignal? signal;
    public void ResetSignal() => signal?.Reset(); // without creating the service

    public WinOpService Service => service ??= new WinOpService(uiaWaitMs is int w
        ? new ServiceOptions { Log = Log, UiaWaitMs = w, UserSignalFilter = Wrap }
        : new ServiceOptions { Log = Log, UserSignalFilter = Wrap });

    IUserSignal Wrap(IUserSignal real) => signal = new ScriptedSignal(real);
    void Log(string line) => Console.WriteLine($"log  {line}");

    public RunningTarget Start(TargetManifest m, int x = 100, int y = 100, params string[] extra) => TargetHost.Start(m, runDir, x, y, extra);

    public void Check(string name, bool ok, string detail = "") => runner.Check(name, ok, detail);
    public void Skip(string name, string reason) => runner.Skip(name, reason);
}
