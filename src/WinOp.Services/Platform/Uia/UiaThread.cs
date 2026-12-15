using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WinOp.Core;
using WinOp.Core.Contract;

namespace WinOp.Services.Platform.Uia;

// Only one thread touches UIA (MTA). COM elements never leave this thread.
// If a call does not return, that thread is discarded (it stays hung), and the next call creates a new thread and CUIAutomation8.
// One instance per WinOpService
sealed class UiaThread(TimeSpan wait, Action<string> log)
{
    readonly object gate = new();
    Worker? cur;
    // After a rebuild, ref numbers continue from where they left off (so old refs do not hit new elements).
    // Start from a random number on each launch: so that a ref from before a server restart (still held by the model) does not hit a different element in the new process
    // shortcut: avoiding overlap is only probabilistic (about 0.1% even if the previous process had assigned 10,000). To make it certain, put a per-launch marker in the ref
    int refBase = Random.Shared.Next(100_000, 9_000_000);
    const int UiaETimeout = unchecked((int)0x80131505); // UIA_E_TIMEOUT

    // The wait for snapshot / invoke / set_value (ServiceOptions.UiaWaitMs, 12.5 s in the product)
    public TimeSpan Wait { get; } = wait;

    // The ref store (RefStore) is per thread. Discarding the thread invalidates it along with its elements.
    // keep: on timeout only this caller gives up (type_text read-back: a 2 s wait is shorter than UIA's own 3 s transaction timeout, after which the call returns).
    // Such a call that is still running after `Wait` is treated as never returning by the next caller waiting behind it
    public T Run<T>(Func<IUIAutomation, RefStore<IUIAutomationElement>, T> work, TimeSpan timeout, bool keep = false)
    {
        Worker w;
        lock (gate)
        {
            w = cur ??= new Worker(refBase, log);
            if (w.Uia == null) { cur = null; w.Queue.CompleteAdding(); throw new InvalidOperationException("UIA init failed"); } // recreate on the next call
        }
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new ManualResetEventSlim(); // Wait(ms) does not create a kernel event, so do not Dispose (to avoid racing with a late Set)
        var state = 0; // 0 = queued, 1 = running, 2 = gaveUp (atomic handoff prevents work from running after Reset is thrown)
        // Another caller may discard this worker between the lock and here; that is a reset, not an internal error
        try
        {
            w.Queue.Add(() =>
            {
                if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return; // caller already gave up
                started.Set();
                try { tcs.SetResult(work(w.Uia!, w.Refs)); }
                catch (Exception e) { tcs.SetException(e); }
            });
        }
        catch (InvalidOperationException) { throw Reset(); }
        // The time limit counts from when our turn comes. So that waiting in the queue (when heavy snapshots overlap) is not mistaken for "never returns" and the thread discarded.
        // If the thread is discarded while waiting because the previous call never returned, this call also returns timeout
        while (!started.Wait(100))
        {
            // Once this worker is discarded (by another caller or just below), give up atomically so the work item never runs after Reset() is thrown
            var stuck = Volatile.Read(ref w.BusySince) is var since and > 0 && Environment.TickCount64 - since > Wait.TotalMilliseconds;
            if (stuck) Abandon(w);
            if (stuck || w.Queue.IsAddingCompleted)
            {
                if (Interlocked.CompareExchange(ref state, 2, 0) == 0) throw Reset();
                break; // worker already claimed and started this item; wait for it below
            }
        }
        bool done;
        try { done = tcs.Task.Wait(timeout); }
        catch (AggregateException e) when (e.InnerException is COMException { HResult: UiaETimeout }) { throw new WinOpException(ErrorCode.Timeout, "UIA call timed out (the target did not answer)"); } // when the IUIAutomation2 timeout took effect
        catch (AggregateException e) { throw e.InnerException!; } // Wait throws AggregateException for a faulted Task
        if (!done)
        {
            if (!keep) Abandon(w);
            throw new WinOpException(ErrorCode.Timeout, "UIA call did not return in time");
        }
        return tcs.Task.Result;
    }

    static WinOpException Reset() => new(ErrorCode.Timeout, "UIA thread was reset while this call was waiting; retry");

    void Abandon(Worker w)
    {
        var first = false;
        lock (gate)
        {
            if (ReferenceEquals(cur, w)) cur = null;
            refBase = Math.Max(refBase, w.Refs.NextRef);
            if (!w.Queue.IsAddingCompleted) { w.Queue.CompleteAdding(); first = true; }
        }
        if (first) log("uia thread abandoned (timeout)");
    }

    sealed class Worker
    {
        public readonly BlockingCollection<Action> Queue = [];
        public IUIAutomation2? Uia;
        public readonly RefStore<IUIAutomationElement> Refs;
        public long BusySince; // TickCount64 when the running work item started; 0 when idle
        readonly ManualResetEventSlim ready = new();
        readonly Action<string> log;

        public Worker(int firstRef, Action<string> log)
        {
            Refs = new(firstRef: firstRef);
            this.log = log;
            new Thread(Loop) { IsBackground = true, Name = "uia" }.Start();
            ready.Wait(); // initialization is fast. work goes into the Queue, so on failure Uia stays null
        }

        void Loop()
        {
            try { Init(); } catch (Exception e) { log($"uia init failed {e.GetType().Name} 0x{e.HResult:X8}"); }
            finally { ready.Set(); }
            foreach (var a in Queue.GetConsumingEnumerable()) { Volatile.Write(ref BusySince, Environment.TickCount64); a(); Volatile.Write(ref BusySince, 0); }
        }

        void Init()
        {
            UiaNative.CoInitializeEx(0, 0 /*COINIT_MULTITHREADED*/);
            var clsid = new Guid("e22ad333-b25f-460c-83d0-0581107395c9"); // CUIAutomation8
            Marshal.ThrowExceptionForHR(UiaNative.CoCreateInstance(clsid, 0, 1 /*CLSCTX_INPROC_SERVER*/, typeof(IUIAutomation2).GUID, out var p));
            var u = (IUIAutomation2)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(p, CreateObjectFlags.None);
            Marshal.Release(p);
            // Values follow an existing UIA automation tool. The HRESULT is kept in the log
            log($"uia init hr AutoSetFocus=0x{u.put_AutoSetFocus(0):X8} ConnectionTimeout=0x{u.put_ConnectionTimeout(1000):X8} TransactionTimeout=0x{u.put_TransactionTimeout(3000):X8}");
            Uia = u;
        }
    }
}
