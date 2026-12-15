namespace WinOp.Core;

// Command line of WinOp.exe
public static class StartupArgs
{
    public const int DefaultPort = 47800;
    public const string UsageText = "usage: WinOp [--version | --selfcheck | --port <n> | --local-only]";

    public abstract record Command
    {
        public sealed record Version : Command;
        public sealed record SelfCheck : Command;
        public sealed record Serve(int Port, bool LocalOnly) : Command;
        public sealed record Usage : Command;   // bad arguments: usage on stderr, exit code 2
    }

    public static Command Parse(string[] args)
    {
        if (args is ["--version"]) return new Command.Version();
        if (args is ["--selfcheck"]) return new Command.SelfCheck();
        int port = DefaultPort;
        var localOnly = false;
        var ok = true;
        for (var i = 0; i < args.Length && ok; i++)
            switch (args[i])
            {
                case "--local-only": localOnly = true; break;
                case "--port": ok = i + 1 < args.Length && int.TryParse(args[++i], out port) && port is >= 1 and <= 65535; break;
                default: ok = false; break;
            }
        return ok ? new Command.Serve(port, localOnly) : new Command.Usage();
    }
}
