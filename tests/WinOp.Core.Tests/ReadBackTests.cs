using WinOp.Core;
using Xunit;

namespace WinOp.Core.Tests;

public class ReadBackTests
{
    [Theory]
    [InlineData("あい", "", "あい", true)]
    [InlineData("あい", "前あい", "前あいあい", true)]   // typed twice: counted, not just contained
    [InlineData("あい", "あい", "あい", false)]        // was already there, nothing new arrived
    [InlineData("12あい", "", "12", false)]           // the field dropped characters
    [InlineData("a\nb", "", "a\r\nb", true)]          // Win32 edit reports CRLF
    [InlineData("a\r\nb", "", "a\rb", true)]          // RichEdit reports CR
    [InlineData("a\nb", "", "", null)]                // Enter may have sent the message
    [InlineData("a\tb", "", "a", null)]               // Tab may have moved focus
    [InlineData("", "", "", null)]
    [InlineData("untitled", "untitled_1.txt", "untitled", true)] // typed over the selected text that contained it
    [InlineData("ab", "xab", "xa", false)]                        // changed, but the typed text is no longer there
    public void Landed(string typed, string before, string after, bool? expected) =>
        Assert.Equal(expected, ReadBack.Landed(typed, before, after));

    [Fact]
    public void Unreadable_field_is_unknown()
    {
        Assert.Null(ReadBack.Landed("a", null, "a"));
        Assert.Null(ReadBack.Landed("a", "", null));
    }
}
