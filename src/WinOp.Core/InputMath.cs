namespace WinOp.Core;

// Arithmetic of the mouse and keyboard input
public static class InputMath
{
    // MOUSEEVENTF_ABSOLUTE|VIRTUALDESK spans the virtual screen with 0..65535. A normalized value n maps to pixel floor(n * size / 65536), so round up to land on the target pixel
    public static int Normalize(int x, int origin, int size) => (int)Math.Ceiling((x - origin) * 65536.0 / size);

    public static bool InVirtualScreen(int x, int y, int vx, int vy, int vw, int vh) =>
        !(vw <= 0 || vh <= 0 || x < vx || y < vy || x >= vx + vw || y >= vy + vh);

    // Many small moves: a drag starts only after the cursor leaves SM_CXDRAG/SM_CYDRAG, and some apps follow only intermediate moves
    public static int DragSteps(int x1, int y1, int x2, int y2) =>
        Math.Clamp((int)(Math.Sqrt((double)(x2 - x1) * (x2 - x1) + (double)(y2 - y1) * (y2 - y1)) / 15), 10, 60);

    // Point of step i (1..steps); step == steps is the end point
    public static (int X, int Y) DragPoint(int x1, int y1, int x2, int y2, int i, int steps) =>
        (x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps);

    // Wait after sending, before restoring the IME and before the next tool, when it cannot be confirmed: type_text with a readable field waits until the field shows the text instead.
    // shortcut: Windows has no way to tell that another thread has processed its input (WaitForInputIdle works once per process), so a fixed wait proportional to the amount sent
    // (100ms + 2ms/char, capped at 3 s); exceeded if the target is slow (real hardware: WinForms showed 172 of 576 units when it ended)
    public static int DrainMs(int sent) => Math.Min(3000, 100 + 2 * sent);
}
