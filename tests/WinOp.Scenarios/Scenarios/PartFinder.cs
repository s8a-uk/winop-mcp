using WinOp.Core;
using WinOp.Core.Contract;

namespace WinOp.Scenarios;

// Finding a standard part in a snapshot: by its AutomationId (target.json "ids" maps the standard name where they differ).
// A framework whose UIA provider numbers the AutomationIds itself and ignores the app's ids (JavaFX: "JavaFX5"...; PROTOCOL.md says
// winop-mcp finds JavaFX elements by name) exposes none of the standard ids; only then is the part found by its control type and
// the label the protocol gives it, as a user of WinOp would find it
static class PartFinder
{
    static readonly Dictionary<string, (string Type, Func<string, bool> Name)> ByLabel = new()
    {
        ["singleLine"] = ("Edit", n => n == "Single line"),
        ["multiLine"] = ("Edit", n => n == "Multi line"),
        ["incrementButton"] = ("Button", n => n == "Increment"),
        ["counterLabel"] = ("Text", n => n.StartsWith("Count: ", StringComparison.Ordinal)),
        ["itemList"] = ("List", n => n == "Items"),
        ["slider"] = ("Slider", n => n == "Value"),
    };

    public static SnapshotLine.Element? Find(SnapshotResult r, string automationId)
    {
        var els = r.Lines.OfType<SnapshotLine.Element>().ToList();
        if (els.FirstOrDefault(e => e.Info.AutomationId == automationId) is { } byId)
        {
            // Flutter puts the id on a Semantics node that wraps the control (a Group above the Button): take the control under it
            if (!ByLabel.TryGetValue(automationId, out var want) || SnapshotFormat.ControlTypeName(byId.Info.ControlType) == want.Type) return byId;
            return els.SkipWhile(e => e != byId).Skip(1).TakeWhile(e => e.Info.Depth > byId.Info.Depth)
                .FirstOrDefault(e => SnapshotFormat.ControlTypeName(e.Info.ControlType) == want.Type) ?? byId;
        }
        if (els.Any(e => ByLabel.ContainsKey(e.Info.AutomationId ?? "")) || !ByLabel.TryGetValue(automationId, out var l)) return null;
        return els.FirstOrDefault(e => SnapshotFormat.ControlTypeName(e.Info.ControlType) == l.Type && l.Name(e.Info.Name ?? ""));
    }
}
