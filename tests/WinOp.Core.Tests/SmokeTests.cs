using WinOp.Core.Contract;
using Xunit;

// Proves the test project builds and runs against the contract
public class SmokeTests
{
    [Fact]
    public void WireCodesAreTheLegacyStrings()
    {
        Assert.Equal(
            "secure_desktop_or_locked blocked_by_privilege user_active paused_by_user window_not_found hung_window timeout stale_element stale_capture foreground_denied occluded input_blocked not_supported internal",
            string.Join(' ', Enum.GetValues<ErrorCode>().Select(ErrorCodes.Wire)));
    }
}
