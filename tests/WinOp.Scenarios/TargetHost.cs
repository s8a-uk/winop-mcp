using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text.Json;
using WinOp.Core.Contract;

namespace WinOp.Scenarios;

// One targets\<name>\target.json. Protocol 1 is defined by s8a-uk/winop-ui-targets (PROTOCOL.md; nothing of it is compiled here).
// A packaged app (UWP) has "aumid" instead of "command"
sealed record TargetManifest(string Name, string Kind, string Framework, string Dir, string Command, string[] Args,
                             int StartupTimeoutMs, Dictionary<string, string> Ids, Dictionary<string, string> Skip, string? Aumid = null)
{
    public bool Standard => Kind == "standard";
    public string Id(string standardName) => Ids.GetValueOrDefault(standardName, standardName);
    public string? SkipReason(string scenario) => Skip.GetValueOrDefault(scenario);
    // skip "uia": UIA shows only the top-level window, nothing inside, so no refs; the reason, or null when UIA sees the parts
    public string? NoUia => Skip.GetValueOrDefault("uia");
}

// One read of the state file
sealed record TargetState(int Protocol, uint Pid, nint Hwnd, long Seq, bool Ready, JsonElement State, JsonElement Rects)
{
    // A target written in JavaScript can save a field caught between the two halves of a surrogate pair ("\ud83d"): not a value yet
    public string? Str(string name)
    {
        if (!State.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
        try { return v.GetString(); } catch (InvalidOperationException) { return null; }
    }
    public long? Num(string name) => State.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
    public bool? Bool(string name) => State.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
    public bool HasRects => Rects.ValueKind == JsonValueKind.Object;
    public Rect? RectOf(string name) =>
        HasRects && Rects.TryGetProperty(name, out var r) && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() == 4
            ? new Rect(r[0].GetInt32(), r[1].GetInt32(), r[2].GetInt32(), r[3].GetInt32()) : null;
}

sealed class RunningTarget(TargetManifest manifest, Process process, string statePath) : IDisposable
{
    public TargetManifest Manifest { get; } = manifest;
    public Process Process { get; } = process;
    public string StatePath { get; } = statePath;
    public TargetState? Last { get; private set; }

    // null while the file is missing or being replaced
    public TargetState? TryRead()
    {
        try
        {
            // The target replaces the file by rename; share delete so our read never blocks its replace
            using var f = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(f);
            var r = doc.RootElement;
            var empty = default(JsonElement);
            Last = new TargetState(r.GetProperty("protocol").GetInt32(), r.GetProperty("pid").GetUInt32(), (nint)r.GetProperty("hwnd").GetInt64(),
                r.GetProperty("seq").GetInt64(), r.GetProperty("ready").GetBoolean(),
                r.TryGetProperty("state", out var s) ? s.Clone() : empty, r.TryGetProperty("rects", out var rc) ? rc.Clone() : empty);
            return Last;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    // Polls the state file until cond holds. Throws TimeoutException with `what` otherwise
    public TargetState WaitFor(Func<TargetState, bool> cond, int timeoutMs, string what)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            if (TryRead() is { } s && cond(s)) return s;
            // A packaged app's process is found by pid, not started here: its exit code cannot be read
            if (Process.HasExited) throw new TimeoutException($"{Manifest.Name} exited (code {(Manifest.Aumid == null ? Process.ExitCode.ToString() : "unknown")}) before {what}");
            // The last state is our own target's test text, so it is safe to print and says what did land
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException($"{Manifest.Name}: no {what} within {timeoutMs} ms; last state {(Last is { } l ? l.State.GetRawText() : "none")}");
            Thread.Sleep(50);
        }
    }

    public TargetState WaitReady() => WaitFor(s => s.Ready, Manifest.StartupTimeoutMs, "ready=true");

    // WM_CLOSE, then kill after 3 s. True when it ended by itself
    public bool Close()
    {
        if (Process.HasExited) return true;
        if (Last is { } s && Native.PostMessage(s.Hwnd, Native.WM_CLOSE, 0, 0) && Process.WaitForExit(3000)) return true;
        try { Process.Kill(entireProcessTree: true); Process.WaitForExit(3000); } catch (InvalidOperationException) { }
        return false;
    }

