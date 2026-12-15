namespace WinOp.Core.Contract;

public enum WindowState { Normal, Minimized, Maximized }

public sealed record MonitorInfo(int Index, string Device, bool Primary, Rect Bounds, Rect WorkArea, int Dpi);
public sealed record StatusResult(string Integrity, bool UiAccess, string ElevationType, string InputDesktop,
                                  bool Paused, long? LastPhysicalInputMs, IReadOnlyList<MonitorInfo> Monitors, bool HooksInstalled = true);
public sealed record WindowInfo(nint Hwnd, string Title, string Class, uint Pid, string ProcessName, Rect Bounds, WindowState State,
                                bool Foreground, string Integrity, bool FullAccess, bool AccessAssumed);
public sealed record WindowHeader(nint Hwnd, string Class, uint Pid, Rect Bounds, string Integrity, bool FullAccess);
public abstract record SnapshotLine
{
    public sealed record Element(string Ref, ElementInfo Info) : SnapshotLine;
    public sealed record Win32(string Text) : SnapshotLine;                          // an indented `win32:` line and its item lines
}
public sealed record ChildText(nint Hwnd, string Class, string Text);
public sealed record SnapshotResult(WindowHeader Window, bool Limited,
    string? SnapshotId, int Elements, int Rejected, Truncation Truncated, long Ms, bool ChromiumNotice, IReadOnlyList<SnapshotLine> Lines,   // when Limited=false
    IReadOnlyList<ChildText> ChildTexts, ScreenshotResult? Image, ErrorCode? ImageError);                                                    // when Limited=true
public sealed record ScreenshotResult(byte[] Png, string CaptureId, int Width, int Height, double Scale, ScreenPoint Origin,
                                      bool MinimizedProcedure, bool AllBlack);
public sealed record ClickResult(ScreenPoint At);
public sealed record ScrollResult(ScreenPoint At, int Scrolled, int Amount, StopReason? Stopped);
public sealed record DragResult(ScreenPoint From, ScreenPoint To, bool Completed, StopReason? Stopped);
public sealed record TypeResult(int Sent, int Total, bool ImeWasOpen, bool ImeRestored, StopReason? Stopped, bool? Landed);
public sealed record KeysResult(int Sent, int Total, bool ImeWasOpen, bool ImeRestored, StopReason? Stopped);
public sealed record SetValueResult(string? Value);                                  // null = password field (not read back)
public sealed record SelfCheckResult(bool Ok, IReadOnlyList<string> Lines);          // lines such as `ok   token: ...` / `FAIL ...` / `selfcheck: ok`
