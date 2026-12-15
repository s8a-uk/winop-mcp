using System.Text;

namespace WinOp.Core;

// Building and reading byte layouts of structs read through another process's memory (x64 layout only; pure functions that do not touch Win32)
public static class RemoteStructs
{
    // TVITEMW (x64): mask@0 hItem@8 state@16 stateMask@20 pszText@24 cchTextMax@32 iImage@36 iSelectedImage@40 cChildren@44 lParam@48 = 56 bytes
    public const int TvItemSize = 56;
    public const uint TVIF_TEXT = 0x1, TVIF_STATE = 0x8, TVIS_EXPANDED = 0x20;

    // lParam (item data) is not requested (TVIF_PARAM is not put in mask). Policy: internal values are not returned
    public static byte[] BuildTvItem(long hItem, long textPtr, int cchTextMax)
    {
        var b = new byte[TvItemSize];
        BitConverter.GetBytes(TVIF_TEXT | TVIF_STATE).CopyTo(b, 0);
        BitConverter.GetBytes(hItem).CopyTo(b, 8);
        BitConverter.GetBytes(TVIS_EXPANDED).CopyTo(b, 20);
        BitConverter.GetBytes(textPtr).CopyTo(b, 24);
        BitConverter.GetBytes(cchTextMax).CopyTo(b, 32);
        return b;
    }

    public static bool TvItemExpanded(ReadOnlySpan<byte> b) => (BitConverter.ToUInt32(b.Slice(16, 4)) & TVIS_EXPANDED) != 0;

    // NUL-terminated UTF-16 string. Stops at maxChars, or at the end if there is no NUL
    public static string ReadUtf16Z(ReadOnlySpan<byte> b, int offset, int maxChars)
    {
        var n = Math.Min(maxChars, (b.Length - offset) / 2);
        var s = Encoding.Unicode.GetString(b.Slice(offset, n * 2));
        var z = s.IndexOf('\0');
        return z >= 0 ? s[..z] : s;
    }

    const uint CBS_OWNERDRAWFIXED = 0x10, CBS_OWNERDRAWVARIABLE = 0x20, CBS_HASSTRINGS = 0x200;
    const uint LBS_OWNERDRAWFIXED = 0x10, LBS_OWNERDRAWVARIABLE = 0x20, LBS_HASSTRINGS = 0x40;

    public static bool ComboOwnerDrawNoStrings(uint style) => (style & (CBS_OWNERDRAWFIXED | CBS_OWNERDRAWVARIABLE)) != 0 && (style & CBS_HASSTRINGS) == 0;
    public static bool ListOwnerDrawNoStrings(uint style) => (style & (LBS_OWNERDRAWFIXED | LBS_OWNERDRAWVARIABLE)) != 0 && (style & LBS_HASSTRINGS) == 0;
}
