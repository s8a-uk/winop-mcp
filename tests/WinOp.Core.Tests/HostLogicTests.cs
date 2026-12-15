using System.Net;
using WinOp.Core;
using Xunit;

public class StartupArgsTests
{
    [Fact]
    public void Commands()
    {
        Assert.IsType<StartupArgs.Command.Version>(StartupArgs.Parse(["--version"]));
        Assert.IsType<StartupArgs.Command.SelfCheck>(StartupArgs.Parse(["--selfcheck"]));
        Assert.Equal(new StartupArgs.Command.Serve(47800, false), StartupArgs.Parse([]));
        Assert.Equal(new StartupArgs.Command.Serve(47830, true), StartupArgs.Parse(["--local-only", "--port", "47830"]));
        Assert.Equal(new StartupArgs.Command.Serve(2, false), StartupArgs.Parse(["--port", "1", "--port", "2"]));
    }

    [Theory]
    [InlineData("--port", "x")]
    [InlineData("--port", "0")]
    [InlineData("--port", "65536")]
    [InlineData("--port")]
    [InlineData("--version", "--local-only")]   // --version and --selfcheck must be alone
    [InlineData("--selfcheck", "--port", "1")]
    [InlineData("--verbose")]
    public void Bad_arguments_are_usage(params string[] args) => Assert.IsType<StartupArgs.Command.Usage>(StartupArgs.Parse(args));

    [Fact]
    public void Usage_text() => Assert.Equal("usage: WinOp [--version | --selfcheck | --port <n> | --local-only]", StartupArgs.UsageText);
}

public class TokenTests
{
    [Fact]
    public void Creates_once_then_reads_back_trimmed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "winop-token-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "sub", "token.txt");
        try
        {
            var t = TokenFile.LoadOrCreate(path);
            Assert.Matches("^[0-9a-f]{64}$", t);
            Assert.Equal(t, File.ReadAllText(path));
            Assert.Equal(t, TokenFile.LoadOrCreate(path));
            File.WriteAllText(path, "  abc \r\n");
            Assert.Equal("abc", TokenFile.LoadOrCreate(path));
            File.WriteAllText(path, " \n");                    // empty counts as absent
            var t2 = TokenFile.LoadOrCreate(path);
            Assert.Matches("^[0-9a-f]{64}$", t2);
            Assert.NotEqual(t, t2);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void First_starts_at_once_share_one_token()
    {
        var dir = Path.Combine(Path.GetTempPath(), "winop-token-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "token.txt");
        try
        {
            var got = Enumerable.Range(0, 16).AsParallel().WithDegreeOfParallelism(16).Select(_ => TokenFile.LoadOrCreate(path)).ToArray();
            Assert.Single(got.Distinct());
            Assert.Equal(got[0], File.ReadAllText(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("Bearer s3cret", true)]
    [InlineData("Bearer s3cret ", false)]
    [InlineData("bearer s3cret", false)]
    [InlineData("s3cret", false)]
    [InlineData("Bearer ", false)]
    [InlineData("", false)]
    public void Bearer(string header, bool ok) => Assert.Equal(ok, new BearerAuth("s3cret").Accepts(header));
}

public class WslAdapterTests
{
    static WslAdapter.Adapter A(string name, bool up, params string[] ips) => new(name, up, ips.Select(IPAddress.Parse).ToList());

    [Fact]
    public void Picks_first_ipv4_of_an_up_wsl_adapter()
    {
        Assert.Equal("172.20.0.1", WslAdapter.Pick([
            A("Ethernet", true, "192.168.1.5"),
            A("vEthernet (WSL (Hyper-V firewall))", false, "172.19.0.1"),
            A("vEthernet (WSL (Hyper-V firewall))", true, "fe80::1", "172.20.0.1", "172.20.0.2"),
            A("vEthernet (WSL)", true, "172.21.0.1"),
        ]));
    }

    [Fact]
    public void None_when_no_match()
    {
        Assert.Null(WslAdapter.Pick([]));
        Assert.Null(WslAdapter.Pick([A("vEthernet (Default Switch)", true, "172.30.0.1"), A("vEthernet (WSL)", true, "fe80::1")]));
    }

    [Fact]
    public void Skips_link_local_ipv4()
    {
        Assert.Null(WslAdapter.Pick([A("vEthernet (WSL)", true, "169.254.10.20")]));
        Assert.Equal("172.20.0.1", WslAdapter.Pick([A("vEthernet (WSL)", true, "169.254.10.20", "172.20.0.1")]));
    }
}
