using WinOp.Core;
using Xunit;

public class ClassifyTests
{
    [Theory]
    [InlineData(0x1000u, "low")] [InlineData(0x2000u, "medium")] [InlineData(0x2100u, "medium")] [InlineData(0x3000u, "high")] [InlineData(0x4000u, "system")]
    public void Integrity_names(uint rid, string name) => Assert.Equal(name, Classify.IntegrityName(rid));

    [Theory]
    [InlineData("medium", false, "medium", true, true)]
    [InlineData("medium", false, "low", true, true)]
    [InlineData("medium", false, "high", false, false)]
    [InlineData("medium", true, "high", false, true)]      // uiAccess: input crosses UIPI, UIA reads do not
    [InlineData("medium", true, "system", false, true)]
    [InlineData("high", false, "high", true, true)]
    [InlineData("high", true, "unknown", false, false)]    // unreadable target allows neither, even with uiAccess
    [InlineData("medium", false, "unknown", false, false)]
    public void Access(string self, bool uiAccess, string target, bool read, bool input) => Assert.Equal((read, input), Classify.Access(self, uiAccess, target));

    [Theory]
    [InlineData("SysTreeView32", Classify.Win32Kind.Tree)]
    [InlineData("WindowsForms10.SysTreeView32.app.0.141b42a_r6_ad1", Classify.Win32Kind.Tree)]
    [InlineData("ComboBox", Classify.Win32Kind.Combo)]
    [InlineData("WindowsForms10.COMBOBOX.app.0.141b42a_r6_ad1", Classify.Win32Kind.Combo)]
    [InlineData("ListBox", Classify.Win32Kind.List)]
    [InlineData("WindowsForms10.LISTBOX.app.0.141b42a_r6_ad1", Classify.Win32Kind.List)]
    [InlineData("WindowsForms10.Window.8.app.0.141b42a_r6_ad1", Classify.Win32Kind.None)]
    [InlineData("combobox", Classify.Win32Kind.None)]       // the plain class must match exactly
    [InlineData("ComboBoxEx32", Classify.Win32Kind.None)]
    [InlineData("Edit", Classify.Win32Kind.None)]
    public void Win32_kind(string cls, Classify.Win32Kind kind) => Assert.Equal(kind, Classify.Win32(cls));

    [Theory]
    [InlineData("Button", 0x50010000, true)]   // BS_PUSHBUTTON | WS_TABSTOP ...
    [InlineData("Button", 0x1, true)]          // BS_DEFPUSHBUTTON
    [InlineData("Button", 0xB, true)]          // BS_OWNERDRAW
    [InlineData("Button", 0xE, true)]          // BS_COMMANDLINK
    [InlineData("Button", 0x3, false)]         // BS_AUTOCHECKBOX
    [InlineData("Button", 0x9, false)]         // BS_AUTORADIOBUTTON
    [InlineData("Button", 0x7, false)]         // BS_GROUPBOX
    [InlineData("button", 0x0, false)]
    [InlineData("WindowsForms10.BUTTON.app.0.141b42a_r6_ad1", 0x0, false)] // WinForms has its own UIA provider
    public void Push_button(string cls, long style, bool push) => Assert.Equal(push, Classify.IsPushButton(cls, style));

    [Theory]
    [InlineData(0x84800000L, true)]   // WS_POPUP | WS_CLIPSIBLINGS | WS_BORDER: a combo drop-down
    [InlineData(0x96000000L, true)]   // WS_POPUP | WS_VISIBLE | WS_CLIPSIBLINGS | WS_CLIPCHILDREN: a WPF Popup
    [InlineData(0x94C80000L, false)]  // WS_POPUP | WS_CAPTION | WS_SYSMENU: a dialog
    [InlineData(0x16CF0000L, false)]  // WS_OVERLAPPEDWINDOW
    public void Popup_style(long style, bool popup) => Assert.Equal(popup, Classify.IsPopupStyle(style));

    [Theory]
    [InlineData("Chrome_WidgetWin_1", true)] [InlineData("Chrome_RenderWidgetHostHWND", true)] [InlineData("chrome_widgetwin_1", false)] [InlineData("MozillaWindowClass", false)]
    public void Chromium(string cls, bool chromium) => Assert.Equal(chromium, Classify.IsChromium(cls));
}
