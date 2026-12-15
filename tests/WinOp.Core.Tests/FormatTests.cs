using WinOp.Core;
using WinOp.Core.Contract;
using Xunit;

// Expected strings of the snapshot and list_windows text
public class SnapshotRenderTests
{
    static readonly WindowHeader Win = new(1234, "WinOpTestTargetWin32", 9, new Rect(10, 20, 300, 400), "medium", true);

    static ElementInfo E(int depth, int ct, string name, string? value = null) => new(depth, ct, name, value, false, 1, 2, 3, 4, true, false, false);

    static SnapshotResult Full(bool chromium) => new(Win, false, "s7", 2, 1, Truncation.MaxElements, 42, chromium,
        [new SnapshotLine.Element("e100", E(0, 50032, "Main")), new SnapshotLine.Element("e101", E(1, 50003, "Pick", "a")), new SnapshotLine.Win32("    win32: items=2 selected=0: \"a\" | \"b\"")],
        [], null, null);

    [Fact]
    public void Full_snapshot_text() => Assert.Equal(
        "window hwnd=1234 class=WinOpTestTargetWin32 pid=9 rect=(10,20,300,400) integrity=medium access=full\n" +
        "snapshot=s7 elements=2 rejected=1 truncated=max_elements ms=42\n" +
        "[e100] Window \"Main\" (1,2,3,4)\n" +
        "  [e101] ComboBox \"Pick\" value=\"a\" (1,2,3,4)\n" +
        "    win32: items=2 selected=0: \"a\" | \"b\"",
        SnapshotFormat.Render(Full(false)));

    [Fact]
    public void Chromium_notice_follows_the_header()
    {
        var lines = SnapshotFormat.Render(Full(true)).Split('\n');
        Assert.Equal(SnapshotFormat.ChromiumNotice, lines[2]);
        Assert.Equal("This read turned on the browser's accessibility; it stays on until the browser restarts.", lines[2]);
        Assert.StartsWith("[e100]", lines[3]);
    }

    [Fact]
    public void Limited_snapshot_text()
    {
        var r = new SnapshotResult(Win with { Integrity = "high", FullAccess = false }, true, null, 0, 0, Truncation.None, 0, false, [],
            [new ChildText(55, "Edit", "a\"b\n")], null, ErrorCode.Timeout);
        Assert.Equal(
            "window hwnd=1234 class=WinOpTestTargetWin32 pid=9 rect=(10,20,300,400) integrity=high access=limited\n" +
            SnapshotFormat.LimitedNotice + "\n" +
            "child_texts=1\n" +
            "child hwnd=55 class=Edit text=\"a\\\"b\\n\"",
            SnapshotFormat.Render(r));
    }

    [Fact]
    public void Ref_overload_matches_index_overload() =>
        Assert.Equal(SnapshotFormat.Element(12, E(1, 50004, "x", "v")), SnapshotFormat.Element("e12", E(1, 50004, "x", "v")));
}

public class WindowListFormatTests
{
    [Fact]
    public void Lines_escape_title_and_mark_state_foreground_and_assumed_access() => Assert.Equal(
        "windows=2\n" +
        "window hwnd=100 title=\"a\\\\b \\\"c\\\" d\" class=Notepad pid=42 proc=notepad.exe rect=(1,2,300,400) state=normal foreground integrity=medium access=full\n" +
        "window hwnd=200 title=\"x\" class=C pid=7 proc=? rect=(-5,0,10,10) state=minimized integrity=unknown access=limited(assumed)",
        WindowListFormat.Render([
            new WindowInfo(100, "a\\b \"c\"\r\nd", "Notepad", 42, "notepad.exe", new Rect(1, 2, 300, 400), WindowState.Normal, true, "medium", true, false),
            new WindowInfo(200, "x", "C", 7, "?", new Rect(-5, 0, 10, 10), WindowState.Minimized, false, "unknown", false, true),
        ]));

    [Fact]
    public void Maximized_and_empty_list()
    {
        Assert.Equal("windows=0\n", WindowListFormat.Render([]));
        Assert.Contains(" state=maximized integrity=high access=limited",
            WindowListFormat.Line(new WindowInfo(1, "t", "C", 1, "p", default, WindowState.Maximized, false, "high", false, false)));
    }
}

