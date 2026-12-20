using FrooxEngine;
using static VrmToResonitePackage.Expressions.ExpressionFlux;
using static VrmToResonitePackage.Expressions.ExpressionSpaces;

namespace VrmToResonitePackage.Expressions;

internal sealed partial class ExpressionSystemSetup
{
    private void BuildResetState()
    {
        var g = new ExpressionFlux(_resetState);
        var core = g.Ref(_api);
        var cleanup = new List<IWorldElement>();
        cleanup.Add(g.Write<bool>(core, SystemSpace, ContextMenuSelected, g.Constant(false)));
        foreach (string hand in new[] { "Left", "Right" })
        {
            cleanup.Add(g.Write<int>(core, SystemSpace, "State.Gesture." + hand, g.Constant(0)));
        }
        cleanup.Add(g.Trigger<Slot>(g.Ref(_api), g.Text(PlaybackTickTag), g.Ref<Slot>(null)));
        // Reset is shared by explicit requests and wear initialization.
        // It preserves hand permissions and does not select the neutral table entry.
        var receiver = g.Receiver(ResetStateTag, false);
        Link(receiver, "OnTriggered", g.If(CanUseExpressionMenu(g), g.Sequence(cleanup.ToArray())));
    }

    private void BuildLifecycle()
    {
        var g = new ExpressionFlux(_events.AddSlot("OnAvatarWorn"));
        // Local, unserialized state: no User reference survives cloning or loading.
        var initialized = g.Node("StoredValue", typeof(bool));
        var start = g.Sequence(g.Set<bool>(initialized, g.Constant(true)),
            g.Trigger(g.Ref(_api), ResetStateTag));
        // Losing local wear only rearms initialization for the next wear.
        // Shared state is retained; the next wear resets gestures and selection only.
        var update = g.If(g.HasLocalUser, g.If(g.Not(initialized), start),
            g.Set<bool>(initialized, g.Constant(false)));
        g.OnChanged<bool>(g.HasLocalUser, update);
        g.OnStart(update);
    }
}
