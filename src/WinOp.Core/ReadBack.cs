namespace WinOp.Core;

// type_text read-back: compares the focused field's text before and after typing
public static class ReadBack
{
    public const int MaxChars = 100_000; // a longer field is not checked (it would be read twice per call)

    // true: the typed text appears once more than before, or the field changed and still holds it as often (typing over a selection
    // that contained it, e.g. "untitled" over a selected "untitled_1.txt"). false: it does not, and it could not have left the field (no Enter/Tab in it).
    // null: cannot tell (no readable field, nothing typed, or Enter/Tab may have submitted the text or moved focus)
    public static bool? Landed(string typed, string? before, string? after)
    {
        var t = Norm(typed);
        if (t.Length == 0 || before == null || after == null) return null;
        var (a, b) = (Norm(after), Norm(before));
        if (Count(a, t) > Count(b, t) || (a != b && Count(a, t) > 0 && Count(a, t) == Count(b, t))) return true;
        return t.Contains('\n') || t.Contains('\t') ? null : false;
    }

    static string Norm(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');

    static int Count(string s, string t)
    {
        int n = 0;
        for (var i = s.IndexOf(t, StringComparison.Ordinal); i >= 0; i = s.IndexOf(t, i + t.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
