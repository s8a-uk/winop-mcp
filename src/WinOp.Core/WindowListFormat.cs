using WinOp.Core.Contract;

namespace WinOp.Core;

// Text of list_windows: `windows=N` then one line per window
public static class WindowListFormat
{
    public static string Render(IReadOnlyList<WindowInfo> windows) =>
        $"windows={windows.Count}\n" + string.Join('\n', windows.Select(Line));

    // unknown integrity is treated as limited, to be safe; access notes that with "(assumed)"
    public static string Line(WindowInfo w) =>
        $"window hwnd={w.Hwnd} title=\"{w.Title.Replace("\\", "\\\\").Replace("\"", "\\\"").ReplaceLineEndings(" ")}\" class={w.Class} pid={w.Pid} proc={w.ProcessName} rect=({w.Bounds.X},{w.Bounds.Y},{w.Bounds.W},{w.Bounds.H}) state={State(w.State)}{(w.Foreground ? " foreground" : "")} integrity={w.Integrity} access={(w.FullAccess ? "full" : "limited")}{(w.AccessAssumed ? "(assumed)" : "")}";

    static string State(WindowState s) => s switch { WindowState.Minimized => "minimized", WindowState.Maximized => "maximized", _ => "normal" };
}
