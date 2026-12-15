using System.Text;
using WinOp.Core.Contract;

namespace WinOp.Core;

// Values for one snapshot element. Value is null = not read (other than Edit / ComboBox, no pattern, password)
public readonly record struct ElementInfo(int Depth, int ControlType, string Name, string? Value, bool Password,
    int X, int Y, int W, int H, bool Enabled, bool Offscreen, bool Focus,
    string AutomationId = "", string ClassName = "", long Hwnd = 0);

// Output format of snapshot. Pure formatting only; does not touch Win32
public static class SnapshotFormat
{
    public const string LimitedNotice = "insufficient privilege: this window belongs to a higher-integrity process, so its UI elements cannot be read from this server's privilege level. No elements were read; only the text of its child windows (WM_GETTEXT) is listed below.";
    public const string ChromiumNotice = "This read turned on the browser's accessibility; it stays on until the browser restarts.";
    public const int MaxText = 1000; // shortcut: names and values are cut at 1000 chars so a huge Edit cannot flood the response; make it a parameter when long text is needed

    public static string WindowLine(long hwnd, string cls, uint pid, int x, int y, int w, int h, string integrity, string access) =>
        $"window hwnd={hwnd} class={cls} pid={pid} rect=({x},{y},{w},{h}) integrity={integrity} access={access}";

    public static string Header(string snapshotId, int elements, int rejected, Truncation t, long ms) =>
        $"snapshot={snapshotId} elements={elements} rejected={rejected} truncated={TruncName(t)} ms={ms}";

    public static string TruncName(Truncation t) => t switch { Truncation.MaxElements => "max_elements", Truncation.Deadline => "deadline", _ => "none" };

    // `[e2] Edit "" id="box" class="Edit" hwnd=123 value="..." (130,130,220,28) focus`. id, class and hwnd are omitted when empty / 0. flags are focus / disabled / offscreen. A password prints `password` instead of value
    public static string Element(int index, ElementInfo e) => Element($"e{index}", e);

    public static string Element(string @ref, ElementInfo e)
    {
        var sb = new StringBuilder();
        sb.Append(' ', e.Depth * 2).Append($"[{@ref}] {ControlTypeName(e.ControlType)} \"{Escape(e.Name)}\"");
        if (e.AutomationId != "") sb.Append($" id=\"{Escape(e.AutomationId)}\"");
        if (e.ClassName != "") sb.Append($" class=\"{Escape(e.ClassName)}\"");
        if (e.Hwnd != 0) sb.Append($" hwnd={e.Hwnd}");
        if (e.Password) sb.Append(" password");
        else if (e.Value != null) sb.Append($" value=\"{Escape(e.Value)}\"");
        sb.Append($" ({e.X},{e.Y},{e.W},{e.H})");
        if (e.Focus) sb.Append(" focus");
        if (!e.Enabled) sb.Append(" disabled");
        if (e.Offscreen) sb.Append(" offscreen");
        return sb.ToString();
    }

    // The whole text block of a snapshot. The image of a limited window is a separate block added by the caller
    public static string Render(SnapshotResult r)
    {
        var w = r.Window;
        var win = WindowLine(w.Hwnd, w.Class, w.Pid, w.Bounds.X, w.Bounds.Y, w.Bounds.W, w.Bounds.H, w.Integrity, w.FullAccess ? "full" : "limited");
        if (r.Limited)
            return string.Join('\n', [win, LimitedNotice, $"child_texts={r.ChildTexts.Count}", .. r.ChildTexts.Select(t => ChildTextLine(t.Hwnd, t.Class, t.Text))]);
        var head = Header(r.SnapshotId!, r.Elements, r.Rejected, r.Truncated, r.Ms);
        var lines = r.Lines.Select(l => l switch
        {
            SnapshotLine.Element e => Element(e.Ref, e.Info),
            SnapshotLine.Win32 x => x.Text,
            _ => throw new ArgumentException("unknown snapshot line", nameof(r)),
        });
        return string.Join('\n', r.ChromiumNotice ? [win, head, ChromiumNotice, .. lines] : [win, head, .. lines]);
    }

    // Line for stage 2 (Win32 messages). indent is the owning element's indent + 2. No ref. Item contents are escaped to stay on one line
    public enum TreeState { Leaf, Collapsed, Expanded }

    public static string Win32Line(int indent, string text) => new string(' ', indent) + "win32: " + text;

    public static string TreeItemLine(int indent, int depth, string text, TreeState state) =>
        new string(' ', indent + 2 + depth * 2) + Escape(text) + state switch { TreeState.Collapsed => " [collapsed]", TreeState.Expanded => " [expanded]", _ => "" };

    public static string ComboLine(int indent, int selected, IReadOnlyList<string> items, int total) =>
        Win32Line(indent, $"items={total} selected={selected}: " + string.Join(" | ", items.Select(i => $"\"{Escape(i)}\"")) + (total > items.Count ? $" (truncated: first {items.Count} of {total})" : ""));

    public static string ListItemDataLine(int indent, IReadOnlyList<long> data, int total) =>
        Win32Line(indent, $"owner-draw list without item strings: items={total} itemData={string.Join(" | ", data)}" + (total > data.Count ? $" (truncated: first {data.Count} of {total})" : "") + ". Display text is not available; read the image.");

    public static string ChildTextLine(long hwnd, string cls, string text) => $"child hwnd={hwnd} class={cls} text=\"{Escape(text)}\"";

    // String placed inside quotes. Escapes \ " and control characters to stay on one line
    public static string Escape(string s)
    {
        var clipped = s.Length > MaxText;
        var keep = clipped && char.IsHighSurrogate(s[MaxText - 1]) ? MaxText - 1 : MaxText; // never end on half a surrogate pair (JSON makes it U+FFFD)
        var sb = new StringBuilder();
        foreach (var c in clipped ? s.AsSpan(0, keep) : s)
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case < ' ': sb.Append($"\\u{(int)c:x4}"); break;
                default: sb.Append(c); break;
            }
        if (clipped) sb.Append($"…(+{s.Length - keep} chars)");
        return sb.ToString();
    }

    // UIA_*ControlTypeId (50000-50040, checked against UIAutomationClient.h)
    static readonly string[] Names =
    [
        "Button", "Calendar", "CheckBox", "ComboBox", "Edit", "Hyperlink", "Image", "ListItem", "List", "Menu", "MenuBar", "MenuItem",
        "ProgressBar", "RadioButton", "ScrollBar", "Slider", "Spinner", "StatusBar", "Tab", "TabItem", "Text", "ToolBar", "ToolTip",
        "Tree", "TreeItem", "Custom", "Group", "Thumb", "DataGrid", "DataItem", "Document", "SplitButton", "Window", "Pane", "Header",
        "HeaderItem", "Table", "TitleBar", "Separator", "SemanticZoom", "AppBar",
    ];
    public const int Edit = 50004, ComboBox = 50003, Document = 50030;

    public static string ControlTypeName(int id) => id >= 50000 && id - 50000 < Names.Length ? Names[id - 50000] : $"Unknown({id})";
}
