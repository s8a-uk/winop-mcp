using WinOp.Core.Contract;

namespace WinOp.Core;

// Shape checks of tool arguments. Failures are not_supported with a fixed wording
public static class ToolArgs
{
    static WinOpException Bad(string message) => new(ErrorCode.NotSupported, message);

    // A point given as a ref or as capture_id + x + y. prefix names the drag end ("to_")
    public static PointTarget Point(string? @ref, string? captureId, int? x, int? y, string prefix = "")
    {
        if (@ref != null && captureId != null) throw Bad("give exactly one of ref, or capture_id with x and y");
        if (@ref != null)
        {
            if (x != null || y != null) throw Bad($"give {prefix}ref, or capture_id with {prefix}x and {prefix}y, not both");
            return new PointTarget.ByRef(@ref);
        }
        if (captureId == null || x == null || y == null) throw Bad($"give {prefix}ref, or capture_id with {prefix}x and {prefix}y");
        return new PointTarget.ByCapture(captureId, x.Value, y.Value);
    }

    // drag: start is ref or capture_id + x + y, end is to_ref or to_x + to_y in the same capture_id image
    public static (PointTarget From, PointTarget To) DragTargets(string? @ref, string? captureId, int? x, int? y, string? toRef, int? toX, int? toY)
    {
        if (captureId != null && @ref != null && toRef != null) throw Bad("capture_id is only for x/y or to_x/to_y");
        return (Point(@ref, @ref == null ? captureId : null, x, y), Point(toRef, toRef == null ? captureId : null, toX, toY, "to_"));
    }

    public static MouseButton Button(string text, bool allowMiddle) => text switch
    {
        "left" => MouseButton.Left,
        "right" => MouseButton.Right,
        "middle" when allowMiddle => MouseButton.Middle,
        _ => throw Bad(allowMiddle ? "button must be left, right or middle" : "button must be left or right"),
    };

    public static ScrollDirection Direction(string text) => text switch
    {
        "down" => ScrollDirection.Down,
        "up" => ScrollDirection.Up,
        "left" => ScrollDirection.Left,
        "right" => ScrollDirection.Right,
        _ => throw Bad("direction must be down, up, left or right"),
    };
}
