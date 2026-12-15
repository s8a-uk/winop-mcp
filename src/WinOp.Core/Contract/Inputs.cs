namespace WinOp.Core.Contract;

public enum MouseButton { Left, Right, Middle }
public enum ScrollDirection { Down, Up, Left, Right }
public readonly record struct Rect(int X, int Y, int W, int H);              // physical px, virtual-screen coordinates
public readonly record struct ScreenPoint(int X, int Y);

public abstract record PointTarget
{
    public sealed record ByRef(string Ref) : PointTarget;
    public sealed record ByCapture(string CaptureId, int X, int Y) : PointTarget;   // image coordinates
}
