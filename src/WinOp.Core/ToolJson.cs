using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using WinOp.Core.Contract;

namespace WinOp.Core;

// JSON text of the tool results. Field names, order and number formatting are fixed
public static class ToolJson
{
    static string Write(Action<Utf8JsonWriter> body)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string Wire(StopReason r) => r switch
    {
        StopReason.ForegroundChanged => "foreground_changed",
        StopReason.UserActive => "user_active",
        StopReason.Cancelled => "cancelled",
        _ => "paused_by_user",
    };

    static string StopJson(StopReason? r) => r is { } s ? $"\"{Wire(s)}\"" : "null";

    // version and listen are added by the MCP host
    public static string Status(StatusResult s, string version, IReadOnlyList<string> listen) => Write(w =>
    {
        w.WriteString("version", version);
        w.WriteString("integrity", s.Integrity);
        w.WriteBoolean("uiAccess", s.UiAccess);
        w.WriteString("elevationType", s.ElevationType);
        w.WriteString("inputDesktop", s.InputDesktop);
        w.WriteBoolean("paused", s.Paused);
        if (s.LastPhysicalInputMs is { } since) w.WriteNumber("lastPhysicalInputMs", since); else w.WriteNull("lastPhysicalInputMs");
        w.WriteBoolean("hooksInstalled", s.HooksInstalled);
        w.WriteStartArray("monitors");
        foreach (var m in s.Monitors)
        {
            w.WriteStartObject();
            w.WriteNumber("index", m.Index);
            w.WriteString("device", m.Device.TrimEnd('\0'));
            w.WriteBoolean("primary", m.Primary);
            w.WriteString("rect", $"({m.Bounds.X},{m.Bounds.Y},{m.Bounds.W},{m.Bounds.H})");
            w.WriteString("workArea", $"({m.WorkArea.X},{m.WorkArea.Y},{m.WorkArea.W},{m.WorkArea.H})");
            w.WriteNumber("dpi", m.Dpi);
            w.WriteNumber("scalePercent", m.Dpi * 100 / 96);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("listen");
        foreach (var a in listen) w.WriteStringValue(a);
        w.WriteEndArray();
    });

    public static string Screenshot(ScreenshotResult r) => Write(w =>
    {
        w.WriteString("captureId", r.CaptureId);
        w.WriteNumber("width", r.Width);
        w.WriteNumber("height", r.Height);
        w.WriteNumber("scale", r.Scale);
        w.WriteStartObject("origin"); w.WriteNumber("x", r.Origin.X); w.WriteNumber("y", r.Origin.Y); w.WriteEndObject();
        w.WriteBoolean("minimizedProcedure", r.MinimizedProcedure);
        w.WriteBoolean("allBlack", r.AllBlack);
    });

    public static string Typing(TypeResult r) => Typed(r.Sent, r.Total, r.ImeWasOpen, r.ImeRestored, r.Stopped, w => { if (r.Landed is { } l) w.WriteBoolean("landed", l); else w.WriteNull("landed"); });

    public static string Keys(KeysResult r) => Typed(r.Sent, r.Total, r.ImeWasOpen, r.ImeRestored, r.Stopped, null);

    static string Typed(int sent, int total, bool wasOpen, bool restored, StopReason? stopped, Action<Utf8JsonWriter>? tail) => Write(w =>
    {
        w.WriteNumber("sent", sent); w.WriteNumber("total", total);
        w.WriteBoolean("imeWasOpen", wasOpen); w.WriteBoolean("imeRestored", restored);
        if (stopped is { } s) w.WriteString("stoppedReason", Wire(s)); else w.WriteNull("stoppedReason");
        tail?.Invoke(w);
    });

    public static string Click(ClickResult r) => $"{{\"x\":{r.At.X},\"y\":{r.At.Y}}}";

    public static string Scroll(ScrollResult r) =>
        $"{{\"x\":{r.At.X},\"y\":{r.At.Y},\"scrolled\":{r.Scrolled},\"amount\":{r.Amount},\"stoppedReason\":{StopJson(r.Stopped)}}}";

    public static string Drag(DragResult r) =>
        $"{{\"from\":{{\"x\":{r.From.X},\"y\":{r.From.Y}}},\"to\":{{\"x\":{r.To.X},\"y\":{r.To.Y}}},\"completed\":{(r.Completed ? "true" : "false")},\"stoppedReason\":{StopJson(r.Stopped)}}}";

    // A password field is not read back: {"ok":true}
    public static string SetValue(SetValueResult r) => Write(w => { if (r.Value == null) w.WriteBoolean("ok", true); else w.WriteString("value", r.Value); });

    public static string Focus() => "{\"foreground\":true}";

    public static string Ok() => "{\"ok\":true}";

    // A tool failure is returned as isError=true with this text: {"error":{"code":"...","message":"..."}}
    public static string Error(ErrorCode code, string message) => Write(w =>
    {
        w.WriteStartObject("error");
        w.WriteString("code", ErrorCodes.Wire(code));
        w.WriteString("message", message);
        w.WriteEndObject();
    });
}
