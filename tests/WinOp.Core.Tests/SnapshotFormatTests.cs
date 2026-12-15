using WinOp.Core;
using Xunit;

public class SnapshotFormatTests
{
    static ElementInfo E(int ct = 50004, string name = "", string? value = null, bool pw = false, int depth = 1, bool enabled = true, bool off = false, bool focus = false) =>
        new(depth, ct, name, value, pw, 130, 130, 220, 28, enabled, off, focus);

    [Fact]
    public void Edit_with_value_and_focus() =>
        Assert.Equal("  [e2] Edit \"\" value=\"abc\" (130,130,220,28) focus", SnapshotFormat.Element(2, E(value: "abc", focus: true)));

    [Fact]
    public void Id_class_hwnd_printed_when_present() =>
        Assert.Equal("  [e2] Edit \"\" id=\"box\" class=\"Ed\\\"it\" hwnd=77 value=\"\" (130,130,220,28)", SnapshotFormat.Element(2, E(value: "") with { AutomationId = "box", ClassName = "Ed\"it", Hwnd = 77 }));

    [Fact]
    public void Password_prints_keyword_and_never_the_value() =>
        Assert.Equal("  [e3] Edit \"\" password (130,130,220,28)", SnapshotFormat.Element(3, E(value: "secret", pw: true)));

    [Fact]
    public void Flags_disabled_and_offscreen() =>
        Assert.Equal("[e1] Button \"OK\" (130,130,220,28) disabled offscreen", SnapshotFormat.Element(1, E(50000, "OK", depth: 0, enabled: false, off: true)));

    [Fact]
    public void Escapes_quotes_backslashes_and_newlines() =>
        Assert.Equal("  [e1] Text \"a\\\"b\\\\c\\nd\\re\\tf\\u0001\" (130,130,220,28)", SnapshotFormat.Element(1, E(50020, "a\"b\\c\nd\re\tf\u0001")));

    [Fact]
    public void Clipping_keeps_surrogate_pairs_whole()
    {
        var s = SnapshotFormat.Escape(new string('a', SnapshotFormat.MaxText - 1) + "😀b");
        Assert.Equal(new string('a', SnapshotFormat.MaxText - 1) + "…(+3 chars)", s);
    }

    [Fact]
    public void Value_is_escaped_and_clipped()
    {
        var line = SnapshotFormat.Element(1, E(value: new string('x', 1500) + "\n"));
        Assert.DoesNotContain('\n', line);
        Assert.Contains("…(+501 chars)", line);
    }

    [Fact]
    public void Unknown_control_type() => Assert.Equal("Unknown(1)", SnapshotFormat.ControlTypeName(1));

    [Theory]
    [InlineData(50000, "Button")] [InlineData(50003, "ComboBox")] [InlineData(50004, "Edit")] [InlineData(50032, "Window")] [InlineData(50040, "AppBar")]
    public void Control_type_names(int id, string name) => Assert.Equal(name, SnapshotFormat.ControlTypeName(id));

    [Fact]
    public void Header_lines()
    {
        Assert.Equal("window hwnd=1234 class=C pid=9 rect=(1,2,3,4) integrity=medium access=full", SnapshotFormat.WindowLine(1234, "C", 9, 1, 2, 3, 4, "medium", "full"));
        Assert.Equal("snapshot=s3 elements=44 rejected=0 truncated=deadline ms=180", SnapshotFormat.Header("s3", 44, 0, Truncation.Deadline, 180));
    }
}

public class RefStoreTests
{
    static bool Get(RefStore<string> s, nint hwnd, string r, out string e) => s.TryGet(r, out var h, out e) && h == hwnd;

    [Fact]
    public void Add_and_lookup()
    {
        var s = new RefStore<string>();
        Assert.Equal(1, s.NextRef);
        Assert.Equal("s1", s.Add(10, ["a", "b"]));
        Assert.Equal(3, s.NextRef);
        Assert.True(Get(s, 10, "e2", out var e)); Assert.Equal("b", e);
        Assert.False(Get(s, 10, "e3", out _));
        Assert.False(Get(s, 10, "e0", out _));
        Assert.False(Get(s, 10, "x1", out _));
        Assert.False(Get(s, 11, "e1", out _));
    }

    [Fact]
    public void Numbers_keep_increasing_across_snapshots_and_windows()
    {
        var s = new RefStore<string>();
        s.Add(10, ["a", "b"]); s.Add(20, ["c", "d"]);
        Assert.True(Get(s, 20, "e3", out var c)); Assert.Equal("c", c);
        Assert.False(Get(s, 10, "e3", out _)); // a number from another window cannot be looked up
        Assert.False(Get(s, 20, "e2", out _));
        s.Add(10, ["x"]);
        Assert.Equal(6, s.NextRef);
        Assert.False(Get(s, 10, "e1", out _)); // number from an old snapshot
        Assert.True(Get(s, 10, "e5", out var x)); Assert.Equal("x", x);
        Assert.True(Get(s, 20, "e4", out _)); // the latest of the other window is still alive
    }

    [Fact]
    public void FirstRef_continues_numbering_so_old_refs_stay_stale()
    {
        var s = new RefStore<string>(firstRef: 100);
        s.Add(10, ["a"]);
        Assert.False(Get(s, 10, "e1", out _));
        Assert.True(Get(s, 10, "e100", out _));
    }

    [Fact]
    public void Ref_alone_gives_hwnd_and_rejects_malformed()
    {
        var s = new RefStore<string>();
        s.Add(10, ["a"]); s.Add(20, ["b"]);
        Assert.True(s.TryGet("e2", out var h, out var e)); Assert.Equal(20, h); Assert.Equal("b", e);
        Assert.False(s.TryGet("", out _, out _));
        Assert.False(s.TryGet("e", out _, out _));
        Assert.False(s.TryGet("e1x", out _, out _));
        Assert.False(s.TryGet("e-1", out _, out _));
    }

    [Fact]
    public void Keeps_latest_four_snapshots()
    {
        var s = new RefStore<string>();
        for (nint h = 1; h <= 5; h++) s.Add(h, ["x"]);
        Assert.False(Get(s, 1, "e1", out _));
        for (nint h = 2; h <= 5; h++) Assert.True(Get(s, h, $"e{h}", out _));
    }

    [Fact]
    public void Expires_after_two_minutes()
    {
        var t = new DateTime(2026, 1, 1);
        var s = new RefStore<string>(now: () => t);
        s.Add(10, ["a"]);
        t = t.AddSeconds(119); Assert.True(Get(s, 10, "e1", out _));
        t = t.AddSeconds(2); Assert.False(Get(s, 10, "e1", out _));
    }

    [Fact]
    public void Clear_drops_all_but_ids_and_numbers_keep_counting()
    {
        var s = new RefStore<string>();
        s.Add(10, ["a"]); s.Clear();
        Assert.False(Get(s, 10, "e1", out _));
        Assert.Equal("s2", s.Add(10, ["a"]));
        Assert.True(Get(s, 10, "e2", out _));
    }

    [Fact]
    public void Null_or_empty_ref_returns_false()
    {
        var s = new RefStore<string>();
        s.Add(10, ["a"]);
        Assert.False(s.TryGet(null, out _, out _));
        Assert.False(s.TryGet("", out _, out _));
    }
}