public class ToolJsonTests
{
    [Fact]
    public void Status()
    {
        var s = new StatusResult("medium", false, "limited", "Default", true, 1234,
            [new MonitorInfo(1, "\\\\.\\DISPLAY1\0\0", true, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 144),
             new MonitorInfo(2, "\\\\.\\DISPLAY2", false, new Rect(-1280, 0, 1280, 1024), new Rect(-1280, 0, 1280, 984), 96)]);
        Assert.Equal(
            """{"version":"0.1.0+abc","integrity":"medium","uiAccess":false,"elevationType":"limited","inputDesktop":"Default","paused":true,"lastPhysicalInputMs":1234,"hooksInstalled":true,"monitors":[""" +
            """{"index":1,"device":"\\\\.\\DISPLAY1","primary":true,"rect":"(0,0,1920,1080)","workArea":"(0,0,1920,1040)","dpi":144,"scalePercent":150},""" +
            """{"index":2,"device":"\\\\.\\DISPLAY2","primary":false,"rect":"(-1280,0,1280,1024)","workArea":"(-1280,0,1280,984)","dpi":96,"scalePercent":100}],"listen":["127.0.0.1:47830"]}""",
            ToolJson.Status(s, "0.1.0+abc", ["127.0.0.1:47830"]));
        Assert.Contains("\"lastPhysicalInputMs\":null,", ToolJson.Status(s with { LastPhysicalInputMs = null, Monitors = [] }, "v", []));
    }

    [Fact]
    public void Screenshot() => Assert.Equal(
        """{"captureId":"c3","width":320,"height":240,"scale":0.5,"origin":{"x":-8,"y":100},"minimizedProcedure":true,"allBlack":false}""",
        ToolJson.Screenshot(new ScreenshotResult([1, 2], "c3", 320, 240, 0.5, new ScreenPoint(-8, 100), true, false)));

    [Fact]
    public void Screenshot_whole_scale_is_written_as_integer() =>
        Assert.Contains("\"scale\":1,", ToolJson.Screenshot(new ScreenshotResult([], "c1", 10, 10, 1.0, default, false, true)));

    [Fact]
    public void Typing_and_keys()
    {
        Assert.Equal("""{"sent":5,"total":5,"imeWasOpen":true,"imeRestored":true,"stoppedReason":null,"landed":true}""",
            ToolJson.Typing(new TypeResult(5, 5, true, true, null, true)));
        Assert.Equal("""{"sent":32,"total":100,"imeWasOpen":false,"imeRestored":true,"stoppedReason":"user_active","landed":null}""",
            ToolJson.Typing(new TypeResult(32, 100, false, true, StopReason.UserActive, null)));
        Assert.Equal("""{"sent":1,"total":3,"imeWasOpen":false,"imeRestored":true,"stoppedReason":"foreground_changed"}""",
            ToolJson.Keys(new KeysResult(1, 3, false, true, StopReason.ForegroundChanged)));
    }

    [Fact]
    public void Click_scroll_drag()
    {
        Assert.Equal("""{"x":-10,"y":20}""", ToolJson.Click(new ClickResult(new ScreenPoint(-10, 20))));
        Assert.Equal("""{"x":1,"y":2,"scrolled":3,"amount":3,"stoppedReason":null}""", ToolJson.Scroll(new ScrollResult(new(1, 2), 3, 3, null)));
        Assert.Equal("""{"x":1,"y":2,"scrolled":1,"amount":5,"stoppedReason":"paused_by_user"}""", ToolJson.Scroll(new ScrollResult(new(1, 2), 1, 5, StopReason.PausedByUser)));
        Assert.Equal("""{"from":{"x":1,"y":2},"to":{"x":3,"y":4},"completed":true,"stoppedReason":null}""", ToolJson.Drag(new DragResult(new(1, 2), new(3, 4), true, null)));
        Assert.Equal("""{"from":{"x":1,"y":2},"to":{"x":3,"y":4},"completed":false,"stoppedReason":"user_active"}""", ToolJson.Drag(new DragResult(new(1, 2), new(3, 4), false, StopReason.UserActive)));
    }

    [Fact]
    public void Set_value_focus_ok()
    {
        // the relaxed encoder still escapes characters outside the BMP
        Assert.Equal("""{"value":"セット値 \uD83D\uDE00 \"q\""}""", ToolJson.SetValue(new SetValueResult("セット値 😀 \"q\"")));
        Assert.Equal("""{"ok":true}""", ToolJson.SetValue(new SetValueResult(null)));
        Assert.Equal("""{"foreground":true}""", ToolJson.Focus());
        Assert.Equal("""{"ok":true}""", ToolJson.Ok());
    }

    [Fact]
    public void Error_exact_text() =>
        Assert.Equal("""{"error":{"code":"internal","message":"internal error"}}""", ToolJson.Error(ErrorCode.Internal, "internal error"));
}
