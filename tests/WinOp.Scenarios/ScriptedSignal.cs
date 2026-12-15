using WinOp.Services;

namespace WinOp.Scenarios;

// Wraps the real hooks. A scenario sets ActiveNow / PausedNow; while one returns true the service sees physical input now / a pause.
// Otherwise (and when both are null) the real values pass through. The runner resets both after every scenario
sealed class ScriptedSignal(IUserSignal real) : IUserSignal
{
    public Func<bool>? ActiveNow { get; set; }
    public Func<bool>? PausedNow { get; set; }

    public bool Paused => PausedNow?.Invoke() == true || real.Paused;
    public long? SinceLastPhysicalInputMs => ActiveNow?.Invoke() == true ? 0 : real.SinceLastPhysicalInputMs;
    public bool HooksInstalled => real.HooksInstalled;

    public void Reset() { ActiveNow = null; PausedNow = null; }
}
