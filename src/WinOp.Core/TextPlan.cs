namespace WinOp.Core;

// One SendInput entry. For Unicode, Scan holds one UTF-16 unit (Vk is 0)
public readonly record struct KeyEvent(ushort Vk, ushort Scan, bool Up, bool Unicode, bool Extended = false);

// Unit in which a string is sent. Chars is the number of UTF-16 units consumed from the source string ("\r\n" is 2)
public sealed record TextChunk(List<KeyEvent> Events, int Chars);

// type_text: text -> input events. Unicode (VK_PACKET) assumes the IME is closed
public static class TextPlan
{
    public const int ChunkChars = Limits.ChunkChars; // one source for the value

    public static List<TextChunk> Chunks(string text)
    {
        var res = new List<TextChunk>();
        var cur = new List<KeyEvent>(); var n = 0;
        for (var i = 0; i < text.Length;)
        {
            var len = 1;
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') len = 2;
            else if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) len = 2; // keep a surrogate pair in the same chunk
            if (n > 0 && n + len > ChunkChars) { res.Add(new(cur, n)); cur = []; n = 0; }
            if (text[i] is '\r' or '\n') Add(cur, 0x0D, 0);
            else if (text[i] == '\t') Add(cur, 0x09, 0);
            else for (var k = 0; k < len; k++) Add(cur, 0, text[i + k]);
            n += len; i += len;
            if (text[i - len] == '\t' && i < text.Length) { res.Add(new(cur, n)); cur = []; n = 0; } // a Tab ends its chunk: type_text waits after it for the focus to move
        }
        if (n > 0) res.Add(new(cur, n));
        return res;
    }

    static void Add(List<KeyEvent> l, ushort vk, ushort scan)
    {
        l.Add(new(vk, scan, false, vk == 0));
        l.Add(new(vk, scan, true, vk == 0));
    }
}
