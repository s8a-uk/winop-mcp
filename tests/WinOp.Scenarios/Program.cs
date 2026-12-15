using WinOp.Scenarios;

// WinOpScenarios.exe [--targets <dir>] [--frameworks a,b] [--only tag,...] [--uia-wait-ms <n>] [--report <file>] [--list]
// Tag "framework": the scenarios run once per selected standard target (how each framework's app is read and operated); the rest use one main or special target
string? targetsDir = null, report = null;
string[]? frameworks = null, only = null;
int? uiaWaitMs = null;
var list = false;
var ok = true;
for (var i = 0; i < args.Length && ok; i++)
{
    string? Next() => i + 1 < args.Length ? args[++i] : null;
    switch (args[i])
    {
        case "--targets": ok = (targetsDir = Next()) != null; break;
        case "--frameworks": ok = (frameworks = Next()?.Split(',', StringSplitOptions.RemoveEmptyEntries)) != null; break;
        case "--only": ok = (only = Next()?.Split(',', StringSplitOptions.RemoveEmptyEntries)) != null; break;
        case "--uia-wait-ms": ok = int.TryParse(Next(), out var w) && w > 0; uiaWaitMs = w; break;
        case "--report": ok = (report = Next()) != null; break;
        case "--list": list = true; break;
        default: ok = false; break;
    }
}
if (!ok)
{
    Console.Error.WriteLine("usage: WinOpScenarios [--targets <dir>] [--frameworks a,b] [--only tag,...] [--uia-wait-ms <n>] [--report <file>] [--list]");
    return 255; // not a failure count
}

Scenario[] scenarios = [.. TargetScenarios.All, .. ReadScenarios.All, .. InputScenarios.All];
if (list)
{
    foreach (var s in scenarios) Console.WriteLine($"{s.Name} [{string.Join(',', s.Tags)}]");
    return 0;
}

using var reportWriter = report == null ? null : new StreamWriter(report, append: true);
var runner = new Runner(reportWriter);
var ctx = new Context(runner, TargetHost.Load(targetsDir ?? Path.Combine(AppContext.BaseDirectory, "targets")), frameworks, uiaWaitMs,
                      Path.Combine(AppContext.BaseDirectory, "run"));
runner.Run(Runner.Select(scenarios, only), ctx);
return runner.Failed;
