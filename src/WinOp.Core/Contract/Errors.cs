namespace WinOp.Core.Contract;

public enum ErrorCode { SecureDesktopOrLocked, BlockedByPrivilege, UserActive, PausedByUser, WindowNotFound, HungWindow,
                        Timeout, StaleElement, StaleCapture, ForegroundDenied, Occluded, InputBlocked, NotSupported, Internal }
public sealed class WinOpException(ErrorCode code, string message) : Exception(message) { public ErrorCode Code { get; } = code; }
public static class ErrorCodes
{
    // secure_desktop_or_locked ... internal
    public static string Wire(ErrorCode c) => c switch
    {
        ErrorCode.SecureDesktopOrLocked => "secure_desktop_or_locked",
        ErrorCode.BlockedByPrivilege => "blocked_by_privilege",
        ErrorCode.UserActive => "user_active",
        ErrorCode.PausedByUser => "paused_by_user",
        ErrorCode.WindowNotFound => "window_not_found",
        ErrorCode.HungWindow => "hung_window",
        ErrorCode.Timeout => "timeout",
        ErrorCode.StaleElement => "stale_element",
        ErrorCode.StaleCapture => "stale_capture",
        ErrorCode.ForegroundDenied => "foreground_denied",
        ErrorCode.Occluded => "occluded",
        ErrorCode.InputBlocked => "input_blocked",
        ErrorCode.NotSupported => "not_supported",
        _ => "internal",
    };
}

public enum StopReason { ForegroundChanged, UserActive, PausedByUser, Cancelled } // foreground_changed / user_active / paused_by_user / cancelled (the client cancelled or went away)
