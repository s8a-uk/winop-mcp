using WinOp.Core;
using Xunit;

public class InputMathTests
{
    [Theory]
    [InlineData(0, 0, 1920, 0)]
    [InlineData(1919, 0, 1920, 65502)]    // ceil(1919 * 65536 / 1920) = ceil(65501.87)
    [InlineData(-1280, -1280, 3200, 0)]   // left monitor at negative x
    [InlineData(1, 0, 3, 21846)]          // ceil(21845.33): floor(21846 * 3 / 65536) = 1, the target pixel
    public void Normalize_rounds_up(int x, int origin, int size, int expected) => Assert.Equal(expected, InputMath.Normalize(x, origin, size));

    [Fact]
    public void Normalized_value_lands_on_the_pixel()
    {
        foreach (var (size, origin) in new[] { (1920, 0), (3200, -1280), (2561, 7) })
            for (var x = origin; x < origin + size; x += 37)
                Assert.Equal(x - origin, (int)((long)InputMath.Normalize(x, origin, size) * size / 65536));
    }

    [Theory]
    [InlineData(0, 0, true)] [InlineData(-1281, 0, false)] [InlineData(-1280, 0, true)] [InlineData(1919, 1079, true)] [InlineData(1920, 0, false)] [InlineData(0, 1080, false)]
    public void Virtual_screen_bounds(int x, int y, bool inside) => Assert.Equal(inside, InputMath.InVirtualScreen(x, y, -1280, 0, 3200, 1080));

    [Fact]
    public void Empty_virtual_screen_is_outside() => Assert.False(InputMath.InVirtualScreen(0, 0, 0, 0, 0, 1080));

    [Theory]
    [InlineData(0, 0, 10, 0, 10)]      // short: at least 10
    [InlineData(0, 0, 300, 400, 33)]   // 500 / 15
    [InlineData(0, 0, 3000, 0, 60)]    // long: at most 60
    public void Drag_steps(int x1, int y1, int x2, int y2, int steps) => Assert.Equal(steps, InputMath.DragSteps(x1, y1, x2, y2));

    [Fact]
    public void Drag_points_end_at_the_target()
    {
        Assert.Equal((13, 98), InputMath.DragPoint(10, 100, 40, 80, 1, 10));
        Assert.Equal((40, 80), InputMath.DragPoint(10, 100, 40, 80, 10, 10));
    }

    [Theory]
    [InlineData(0, 100)] [InlineData(32, 164)] [InlineData(1450, 3000)] [InlineData(5000, 3000)]
    public void Drain_ms(int sent, int ms) => Assert.Equal(ms, InputMath.DrainMs(sent));
}

public class QtPostPlanTests
{
    [Theory]
    [InlineData("Qt5QWindowIcon", true)] [InlineData("Qt000QWindowIcon", true)] [InlineData("Qt6QWindowToolSaveBits", true)]
    [InlineData("QWindowIcon", false)] [InlineData("Qt5Window", false)] [InlineData("qt5QWindowIcon", false)]
    public void Is_qt(string cls, bool qt) => Assert.Equal(qt, QtPostPlan.IsQt(cls));

    [Fact]
    public void Chars_are_posted_and_real_keys_go_first_then_wait()
    {
        // "あ\nい" -> post あ, wait 50, Enter as a real key, wait 50, post い
        var steps = QtPostPlan.Split(TextPlan.Chunks("あ\nい").Single().Events);
        Assert.Collection(steps,
            s => Assert.Equal(new QtPostPlan.Step.PostChar('あ'), s),
            s => Assert.IsType<QtPostPlan.Step.Wait50>(s),
            s => Assert.Equal([0x0D, 0x0D], Assert.IsType<QtPostPlan.Step.Keys>(s).Events.Select(e => (int)e.Vk)),
            s => Assert.IsType<QtPostPlan.Step.Wait50>(s),
            s => Assert.Equal(new QtPostPlan.Step.PostChar('い'), s));
    }

    [Fact]
    public void Surrogate_pairs_go_as_real_keys_with_the_keys_around_them()
    {
        // "a😀\tb" -> post a, wait, then 😀 (4 unicode events) and Tab as real keys, wait, post b
        var steps = TextPlan.Chunks("a😀\tb").SelectMany(c => QtPostPlan.Split(c.Events)).ToList();
        Assert.Collection(steps,
            s => Assert.Equal(new QtPostPlan.Step.PostChar('a'), s),
            s => Assert.IsType<QtPostPlan.Step.Wait50>(s),
            s => Assert.Equal(["😀"[0], "😀"[0], "😀"[1], "😀"[1], '\0', '\0'], Assert.IsType<QtPostPlan.Step.Keys>(s).Events.Select(e => e.Unicode ? (char)e.Scan : '\0')),
            s => Assert.Equal(new QtPostPlan.Step.PostChar('b'), s)); // the wait after the Tab is type_text's (the Tab ends its chunk)
        Assert.Empty(QtPostPlan.Split([]));
    }
}

public class PauseHotkeyTests
{
    static (bool, bool) Step(uint msg, uint vk, bool ctrl, bool alt, bool shift) { var held = false; return PauseHotkey.Step(msg, vk, ctrl, alt, shift, ref held); }

    [Theory]
    [InlineData(0x100u, 0x08u, true, true, true, true)]   // WM_KEYDOWN
    [InlineData(0x104u, 0x08u, true, true, true, true)]   // WM_SYSKEYDOWN (Alt is held)
    [InlineData(0x101u, 0x08u, true, true, true, false)]  // key up
    [InlineData(0x100u, 0x2Eu, true, true, true, false)]  // Delete, not Backspace
    [InlineData(0x100u, 0x08u, false, true, true, false)]
    [InlineData(0x100u, 0x08u, true, false, true, false)]
    [InlineData(0x100u, 0x08u, true, true, false, false)]
    public void Toggle(uint msg, uint vk, bool ctrl, bool alt, bool shift, bool toggles) => Assert.Equal(toggles, Step(msg, vk, ctrl, alt, shift).Item1);

    // Held down with key repeats, then released: one toggle, and every event of that Backspace is swallowed
    [Fact]
    public void Held_toggles_once()
    {
        var held = false;
        var events = new (uint Msg, bool Mods)[] { (0x104, true), (0x104, true), (0x104, true), (0x100, false), (0x105, true) }; // repeats go on after a modifier is let go
        var steps = events.Select(e => PauseHotkey.Step(e.Msg, 0x08, e.Mods, e.Mods, e.Mods, ref held)).ToList();
        Assert.Equal(1, steps.Count(s => s.Toggle));
        Assert.All(steps, s => Assert.True(s.Swallow));
        Assert.False(held);
        Assert.Equal((true, true), PauseHotkey.Step(0x104, 0x08, true, true, true, ref held)); // the next press toggles again
    }

    // A plain Backspace (not the stop key) passes through, including its release
    [Fact]
    public void Plain_backspace_passes()
    {
        var held = false;
        Assert.Equal((false, false), PauseHotkey.Step(0x100, 0x08, false, false, false, ref held));
        Assert.Equal((false, false), PauseHotkey.Step(0x101, 0x08, false, false, false, ref held));
    }
}
