using WinOp.Core;
using WinOp.Core.Contract;
using Xunit;

// Messages are the not_supported texts of ToolArgs
public class ToolArgsTests
{
    static string Fails(Action a)
    {
        var e = Assert.Throws<WinOpException>(a);
        Assert.Equal(ErrorCode.NotSupported, e.Code);
        return e.Message;
    }

    [Fact]
    public void Point_ref_or_capture()
    {
        Assert.Equal(new PointTarget.ByRef("e5"), ToolArgs.Point("e5", null, null, null));
        Assert.Equal(new PointTarget.ByCapture("c1", 3, 4), ToolArgs.Point(null, "c1", 3, 4));
    }

    [Fact]
    public void Point_shape_errors()
    {
        Assert.Equal("give exactly one of ref, or capture_id with x and y", Fails(() => ToolArgs.Point("e1", "c1", 1, 1)));
        Assert.Equal("give ref, or capture_id with x and y, not both", Fails(() => ToolArgs.Point("e1", null, 1, null)));
        Assert.Equal("give ref, or capture_id with x and y", Fails(() => ToolArgs.Point(null, null, null, null)));
        Assert.Equal("give ref, or capture_id with x and y", Fails(() => ToolArgs.Point(null, "c1", 1, null)));
        Assert.Equal("give to_ref, or capture_id with to_x and to_y", Fails(() => ToolArgs.Point(null, "c1", null, 2, "to_")));
    }

    [Fact]
    public void Drag_targets()
    {
        Assert.Equal((new PointTarget.ByCapture("c1", 1, 2), new PointTarget.ByCapture("c1", 3, 4)), ToolArgs.DragTargets(null, "c1", 1, 2, null, 3, 4));
        Assert.Equal((new PointTarget.ByRef("e1"), new PointTarget.ByCapture("c1", 3, 4)), ToolArgs.DragTargets("e1", "c1", null, null, null, 3, 4));
        Assert.Equal((new PointTarget.ByCapture("c1", 1, 2), new PointTarget.ByRef("e2")), ToolArgs.DragTargets(null, "c1", 1, 2, "e2", null, null));
        Assert.Equal((new PointTarget.ByRef("e1"), new PointTarget.ByRef("e2")), ToolArgs.DragTargets("e1", null, null, null, "e2", null, null));
        Assert.Equal("capture_id is only for x/y or to_x/to_y", Fails(() => ToolArgs.DragTargets("e1", "c1", null, null, "e2", null, null)));
        Assert.Equal("give to_ref, or capture_id with to_x and to_y", Fails(() => ToolArgs.DragTargets("e1", null, null, null, null, 3, 4)));
        Assert.Equal("give to_ref, or capture_id with to_x and to_y, not both", Fails(() => ToolArgs.DragTargets(null, "c1", 1, 2, "e2", 3, null)));
    }

    [Fact]
    public void Button_and_direction()
    {
        Assert.Equal(MouseButton.Middle, ToolArgs.Button("middle", allowMiddle: true));
        Assert.Equal(MouseButton.Right, ToolArgs.Button("right", allowMiddle: false));
        Assert.Equal("button must be left, right or middle", Fails(() => ToolArgs.Button("x", allowMiddle: true)));
        Assert.Equal("button must be left or right", Fails(() => ToolArgs.Button("middle", allowMiddle: false)));
        Assert.Equal(ScrollDirection.Left, ToolArgs.Direction("left"));
        Assert.Equal("direction must be down, up, left or right", Fails(() => ToolArgs.Direction("Down")));
    }
}
