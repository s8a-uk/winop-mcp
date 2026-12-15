using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WinOp.Core;
using WinOp.Core.Contract;
using static WinOp.ToolRunner;

namespace WinOp;

// The 12 MCP tools: names, parameters, defaults, ReadOnly and descriptions (the contract the model reads).
// Each tool only checks argument shapes (ToolArgs), calls the service and formats the result; the service does the desktop gate, ranges and safety checks
[McpServerToolType]
public sealed class Tools
{
    [McpServerTool(Name = "status", ReadOnly = true), Description("Server version, privilege (integrity, uiAccess, elevationType), input desktop name, paused (the user stopped AI input with Ctrl+Alt+Shift+Backspace), lastPhysicalInputMs (ms since the last physical keyboard/mouse input, null if none since start), hooksInstalled (false: input tools refuse with input_blocked), monitors (index, device name \\\\.\\DISPLAYn, primary, rect and workArea as (x,y,w,h) in the same physical-px virtual-screen coordinates as list_windows / snapshot / click, dpi, scalePercent), and listen addresses.")]
    public static CallToolResult Status() => Run("status", () => ToolJson.Status(App.Service.Status(), App.Version, App.Listen));

    [McpServerTool(Name = "list_windows", ReadOnly = true), Description("List visible top-level windows, one line each: hwnd, title, class, pid, process name, rect (x,y,w,h in physical px), state (normal|minimized|maximized), `foreground` on the foreground window, target integrity, access (full|limited; `limited(assumed)` when the integrity could not be read). Untitled windows are skipped unless include_untitled=true. Errors: secure_desktop_or_locked.")]
    public static CallToolResult ListWindows(bool include_untitled = false) => Run("list_windows", () => WindowListFormat.Render(App.Service.ListWindows(include_untitled)));

    [McpServerTool(Name = "snapshot", ReadOnly = true), Description("Read a window's UI element tree (UI Automation). Header lines (window, then snapshot=sN elements rejected truncated ms), then one indented line per element: [eN] Type \"name\" id class hwnd value (x,y,w,h in physical px) flags. Password fields print `password` without a value. For classic controls with a window handle, extra `win32:` lines (no refs) follow the element's children: SysTreeView32 (all items with [collapsed]/[expanded], read-only), ComboBox (all items and selected index), owner-draw ListBox without strings (itemData only; read the image for text). eN numbers are unique across the whole server (they keep increasing across snapshots and windows). A ref is valid only while it belongs to its window's latest snapshot (the 4 latest snapshots, 2 minutes); use it with click / invoke / set_value (no hwnd needed). If the window needs higher privilege than this server has, no elements are read: a notice, child-window texts and a screenshot image (+ its JSON, same as the screenshot tool) are returned instead. max_elements (1-20000, default 2000) caps the element count; deadline_ms (1-8000, default 5000) limits the whole read (on expiry, truncated=deadline). Errors: secure_desktop_or_locked, window_not_found, hung_window, timeout.")]
    public static CallToolResult Snapshot(long hwnd, int max_elements = Limits.MaxElementsDefault, int deadline_ms = Limits.DeadlineMsDefault) =>
        RunBlocks("snapshot", () =>
        {
            var r = App.Service.Snapshot((nint)hwnd, max_elements, deadline_ms);
            List<ContentBlock> blocks = [new TextContentBlock { Text = SnapshotFormat.Render(r) }];
            if (!r.Limited) return blocks;
            // Unreadable windows are filled in with an image. If capture failed, the text gathered so far is still returned
            if (r.Image is { } img) blocks.AddRange(Shot(img));
            else blocks.Add(new TextContentBlock { Text = $"screenshot: not available ({ErrorCodes.Wire(r.ImageError ?? ErrorCode.Internal)})" });
            return blocks;
        });

    [McpServerTool(Name = "focus_window"), Description("Bring a window to the foreground, restoring it first if minimized (SetForegroundWindow, no workarounds). Errors: secure_desktop_or_locked, paused_by_user (the user pressed Ctrl+Alt+Shift+Backspace; it stays paused until they press it again: do not retry, tell the user), window_not_found, blocked_by_privilege (target needs higher privilege), user_active (physical input within 1000 ms), foreground_denied (Windows refused), input_blocked (input hooks are not installed). Returns {\"foreground\":true} on success.")]
    public static CallToolResult FocusWindow(long hwnd) => Run("focus_window", () => { App.Service.FocusWindow((nint)hwnd); return ToolJson.Focus(); });

    const string ImeNote = "The IME of the target's focused control is closed before sending and restored afterwards; composing text (if any) is committed when the IME is closed, and whether composition is in progress cannot be known beforehand. Keys go to whichever control has keyboard focus inside the target window (the window being foreground is not enough): click the field (or use set_value) first. A minimized target is restored and brought to the foreground first. Sends nothing if the target is not foreground; before each step it re-checks that the target is still foreground and that there was no physical input within 1000 ms, otherwise it stops. Returns JSON {sent, total, imeWasOpen, imeRestored, stoppedReason (null if completed: foreground_changed | user_active | paused_by_user | cancelled (the request was cancelled or the client went away))}. Errors: secure_desktop_or_locked, paused_by_user (the user pressed Ctrl+Alt+Shift+Backspace; it stays paused until they press it again: do not retry, tell the user), window_not_found, blocked_by_privilege, user_active, foreground_denied, input_blocked (SendInput accepted fewer events, or input hooks are not installed).";

