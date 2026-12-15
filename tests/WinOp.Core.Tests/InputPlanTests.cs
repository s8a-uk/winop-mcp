using WinOp.Core;
using WinOp.Core.Contract;
using Xunit;

namespace WinOp.Core.Tests;

public class TextPlanTests
{
    [Fact]
    public void Unicode_units_down_up_and_surrogate_pair_is_two_units()
    {
        var c = Assert.Single(TextPlan.Chunks("a😀"));
        Assert.Equal(3, c.Chars);
        Assert.Equal(6, c.Events.Count);
        Assert.All(c.Events, e => Assert.True(e.Unicode && e.Vk == 0));
        Assert.Equal(["😀"[0], "😀"[1]], c.Events.Skip(2).Where(e => !e.Up).Select(e => (char)e.Scan));
    }

    [Fact]
    public void Newline_and_tab_become_vk()
    {
        var c = Assert.Single(TextPlan.Chunks("\r\n\n\t"));
        Assert.Equal(4, c.Chars);
        Assert.Equal([0x0D, 0x0D, 0x09], c.Events.Where(e => !e.Up).Select(e => (int)e.Vk));
        Assert.All(c.Events, e => Assert.False(e.Unicode));
    }

    [Fact]
    public void Chunks_of_32_and_pairs_are_not_split()
    {
        var cs = TextPlan.Chunks(new string('a', 31) + "😀" + new string('b', 40));
        Assert.Equal([31, 32, 10], cs.Select(c => c.Chars));
    }

    // A Tab ends its chunk (type_text waits after it for the focus to move); a trailing Tab makes no empty chunk
    [Fact]
    public void Tab_ends_a_chunk() => Assert.Equal([2, 1], TextPlan.Chunks("前\t後").Select(c => c.Chars));

    [Fact]
    public void Empty_is_no_chunks() => Assert.Empty(TextPlan.Chunks(""));
}

public class KeySpecTests
{
    [Fact]
    public void Sequence_of_combos()
    {
        var r = KeySpec.Parse("ctrl+a delete enter");
        Assert.Equal(3, r.Count);
        Assert.Equal([0xA2, 0x41], r[0].Down.Select(e => (int)e.Vk));
        Assert.Equal([0x41, 0xA2], r[0].Up.Select(e => (int)e.Vk));
        Assert.All(r[0].Up, e => Assert.True(e.Up));
        Assert.True(r[1].Down[0].Extended);
        Assert.Equal(0x0D, r[2].Down[0].Vk);
    }

    [Theory]
    [InlineData("ctrl+shift+s", new[] { 0xA2, 0xA0, 0x53 })]
    [InlineData("alt+f4", new[] { 0xA4, 0x73 })]
    [InlineData("F1", new[] { 0x70 })]
    [InlineData("f24", new[] { 0x87 })]
    [InlineData("5", new[] { 0x35 })]
    [InlineData("pagedown", new[] { 0x22 })]
    [InlineData("ESC", new[] { 0x1B })]
    public void Known(string s, int[] vks) => Assert.Equal(vks, KeySpec.Parse(s).Single().Down.Select(e => (int)e.Vk));

    [Theory]
    [InlineData("hankaku/zenkaku")]
    [InlineData("0xF3")]
    [InlineData("ctrl+0xf4")]
    [InlineData("foo")]
    [InlineData("f25")]
    [InlineData("ctrl+")]
    [InlineData("ctrl")]
    [InlineData("a+b")]
    [InlineData("ctrl+ctrl+a")]
    [InlineData("ctrl+control+a")]
    [InlineData("")]
    public void Rejected(string s) => Assert.Throws<WinOpException>(() => KeySpec.Parse(s));
}
