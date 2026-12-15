using WinOp.Core;
using Xunit;

public class RemoteStructsTests
{
    [Fact]
    public void TvItem_layout_x64()
    {
        var b = RemoteStructs.BuildTvItem(0x1122334455, 0x7788, 511);
        Assert.Equal(56, b.Length);
        Assert.Equal(0x9u, BitConverter.ToUInt32(b, 0)); // TEXT|STATE. PARAM (lParam) is not requested
        Assert.Equal(0x1122334455, BitConverter.ToInt64(b, 8));
        Assert.Equal(0x20u, BitConverter.ToUInt32(b, 20));
        Assert.Equal(0x7788, BitConverter.ToInt64(b, 24));
        Assert.Equal(511, BitConverter.ToInt32(b, 32));
    }

    [Fact]
    public void TvItem_state()
    {
        var b = new byte[56];
        Assert.False(RemoteStructs.TvItemExpanded(b));
        BitConverter.GetBytes(0x22u).CopyTo(b, 16);
        Assert.True(RemoteStructs.TvItemExpanded(b));
    }

    [Fact]
    public void Utf16Z_stops_at_nul_and_at_max()
    {
        var b = System.Text.Encoding.Unicode.GetBytes("ab\0cd");
        Assert.Equal("ab", RemoteStructs.ReadUtf16Z(b, 0, 10));
        Assert.Equal("a", RemoteStructs.ReadUtf16Z(b, 0, 1));
        Assert.Equal("b", RemoteStructs.ReadUtf16Z(b, 2, 1));
    }

    [Theory]
    [InlineData(0x10u, true)] [InlineData(0x30u, true)] [InlineData(0x210u, false)] [InlineData(0x3u, false)]
    public void Combo_ownerdraw_without_strings(uint style, bool expected) => Assert.Equal(expected, RemoteStructs.ComboOwnerDrawNoStrings(style));

    [Theory]
    [InlineData(0x10u, true)] [InlineData(0x20u, true)] [InlineData(0x50u, false)] [InlineData(0x1u, false)]
    public void List_ownerdraw_without_strings(uint style, bool expected) => Assert.Equal(expected, RemoteStructs.ListOwnerDrawNoStrings(style));

    [Fact]
    public void Win32_lines()
    {
        Assert.Equal("    win32: items=2 selected=0: \"a\" | \"b\"", SnapshotFormat.ComboLine(4, 0, ["a", "b"], 2));
        Assert.Contains("(truncated: first 1 of 5)", SnapshotFormat.ComboLine(4, -1, ["a"], 5));
        Assert.Equal("      tv-root [collapsed]", SnapshotFormat.TreeItemLine(4, 0, "tv-root", SnapshotFormat.TreeState.Collapsed));
        Assert.Equal("        tv-child", SnapshotFormat.TreeItemLine(4, 1, "tv-child", SnapshotFormat.TreeState.Leaf));
        Assert.Contains("itemData=2001 | 2002", SnapshotFormat.ListItemDataLine(4, [2001, 2002], 2));
    }
}
