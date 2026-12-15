using System.Diagnostics;
using ModelContextProtocol.Protocol;
using WinOp.Core;
using WinOp.Core.Contract;

namespace WinOp;

// Common to all tools: log the duration and error code, and turn failures into isError=true with {"error":{"code","message"}}
static class ToolRunner
{
    public static CallToolResult Run(string name, Func<string> body) => RunBlocks(name, () => [new TextContentBlock { Text = body() }]);

    public static CallToolResult RunBlocks(string name, Func<List<ContentBlock>> body)
    {
        var sw = Stopwatch.StartNew();
        var outcome = "ok";
        try { return new CallToolResult { Content = body() }; }
        catch (WinOpException e) { outcome = $"error={ErrorCodes.Wire(e.Code)}"; return Error(ToolJson.Error(e.Code, e.Message)); }
        catch (Exception e) { outcome = $"error={ErrorCodes.Wire(ErrorCode.Internal)} {e.GetType().Name} 0x{e.HResult:X8}"; /* type and HRESULT only; the message may contain content, so it is not logged */ return Error(ToolJson.Error(ErrorCode.Internal, "internal error")); }
        finally { Log.Write($"tool={name} ms={sw.ElapsedMilliseconds} {outcome}"); }
    }

    static CallToolResult Error(string text) => new() { IsError = true, Content = [new TextContentBlock { Text = text }] };
}
