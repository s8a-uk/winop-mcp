using System.Text.Json;
using WinOp.Core;
using WinOp.Core.Contract;
using Xunit;

// Tests of ToolJson.Error
public class ToolErrorTests
{
    [Fact]
    public void JsonHasCodeAndMessage()
    {
        var e = JsonDocument.Parse(ToolJson.Error(ErrorCode.WindowNotFound, "no window")).RootElement.GetProperty("error");
        Assert.Equal("window_not_found", e.GetProperty("code").GetString());
        Assert.Equal("no window", e.GetProperty("message").GetString());
    }

    [Fact]
    public void JsonEscapesQuotesAndKeepsJapanese()
    {
        var s = ToolJson.Error(ErrorCode.Timeout, "\"遅い\"\n\\");
        Assert.Contains("遅い", s);
        Assert.Equal("\"遅い\"\n\\", JsonDocument.Parse(s).RootElement.GetProperty("error").GetProperty("message").GetString());
    }
}
