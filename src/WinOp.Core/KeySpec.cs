using WinOp.Core.Contract;

namespace WinOp.Core;

// press_keys: "ctrl+a delete enter" -> a sequence of chords. Each chord is modifier keys... + a final key
public static class KeySpec
{
    public sealed record Combo(string Text, List<KeyEvent> Down, List<KeyEvent> Up);

    static readonly Dictionary<string, ushort> Mods = new() { ["ctrl"] = 0xA2, ["control"] = 0xA2, ["shift"] = 0xA0, ["alt"] = 0xA4 };

    // Keys that need Extended (without it they may be read as the numpad key)
    static readonly Dictionary<string, (ushort Vk, bool Ext)> Named = new()
    {
        ["enter"] = (0x0D, false), ["return"] = (0x0D, false), ["tab"] = (0x09, false), ["esc"] = (0x1B, false), ["escape"] = (0x1B, false),
        ["backspace"] = (0x08, false), ["space"] = (0x20, false),
        ["delete"] = (0x2E, true), ["del"] = (0x2E, true), ["insert"] = (0x2D, true),
        ["left"] = (0x25, true), ["up"] = (0x26, true), ["right"] = (0x27, true), ["down"] = (0x28, true),
        ["home"] = (0x24, true), ["end"] = (0x23, true), ["pageup"] = (0x21, true), ["pagedown"] = (0x22, true),
    };

    // 0xF3 / 0xF4 break the press/release pairing and corrupt physical-input detection (seen on real hardware)
    static readonly HashSet<string> Rejected = ["hankaku", "zenkaku", "hankaku/zenkaku", "kanji", "oem_auto", "oem_enlw", "0xf3", "0xf4"];

    public static List<Combo> Parse(string keys)
    {
        var res = new List<Combo>();
        foreach (var word in (keys ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = word.ToLowerInvariant().Split('+');
            var down = new List<KeyEvent>();
            for (var i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                if (Rejected.Contains(p)) throw new WinOpException(ErrorCode.NotSupported, $"key \"{p}\" is not accepted (half/full-width keys 0xF3/0xF4 break input tracking)");
                if (i < parts.Length - 1)
                {
                    if (!Mods.TryGetValue(p, out var m)) throw new WinOpException(ErrorCode.NotSupported, $"\"{p}\" in \"{word}\" is not a modifier (ctrl, shift, alt)");
                    // Each modifier at most once, so a chord is at most 4 keys (an unbounded chord also reached a stackalloc in InputSender.Send)
                    if (down.Any(d => d.Vk == m)) throw new WinOpException(ErrorCode.NotSupported, $"\"{p}\" is repeated in \"{word}\"");
                    down.Add(new(m, 0, false, false));
                }
                else
                {
                    if (Mods.ContainsKey(p)) throw new WinOpException(ErrorCode.NotSupported, $"\"{word}\" ends with a modifier; a key is required after it");
                    down.Add(Key(p, word));
                }
            }
            var up = down.AsEnumerable().Reverse().Select(e => e with { Up = true }).ToList();
            res.Add(new(word, down, up));
        }
        if (res.Count == 0) throw new WinOpException(ErrorCode.NotSupported, "keys is empty");
        return res;
    }

    static KeyEvent Key(string p, string word)
    {
        if (Named.TryGetValue(p, out var n)) return new(n.Vk, 0, false, false, n.Ext);
        if (p.Length == 1 && (p[0] is >= 'a' and <= 'z' or >= '0' and <= '9')) return new(char.ToUpperInvariant(p[0]), 0, false, false);
        if (p.Length is 2 or 3 && p[0] == 'f' && int.TryParse(p.AsSpan(1), out var f) && f is >= 1 and <= 24) return new((ushort)(0x6F + f), 0, false, false);
        throw new WinOpException(ErrorCode.NotSupported, $"unknown key \"{p}\" in \"{word}\"");
    }
}
