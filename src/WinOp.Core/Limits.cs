namespace WinOp.Core;

// Constants shared by the input guard, the hooks, TextPlan and the tools
public static class Limits
{
    public const int UserActiveMs = 1000;            // physical input within this window refuses input (user_active)
    public const nuint Marker = 0x574E4F50;          // dwExtraInfo of our own input ("WNOP")
    public const int ChunkChars = 32;                // type_text sends and checks in units of this many UTF-16 chars
    public const int MaxElementsMin = 1, MaxElementsMax = 20000, MaxElementsDefault = 2000;
    public const int DeadlineMsMin = 1, DeadlineMsMax = 8000, DeadlineMsDefault = 5000;
    public const int AmountMin = 1, AmountMax = 50;
    public const int CountMin = 1, CountMax = 2;
}
