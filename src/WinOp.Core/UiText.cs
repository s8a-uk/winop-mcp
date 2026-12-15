using System.Text.Json;

namespace WinOp.Core;

// User-facing text: English by default, Japanese when the Windows display language is Japanese (the caller decides that).
// The text is in Strings/<lang>.json, embedded in the exe; a key missing from a language falls back to English
public static class UiText
{
    public static readonly IReadOnlyDictionary<string, string> En = Load("en"), Ja = Load("ja"); // public for the unit test that compares the keys

    // JsonDocument, not a serializer: no reflection under NativeAOT
    static Dictionary<string, string> Load(string lang)
    {
        using var s = typeof(UiText).Assembly.GetManifestResourceStream($"UiText.{lang}.json") ?? throw new InvalidOperationException($"UiText.{lang}.json is not embedded");
        using var d = JsonDocument.Parse(s);
        return d.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
    }

    static string? Find(bool ja, string key) => ja && Ja.TryGetValue(key, out var v) ? v : En.GetValueOrDefault(key);
    static string Get(bool ja, string key) => Find(ja, key) ?? key;

    public static readonly string[] BadgeHotkeyKeys = ["Ctrl", "Alt", "Shift", "Backspace"];

    public static string Font(bool ja) => Get(ja, "font");
    public static string BadgeActiveTitle(bool ja) => Get(ja, "badge.activeTitle");
    public static string BadgePausedTitle(bool ja) => Get(ja, "badge.pausedTitle");
    public static string BadgePausedDetail(bool ja) => Get(ja, "badge.pausedDetail");
    // secs is shown in 5-second steps so the badge does not change every second
    public static string BadgeElapsed(bool ja, long secs) =>
        Get(ja, "badge.elapsed").Replace("{secs}", (secs / 5 * 5).ToString());
    public static string BadgePauseHint(bool ja) => Get(ja, "badge.pauseHint");
    public static string BadgeResumeHint(bool ja) => Get(ja, "badge.resumeHint");

    // What the last tool did, in words the user understands (the tool name if it has none)
    public static string Action(bool ja, string tool) => Find(ja, "action." + tool) ?? tool;
}
