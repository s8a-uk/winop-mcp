using WinOp.Core.Contract;

namespace WinOp.Services;

public interface IUserSignal { bool Paused { get; } long? SinceLastPhysicalInputMs { get; } bool HooksInstalled => true; }

public sealed class ServiceOptions
{
    public Action<string> Log { get; init; } = _ => { };                 // one line; the caller writes it to a file
    // Wait before abandoning the UIA thread. Only tests change it. A snapshot may run to the longest deadline, then finish the UIA call in flight
    // (TransactionTimeout 3 s) and one Chromium re-read pause (500 ms); 1 s on top for the rest.
    // shortcut: a provider that times out on several calls of one element can still exceed it; raise it if real runs show abandoned threads
    public int UiaWaitMs { get; init; } = WinOp.Core.Limits.DeadlineMsMax + 3000 + 500 + 1000;
    public Func<IUserSignal, IUserSignal>? UserSignalFilter { get; init; } // tests only: wraps the real hooks to substitute them
}

// One per process. No Dispose: the product is stopped with its process, the scenario exe makes one per run
public sealed partial class WinOpService
{
    internal ServiceOptions Options { get; }

    // Seams between the read side (Read.cs) and the input side (Input.cs). They do nothing until InitInput() wires them
    internal IUserSignal Signal { get; private set; } = NoSignal.Instance;   // pause and physical input
    internal Action<nint> ShowRing { get; private set; } = _ => { };       // frame around the target window
    internal Action<string> Called { get; private set; } = _ => { };       // badge; every operation calls it with its name on entry

    public WinOpService(ServiceOptions options)
    {
        Options = options;
        InitRead();
        InitInput();    // starts the hook thread and the overlay thread
    }

    partial void InitRead();
    partial void InitInput();

    sealed class NoSignal : IUserSignal
    {
        public static readonly NoSignal Instance = new();
        public bool Paused => false;
        public long? SinceLastPhysicalInputMs => null;
    }
}
