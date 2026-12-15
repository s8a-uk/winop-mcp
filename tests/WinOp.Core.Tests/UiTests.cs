using WinOp.Core;
using WinOp.Core.Contract;
using Xunit;

public class UiTextTests
{
    [Fact]
    public void Badge_lines_in_both_languages()
    {
        Assert.Equal("WinOp 操作中", UiText.BadgeActiveTitle(true));
        Assert.Equal("WinOp Active", UiText.BadgeActiveTitle(false));
        Assert.Equal("WinOp 停止中", UiText.BadgePausedTitle(true));
        Assert.Equal("WinOp Paused", UiText.BadgePausedTitle(false));
        Assert.Equal("AI の操作を一時停止しています", UiText.BadgePausedDetail(true));
        Assert.Equal("AI operations are paused", UiText.BadgePausedDetail(false));
        Assert.Equal("10秒", UiText.BadgeElapsed(true, 14));
        Assert.Equal("10s", UiText.BadgeElapsed(false, 14));
        Assert.Equal("0s", UiText.BadgeElapsed(false, 4));
        Assert.Equal("再開", UiText.BadgeResumeHint(true));
        Assert.Equal("Resume", UiText.BadgeResumeHint(false));
        Assert.Equal("停止", UiText.BadgePauseHint(true));
        Assert.Equal("Pause", UiText.BadgePauseHint(false));
        Assert.Equal(["Ctrl", "Alt", "Shift", "Backspace"], UiText.BadgeHotkeyKeys);
        Assert.Equal("Yu Gothic UI", UiText.Font(true));
        Assert.Equal("Segoe UI", UiText.Font(false));
    }

    [Theory]
    [InlineData("status", "状態の確認", "status check")]
    [InlineData("list_windows", "ウィンドウ一覧の取得", "listing windows")]
    [InlineData("snapshot", "画面の読み取り", "reading the screen")]
    [InlineData("screenshot", "画面の撮影", "screenshot")]
    [InlineData("focus_window", "ウィンドウの切り替え", "switching windows")]
    [InlineData("click", "クリック", "click")]
    [InlineData("scroll", "スクロール", "scrolling")]
    [InlineData("drag", "ドラッグ", "dragging")]
    [InlineData("type_text", "文字の入力", "typing")]
    [InlineData("press_keys", "キー操作", "key press")]
    [InlineData("invoke", "ボタンなどの操作", "pressing a button")]
    [InlineData("set_value", "値の設定", "setting a value")]
    [InlineData("selfcheck", "selfcheck", "selfcheck")]   // unknown: the tool name
    public void Action_words(string tool, string ja, string en)
    {
        Assert.Equal(ja, UiText.Action(true, tool));
        Assert.Equal(en, UiText.Action(false, tool));
    }

    [Fact]
    public void Every_language_has_the_same_keys() => Assert.Equal(UiText.En.Keys.Order(), UiText.Ja.Keys.Order());
}

public class OverlayGeometryTests
{
    [Fact]
    public void Ring_surrounds_the_frame_by_six_px()
    {
        var g = OverlayGeometry.RingFor(100, 200, 500, 500, 8);
        Assert.Equal(new Rect(94, 194, 412, 312), g.Window);
        Assert.Equal(new OverlayGeometry.RoundRect(0, 0, 413, 313, 28), g.Outer);
        Assert.Equal(new OverlayGeometry.RoundRect(7, 7, 406, 306, 14), g.Inner);
        Assert.Equal(0, OverlayGeometry.RingFor(0, 0, 10, 10, 0).Inner.Ellipse);
    }

    [Fact]
    public void Maximized_ring_is_inside_the_frame()
    {
        var g = OverlayGeometry.RingFor(0, 0, 1920, 1032, 0, inside: true); // a work area
        Assert.Equal(new Rect(0, 0, 1920, 1032), g.Window);
        Assert.Equal(new OverlayGeometry.RoundRect(0, 0, 1921, 1033, 0), g.Outer);
        Assert.Equal(new OverlayGeometry.RoundRect(6, 6, 1914, 1026, 0), g.Inner);
    }

    [Theory]
    [InlineData(0, 230)] [InlineData(100, 115)] [InlineData(199, 1)] [InlineData(200, 0)] [InlineData(5000, 0)] [InlineData(-5, 230)]
    public void Fade_alpha(long elapsedMs, int alpha) => Assert.Equal(alpha, OverlayGeometry.FadeAlpha(230, elapsedMs, 200));

    [Theory]
    [InlineData(0, 0)] [InlineData(70, 127)] [InlineData(140, 255)] [InlineData(500, 255)] [InlineData(-5, 0)]
    public void Fade_in_alpha(long elapsedMs, int alpha) => Assert.Equal(alpha, OverlayGeometry.FadeInAlpha(255, elapsedMs, 140));

    [Theory]
    [InlineData(19045, false, 0, 96u, 0)]    // Windows 10: square
    [InlineData(22631, true, 0, 96u, 0)]     // maximized: square
    [InlineData(22631, false, 0, 96u, 8)]
    [InlineData(22631, false, 2, 144u, 12)]  // ROUND at 150%
    [InlineData(22631, false, 3, 192u, 8)]   // ROUNDSMALL at 200%
    [InlineData(26100, false, 1, 96u, 0)]    // DONOTROUND
    public void Corner_radius(int build, bool zoomed, int pref, uint dpi, int radius) => Assert.Equal(radius, OverlayGeometry.CornerRadius(build, zoomed, pref, dpi));

    [Fact]
    public void Badge_bottom_right_of_work_area()
    {
        var b96 = OverlayGeometry.BadgeFor(new Rect(0, 0, 1920, 1040), 96);
        Assert.Equal(new Rect(1920 - 384 - 16 - 14, 1040 - 78 - 16 - 10, 384 + 28, 78 + 28), b96.Window);
        Assert.Equal(new Rect(14, 10, 384, 78), b96.Card);
        Assert.Equal(12, b96.CornerRadius);
        Assert.Equal(96, b96.Dpi);
        // Card sits 16px inside workArea's right and bottom edges
        Assert.Equal(1920 - 16, b96.Window.X + b96.Card.X + b96.Card.W);
        Assert.Equal(1040 - 16, b96.Window.Y + b96.Card.Y + b96.Card.H);

        var b144 = OverlayGeometry.BadgeFor(new Rect(0, 0, 2560, 1380), 144);
        Assert.Equal(new Rect(2560 - 576 - 24 - 21, 1380 - 117 - 24 - 15, 576 + 42, 117 + 42), b144.Window);
        Assert.Equal(new Rect(21, 15, 576, 117), b144.Card);
        Assert.Equal(18, b144.CornerRadius);
        Assert.Equal(144, b144.Dpi);

        Assert.Equal(b96, OverlayGeometry.BadgeFor(new Rect(0, 0, 1920, 1040), 0));
    }
}