    [McpServerTool(Name = "type_text"), Description("Type text into the window's focused control via SendInput (KEYEVENTF_UNICODE, 32 chars at a time; when the focused field's text is readable, each chunk waits until the field shows it, so slow apps take longer but nothing is left in flight after a stop; newline = Enter, tab = Tab key: in a browser textarea Tab moves focus and the rest goes elsewhere, so avoid tab there). In Qt windows (Telegram, LINE, ...) characters are posted as WM_CHAR instead, because Qt garbles non-ASCII VK_PACKET input; Enter and Tab are still real keys. sent/total count UTF-16 units. landed: true if the focused field's text (UIA Value or Text, read before and after) now holds the typed text once more; false if not (the field dropped or changed characters, or the keys went elsewhere): look with snapshot or screenshot before retyping, which may duplicate text; null if it cannot be told (no readable focused field, a password field, text with newline/tab that is no longer there, or the input stopped). " + ImeNote)]
    public static CallToolResult TypeText(long hwnd, string text, CancellationToken cancellationToken) => Run("type_text", () => ToolJson.Typing(App.Service.TypeText((nint)hwnd, text ?? "", cancellationToken)));

    [McpServerTool(Name = "press_keys"), Description("Press keys in the window, space-separated in order; '+' joins a simultaneous combo, e.g. \"ctrl+a delete enter\", \"alt+f4\". Keys: letters, digits, F1-F24, arrows, home/end/pageup/pagedown, insert/delete, tab, enter, esc, backspace, space; modifiers ctrl/shift/alt. Half/full-width keys (0xF3/0xF4) are rejected (not_supported). Modifiers are always released. sent/total count combos. " + ImeNote)]
    public static CallToolResult PressKeys(long hwnd, string keys, CancellationToken cancellationToken) => Run("press_keys", () => ToolJson.Keys(App.Service.PressKeys((nint)hwnd, keys, cancellationToken)));

    [McpServerTool(Name = "click"), Description("Click with the mouse. Give exactly one of: ref (an element from the latest snapshot of its window: clicks the center of its current rectangle), or capture_id + x + y (a point in the image returned by screenshot; screen = origin + image / scale; the window must not have moved or resized since). Brings the window to the foreground first (restoring it if minimized), moves the real cursor (it stays there), and refuses with `occluded` if another window is on top at that point. button: left | right | middle; count: 1 or 2 (double click). Returns {\"x\":..,\"y\":..} (screen point, physical px). Errors: secure_desktop_or_locked, paused_by_user (the user pressed Ctrl+Alt+Shift+Backspace; it stays paused until they press it again: do not retry, tell the user), window_not_found, blocked_by_privilege, user_active, foreground_denied, stale_element (ref not in its window's latest snapshot, expired, or the element is gone), stale_capture (unknown/expired capture_id, or the window moved/resized), occluded, input_blocked, timeout (UIA lookup for ref timed out), not_supported (bad arguments, off-screen element, or point outside the image or screen).")]
    public static CallToolResult Click(string? @ref = null, string? capture_id = null, int? x = null, int? y = null, string button = "left", int count = 1) => Run("click", () =>
    {
        var at = ToolArgs.Point(@ref, capture_id, x, y);
        return ToolJson.Click(App.Service.Click(at, ToolArgs.Button(button, allowMiddle: true), count));
    });

    const string PointErrors = "Errors: secure_desktop_or_locked, paused_by_user (the user pressed Ctrl+Alt+Shift+Backspace; it stays paused until they press it again: do not retry, tell the user), window_not_found, blocked_by_privilege, user_active, foreground_denied, stale_element, stale_capture, occluded, input_blocked, timeout (UIA lookup for ref timed out), not_supported (bad arguments, off-screen element, or point outside the image or screen).";

    [McpServerTool(Name = "scroll"), Description("Scroll with the mouse wheel at a point: ref (center of an element from the latest snapshot of its window) or capture_id + x + y (a point in a screenshot image, as for click). Works where UI Automation cannot scroll (custom-drawn views, browsers, ...); take a screenshot afterwards to see the result. direction: down | up | left | right; amount: wheel notches, 1-50 (default 3; one notch is usually about 3 lines). Brings the window to the foreground first (restoring it if minimized), moves the real cursor there (it stays), refuses with `occluded` if another window is on top at that point. Notches are sent one at a time and it stops early on physical input or a pause. Returns {x, y, scrolled, amount, stoppedReason (null if completed: user_active | paused_by_user)}. " + PointErrors)]
    public static CallToolResult Scroll(string? @ref = null, string? capture_id = null, int? x = null, int? y = null, string direction = "down", int amount = 3) => Run("scroll", () =>
    {
        var at = ToolArgs.Point(@ref, capture_id, x, y);
        return ToolJson.Scroll(App.Service.Scroll(at, ToolArgs.Direction(direction), amount));
    });

