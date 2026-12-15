using System.Net.NetworkInformation;
using WinOp;
using WinOp.Core;
using WinOp.Services;

// This is a Windows-subsystem exe (no console at logon), so output meant for the screen is written after re-attaching to the parent console
switch (StartupArgs.Parse(args))
{
    case StartupArgs.Command.Version:
        Cli.Attach();
        Console.WriteLine(App.Version);
        return 0;
    // Self-check before startup: own token, the UIA root element and a D3D device. A uiAccess exe's stdout does not reach the parent, so it is also written to a file
    case StartupArgs.Command.SelfCheck:
    {
        Cli.Attach();
        var check = WinOpService.SelfCheck();
        var text = string.Join("\n", [$"version {App.Version}", .. check.Lines]) + "\n";
        Console.Write(text);
        try
        {
            var logDir = Path.Combine(Paths.Root, "log");
            Directory.CreateDirectory(logDir);
            File.WriteAllText(Path.Combine(logDir, "selfcheck.txt"), text);
        }
        catch { }
        return check.Ok ? 0 : 1;
    }
    case StartupArgs.Command.Usage:
        Cli.Attach();
        Console.Error.WriteLine(StartupArgs.UsageText);
        return 2;
    case StartupArgs.Command.Serve serve:
        Serve(serve.Port, serve.LocalOnly);
        return 0;
    default:
        throw new InvalidOperationException("unknown command");
}

static void Serve(int port, bool localOnly)
{
    var auth = new BearerAuth(TokenFile.LoadOrCreate(Path.Combine(Paths.Root, "token.txt")));
    App.Service = new WinOpService(new ServiceOptions { Log = Log.Write });

    // Kestrel cannot add listeners after startup. If a WSL2 adapter appears later, spin up a second host on that address sharing App.Service.
    WebApplication Build(params string[] urls)
    {
        // Disable reloadOnChange: FileConfigurationProvider's change token can recurse and hang startup under NativeAOT. WinOp uses no config files.
        var builder = WebApplication.CreateSlimBuilder(["--hostBuilder:reloadConfigOnChange=false"]);
        // Clear all default configuration sources so environment variables (e.g. Kestrel__Endpoints__*) or a local appsettings.json
        // cannot add unintended listeners (such as 0.0.0.0 even when --local-only is set).
        builder.Configuration.Sources.Clear();
        builder.Services.AddMcpServer().WithHttpTransport(o => o.Stateless = true).WithTools<Tools>();
        var a = builder.Build();
        a.Use(async (ctx, next) =>
        {
            // Reject browser-originated requests (defense in depth against DNS rebinding / CSRF)
            if (ctx.Request.Headers.Origin.Count > 0) { ctx.Response.StatusCode = 403; return; }
            if (!auth.Accepts(ctx.Request.Headers.Authorization.ToString())) { ctx.Response.StatusCode = 401; return; }
            await next();
        });
        a.MapMcp("/mcp");
        foreach (var u in urls) a.Urls.Add(u);
        return a;
    }

    // shortcut: does not follow adapter address changes after startup (a restart is needed), upgrade if WSL users report it
    static string? WslAddress() => WslAdapter.Pick(NetworkInterface.GetAllNetworkInterfaces().Select(n => new WslAdapter.Adapter(
        n.Name, n.OperationalStatus == OperationalStatus.Up, [.. n.GetIPProperties().UnicastAddresses.Select(u => u.Address)])));

    // --local-only: listen on 127.0.0.1 only (no listening on the WSL adapter and no rediscovery; the Windows permission prompt does not appear)
    var wsl = localOnly ? null : WslAddress();
    // If a WSL address exists at startup, listen with a single host (a second CreateSlimBuilder intermittently did not return; verified on real hardware)
    var app = wsl == null ? Build($"http://127.0.0.1:{port}") : Build($"http://127.0.0.1:{port}", $"http://{wsl}:{port}");
    App.Listen = wsl == null ? [$"127.0.0.1:{port}"] : [$"127.0.0.1:{port}", $"{wsl}:{port}"];
    Log.Write($"start version={App.Version} listen={string.Join(',', App.Listen)}");
    if (wsl == null && !localOnly)
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                try
                {
                    var addr = WslAddress();
                    if (addr == null) continue;
                    var extra = Build($"http://{addr}:{port}");
                    try { await extra.StartAsync(); }
                    catch { await extra.DisposeAsync(); throw; } // a failed try is not kept every 5 s
                    App.Listen = [$"127.0.0.1:{port}", $"{addr}:{port}"];
                    Log.Write($"listen added {addr}:{port}");
                    return;
                }
                catch (Exception e) { Log.Write($"listen add failed: {e.GetType().Name}"); }
            }
        });
    // A bind failure (port in use) would otherwise end this windowless exe with nothing in the log, after the hooks and overlay started
    try { app.Run(); }
    catch (Exception e) { Log.Write($"listen failed {e.GetType().Name}: {e.Message}"); Environment.Exit(1); }
}

static class Cli
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    public static void Attach() => AttachConsole(-1);
}