    public void Dispose()
    {
        Close();
        Process.Dispose();
    }
}

static class TargetHost
{
    static int started;

    public static List<TargetManifest> Load(string targetsDir)
    {
        var list = new List<TargetManifest>();
        if (!Directory.Exists(targetsDir)) return list;
        foreach (var path in Directory.GetFiles(targetsDir, "target.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            list.Add(new TargetManifest(
                r.GetProperty("name").GetString()!, r.GetProperty("kind").GetString()!, r.GetProperty("framework").GetString()!,
                Path.GetDirectoryName(path)!, r.TryGetProperty("command", out var c) ? c.GetString()! : "",
                r.TryGetProperty("args", out var a) ? [.. a.EnumerateArray().Select(x => x.GetString()!)] : [],
                r.TryGetProperty("startupTimeoutMs", out var t) ? t.GetInt32() : 15000,
                Map(r, "ids"), Map(r, "skip"), r.TryGetProperty("aumid", out var id) ? id.GetString() : null));
        }
        return list;
    }

    static Dictionary<string, string> Map(JsonElement r, string name) =>
        r.TryGetProperty(name, out var o) && o.ValueKind == JsonValueKind.Object
            ? o.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!) : [];

    // command args... --state <path> --x <px> --y <px> [extra...]
    public static RunningTarget Start(TargetManifest m, string runDir, int x, int y, params string[] extra)
    {
        Directory.CreateDirectory(runDir);
        var name = $"{m.Name}-{Interlocked.Increment(ref started)}.json";
        if (m.Aumid != null) return StartPackaged(m, name, x, y, extra);
        var state = Path.Combine(runDir, name);
        File.Delete(state);
        var psi = new ProcessStartInfo(Path.Combine(m.Dir, m.Command)) { UseShellExecute = false, WorkingDirectory = m.Dir };
        foreach (var a in m.Args) psi.ArgumentList.Add(a);
        foreach (var a in (string[])["--state", state, "--x", x.ToString(), "--y", y.ToString(), .. extra]) psi.ArgumentList.Add(a);
        return new RunningTarget(m, Process.Start(psi)!, state);
    }

    // A packaged app can write only inside its own container, so it gets a file name and writes to its LocalState,
    // %LOCALAPPDATA%\Packages\<family name>\LocalState\<name> (the family name is the AUMID before '!'). Launched by AUMID
    static RunningTarget StartPackaged(TargetManifest m, string name, int x, int y, string[] extra)
    {
        var family = m.Aumid![..m.Aumid!.IndexOf('!')];
        var state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family, "LocalState", name);
        if (File.Exists(state)) File.Delete(state);
        var args = string.Join(' ', [.. m.Args, "--state", name, "--x", x.ToString(), "--y", y.ToString(), .. extra]);
        ActivationNative.CoInitializeEx(0, 0 /*COINIT_MULTITHREADED*/);
        var clsid = new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"); // ApplicationActivationManager
        Marshal.ThrowExceptionForHR(ActivationNative.CoCreateInstance(clsid, 0, 4 /*CLSCTX_LOCAL_SERVER*/, typeof(IApplicationActivationManager).GUID, out var p));
        var am = (IApplicationActivationManager)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(p, CreateObjectFlags.None);
        Marshal.Release(p);
        Marshal.ThrowExceptionForHR(am.ActivateApplication(m.Aumid, args, 0 /*AO_NONE*/, out var pid));
        return new RunningTarget(m, Process.GetProcessById((int)pid), state);
    }
}

static partial class ActivationNative
{
    [LibraryImport("ole32.dll")] public static partial int CoInitializeEx(nint r, uint c);
    [LibraryImport("ole32.dll")] public static partial int CoCreateInstance(in Guid clsid, nint outer, uint ctx, in Guid iid, out nint obj);
}

// shobjidl_core.h. Only the first method is used; the other two keep the vtable shape
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("2e941141-7f97-4756-ba1d-9decde894a3d")]
partial interface IApplicationActivationManager
{
    [PreserveSig] int ActivateApplication(string appUserModelId, string arguments, int options, out uint processId);
    void _ActivateForFile();
    void _ActivateForProtocol();
}