    [McpServerTool(Name = "drag"), Description("Drag with the mouse: press at the start point, move to the end point in small steps, release. Start: ref, or capture_id + x + y. End: to_ref, or to_x + to_y (in the same capture_id image). The end may be in another window if given by to_ref. Use it for sliders, scroll bars, splitters, reordering, selecting a range, drag and drop. Brings the start window to the foreground first (restoring it if minimized), moves the real cursor (it stays at the end), refuses with `occluded` if another window is on top at either point. button: left (default) | right. If the user touches the mouse or keyboard or pauses during the drag, the cursor is moved back to the start and only then released, so nothing is dropped at a random place (the app may still treat it as a tiny drag). Returns {from:{x,y}, to:{x,y}, completed, stoppedReason (null if completed: user_active | paused_by_user)}. " + PointErrors)]
    public static CallToolResult Drag(string? @ref = null, string? capture_id = null, int? x = null, int? y = null, string? to_ref = null, int? to_x = null, int? to_y = null, string button = "left") => Run("drag", () =>
    {
        var b = ToolArgs.Button(button, allowMiddle: false); // the button is checked before the point
        var (from, to) = ToolArgs.DragTargets(@ref, capture_id, x, y, to_ref, to_x, to_y);
        return ToolJson.Drag(App.Service.Drag(from, to, b));
    });

    [McpServerTool(Name = "invoke"), Description("Invoke an element (UIA InvokePattern: button, link, menu item ...) by ref from the latest snapshot of its window. No foreground change and no cursor movement, so it also works on windows behind others (a Win32 push button gets WM_COMMAND/BN_CLICKED at its parent instead, because UIA's Win32 proxy brings its window to the front). Caution: if the invoked action opens a modal dialog, the call may not return until the dialog closes; the call returns `timeout` after about 3 s (UIA transaction timeout; the dialog stays open, and snapshots of that window time out until it is closed). If a call does not return within 12.5 s the UIA thread is abandoned and all refs become stale: take a new snapshot. Returns {\"ok\":true}. Errors: secure_desktop_or_locked, paused_by_user (the user pressed Ctrl+Alt+Shift+Backspace; it stays paused until they press it again: do not retry, tell the user), window_not_found, blocked_by_privilege, hung_window, stale_element, timeout, not_supported (no InvokePattern, or disabled).")]
    public static CallToolResult Invoke(string @ref) => Run("invoke", () => { App.Service.Invoke(@ref); return ToolJson.Ok(); });

    [McpServerTool(Name = "set_value"), Description("Set the text of an element (UIA ValuePattern.SetValue, replaces the whole value) by ref from the latest snapshot of its window. No foreground change and no key input; unlike type_text it does not depend on keyboard focus. Returns {\"value\":\"<value read back>\"}; for password fields nothing is read back and it returns {\"ok\":true}. Errors: secure_desktop_or_locked, paused_by_user (the user pressed Ctrl+Alt+Shift+Backspace; it stays paused until they press it again: do not retry, tell the user), window_not_found, blocked_by_privilege, hung_window, stale_element, timeout, not_supported (no ValuePattern, read-only, or disabled).")]
    public static CallToolResult SetValue(string @ref, string text) => Run("set_value", () => ToolJson.SetValue(App.Service.SetValue(@ref, text ?? "")));

    [McpServerTool(Name = "screenshot", ReadOnly = true), Description("Capture a window as a PNG image (Windows.Graphics.Capture; owned windows such as dialogs, which it refuses, are drawn with PrintWindow; works for windows behind others and, with a brief invisible restore, minimized ones; also works for higher-privilege windows). Returns the image plus JSON: captureId (valid for the 8 latest captures and 2 minutes), width, height (of the returned image), scale (image / actual size; never upscaled), origin {x,y} (screen position of the window's extended frame top-left), minimizedProcedure, allBlack. Screen coordinate = origin + image coordinate / scale. max_long_edge (320-3840, default 1568) downsizes the long edge. Hidden windows are not_supported. allBlack=true means nothing usable was captured (e.g. the screen was just locked); retry later. Errors: secure_desktop_or_locked, window_not_found, not_supported (hidden, no area, or a minimized per-pixel transparent window: restore it first), paused_by_user (a minimized window is not captured while the user has paused AI), blocked_by_privilege (a minimized higher-privilege window cannot be restored), hung_window, timeout.")]
    public static CallToolResult Screenshot(long hwnd, int max_long_edge = CaptureMap.DefaultEdge) =>
        RunBlocks("screenshot", () => Shot(App.Service.Screenshot((nint)hwnd, max_long_edge)));

    // The image + JSON blocks of a capture (screenshot, and a limited snapshot)
    static List<ContentBlock> Shot(ScreenshotResult r) => [ImageContentBlock.FromBytes(r.Png, "image/png"), new TextContentBlock { Text = ToolJson.Screenshot(r) }];
}
