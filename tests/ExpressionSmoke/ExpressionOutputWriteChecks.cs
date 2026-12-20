using FrooxEngine;
using FrooxEngine.ProtoFlux;
using VrmToResonitePackage.Expressions;
using static ExpressionTestFields;

internal static class ExpressionOutputWriteChecks
{
    public static async Task Run(Slot parent)
    {
        var avatar = parent.AddSlot("Output Write regression");
        try
        {
            var a = avatar.AttachComponent<ValueField<float>>().Value; a.Value = 0.2f;
            var b = avatar.AttachComponent<ValueField<float>>().Value; b.Value = 0.3f;
            var tracking = avatar.AddSlot("Tracking").AttachComponent<ValueField<float>>().Value; tracking.Value = 0.2f;
            var trackingCopy = avatar.AttachComponent<ValueCopy<float>>();
            trackingCopy.Source.Target = tracking; trackingCopy.Target.Target = a;
            var model = new ExpressionModel();
            ExpressionCurve Curve(string shape, float first, float last, float end, bool hold = false)
            {
                float slope = hold ? float.PositiveInfinity : (last - first) / end;
                var c = new ExpressionCurve { Binding = new("Face", shape) };
                c.Keys.Add(new(0, first, 0, slope)); c.Keys.Add(new(end, last, hold ? 0 : slope, 0));
                return c;
            }
            void Clip(string name, float duration, params ExpressionCurve[] curves)
            {
                var clip = new ExpressionClip { Id = name, Name = name, Duration = duration, Loop = name == "Ramp" };
                clip.Curves.AddRange(curves); model.Clips.Add(clip);
            }
            Clip("Short", 0.001f, Curve("A", 1, 1, 0.001f), Curve("B", 0.8f, 0.8f, 0.001f));
            Clip("Reordered", 1, Curve("B", 0.6f, 0.6f, 1), Curve("A", 0.2f, 0.2f, 1));
            Clip("Sparse", 1, Curve("A", 0.7f, 0.7f, 1));
            Clip("Ramp", 100, Curve("A", 0, 1, 100), Curve("B", 1, 0, 1));
            Clip("Hold", 1, Curve("A", 0.2f, 0.8f, 1, hold: true));
            Clip("StaticOnly", 1, Curve("B", 0, 0, 1));
            var expressions = await ExpressionSystemSetup.BuildAsync(avatar, model, binding => binding.Shape == "A" ? a : b, menu: false);
            b.Value = 0.123f;
            await Frames(90);
            Near(b.Value, 0.123f, "unworn startup does not write static Base even on the host");
            VrmToResonitePackage.Converter.SaveAvatar(avatar);
            var tag = avatar.GetComponentsInChildren<AI_GeneratedContent>().Single();
            var detail = tag.UsageDetails.Single();
            Check(tag.Slot == avatar && tag.TagScope.Value == AI_GeneratedContent.Scope.ChildHierarchy &&
                tag.Source.Value == "ResoPon: AI-designed avatar hierarchy, AI-generated ProtoFlux, AI-edited ProtoFlux" &&
                detail.TextUsage.HighestUsageLevel.Value == AI_UsageLevel.None &&
                detail.CodeUsage.HighestUsageLevel.Value == AI_UsageLevel.Generation &&
                !detail.Description.Value.Contains("menu", StringComparison.OrdinalIgnoreCase) &&
                !detail.Description.Value.Contains("表情メニュー"), "expressions without a menu disclose code but no menu labels");
            var core = expressions.FindChild("API").FindChild("Internal"); var catalog = expressions.FindChild("Clips");
            var table = expressions.FindChild("DV").FindChild("GestureTable"); var outputs = expressions.FindChild("Outputs");
            var outputA = outputs.FindChild("A"); var outputB = outputs.FindChild("B");
            var api = expressions.FindChild("API");
            void Playback(Slot expression) => Check(ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument<Slot>(
                api, "ExpressionSystem/Internal.ApplyExpression", true, expression) == 1,
                "explicit playback impulse reaches the receiver");
            for (int i = 0; i < model.Clips.Count; i++)
            {
                var entry = catalog.FindChild(model.Clips[i].Name);
                Set(table, $"L0R{i + 1}", entry);
            }
            void Select(int index) => Check(ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(api,
                ExpressionSystemSetup.TrySetGestureRightTag, true, index) == 1, "int receiver selects test clip " + index);

            Select(1); await Frames();
            Check(Get<int>(core, "State.Gesture.Right") == 1 && Reference<Slot>(core, "State.CurrentExpression") == null,
                "before equip the API accepts the gesture value while Internal Selection rejects the pose");
            Near(a.Value, 0.2f, "unassigned avatar retains tracking Base");
            EquipAvatar(avatar); await Frames(30);
            Near(b.Value, 0.123f, "first local wear skips static output when selection is already null");
            Select(1); await Frames(); Near(a.Value, 1, "short clip reaches its final pose");
            Select(2); await Frames(); Near(a.Value, 0.2f, "track order can change for A"); Near(b.Value, 0.6f, "track order can change for B");
            Select(3); await Frames(); Near(a.Value, 0.7f, "sparse clip drives its own shape"); Near(b.Value, 0.3f, "missing track restores Base");
            Set(outputA, "TrackingWeight", 0.5f); await Frames(); Near(a.Value, 0.45f, "partial tracking mix");
            tracking.Value = 0.4f; await Frames(); Near(a.Value, 0.55f, "tracking continues driving without a playback impulse");
            Set(outputA, "TrackingWeight", 2f); await Frames(); Near(a.Value, 0.4f, "tracking weight is clamped at one");
            Set(outputA, "TrackingWeight", -1f); await Frames(); Near(a.Value, 0.7f, "tracking weight is clamped at zero");
            Set(outputA, "TrackingWeight", 0f);

            // A sentinel exposes accidental frame polling or whole-output sweeps.
            // Changing A must not reapply unrelated B while its inputs stay unchanged.
            Select(3); await Frames();
            b.Value = 0.123f;
            await Frames(30);
            Near(b.Value, 0.123f, "idle output is not rewritten without an input change");
            tracking.Value = 0.6f;
            Set(outputA, "TrackingWeight", 1f);
            await Frames();
            Near(a.Value, 0.6f, "changed tracking input updates its own output");
            Near(b.Value, 0.123f, "changing A does not sweep or rewrite B");
            Set(outputB, "Base", 0.45f);
            await Frames();
            Near(b.Value, 0.123f, "static Base edits do not write outside a selection event");
            Select(3);
            Near(b.Value, 0.123f, "repeating the same gesture skips static output even after Base edits");
            Set(table, "L0R7", catalog.FindChild("Sparse"));
            Select(7);
            Check(Get<int>(core, "State.Gesture.Right") == 7, "a different gesture can select the same expression");
            Near(b.Value, 0.123f, "different gestures sharing one expression do not sweep static output");
            Playback(catalog.FindChild("Sparse"));
            Near(b.Value, 0.123f, "direct same-Slot playback does not sweep static output");
            Select(2); Select(3);
            Near(b.Value, 0.45f, "switching away and back applies the static Base");
            Set(outputB, "Base", 0.3f);
            tracking.Value = 0.4f;
            Set(outputA, "TrackingWeight", 0f);
            await Frames();
            Select(4);
            Near(SelectedValue(outputA), 1, "tracked binding is resolved synchronously");
            Near(b.Value, 0, "static ramp output is written synchronously");
            await Frames();
            Near(a.Value, 1, "tracking driver applies the final key without interpolation");
            await Frames(90);
            Near(a.Value, 1, "looping ramp stays at its final pose");
            Near(b.Value, 0, "time does not restart or advance the fixed pose");
            var outputReference = expressions.FindChild("DV").GetComponentsInChildren<DynamicReferenceVariable<Slot>>()
                .Single(v => v.VariableName.Value == "ExpressionSystem/Reference.Outputs");
            var emptyOutputs = expressions.AddSlot("Temporary empty outputs");
            try
            {
                outputReference.Reference.Target = emptyOutputs;
                await Frames();
                Select(1);
                Near(b.Value, 0, "changing the Outputs reference redirects the playback traversal");
                outputReference.Reference.Target = outputs;
                await Frames();
                Select(1);
                Near(b.Value, 0, "same-Slot playback skips output even after restoring the Outputs reference");
                Select(2); Select(1);
                Near(b.Value, 0.8f, "restoring the Outputs reference resumes static output writes");
            }
            finally
            {
                outputReference.Reference.Target = outputs;
                emptyOutputs.Destroy();
            }
            await Frames(); Select(4); await Frames();
            var ramp = catalog.FindChild("Ramp");
            Set<Slot>(core, "State.CurrentExpression", catalog.FindChild("Sparse"));
            await Frames();
            Near(a.Value, 0.7f, "changing State.CurrentExpression reads values from the new clip");
            Near(b.Value, 0, "direct reference edits do not apply static outputs without an impulse");
            Playback(Reference<Slot>(core, "State.CurrentExpression"));
            Near(b.Value, 0, "same-Slot playback after a direct reference edit skips static output");
            Playback(null);
            Check(Reference<Slot>(core, "State.CurrentExpression") == null, "null playback payload synchronously clears selection");
            Near(b.Value, 0.3f, "changing selection to null synchronously restores static Base");
            b.Value = 0.123f;
            Playback(null);
            Near(b.Value, 0.123f, "repeated null playback does not sweep static output");
            await Frames();
            Near(a.Value, 0.4f, "null State.CurrentExpression restores Base");
            Playback(ramp);
            Check(Reference<Slot>(core, "State.CurrentExpression") == ramp, "playback payload synchronously sets selection");
            Near(b.Value, 0, "explicit playback applies a reference change synchronously");
            await Frames();
            Near(a.Value, 1, "restored State.CurrentExpression applies the clip value without a new gesture");
            Near(b.Value, 0, "tracks with different lengths each hold their own final key");
            var shortClip = catalog.FindChild("Short");
            var shortB = BindingVariable(shortClip, outputB);
            outputB.ActiveSelf = false;
            shortClip.ActiveSelf = false;
            shortB.Slot.Parent.ActiveSelf = false;
            shortB.Slot.ActiveSelf = false;
            await Frames();
            Playback(shortClip);
            Near(b.Value, 0.8f, "inactive Output, Clip and Binding slots do not gate playback values");
            outputB.ActiveSelf = true;
            shortClip.ActiveSelf = true;
            shortB.Slot.Parent.ActiveSelf = true;
            shortB.Slot.ActiveSelf = true;
            await Frames();
            Set(ramp, Get<string>(outputA, "Id"), 0.9f);
            Select(4);
            Near(SelectedValue(outputA), 0.9f, "reselection immediately resolves the edited binding");
            await Frames();
            Near(a.Value, 0.9f, "tracking applies edited stored values");
            Set(ramp, Get<string>(outputA, "Id"), 1f);
            Select(1); Near(b.Value, 0.8f, "static output switches synchronously");
            Near(SelectedValue(outputA), 1, "new tracked binding is resolved synchronously");
            await Frames(); Near(a.Value, 1, "tracking applies the new fixed pose");
            Select(5); Near(SelectedValue(outputA), 0.8f, "Hold immediately resolves its final key");
            await Frames(); Near(a.Value, 0.8f, "Hold has no interpolation");
            Select(3); Near(b.Value, 0.3f, "missing static track immediately restores Base");
            await Frames(); Near(a.Value, 0.7f, "sparse tracked pose switches without a fade");
            Select(1); Select(2);
            Near(SelectedValue(outputA), 0.2f, "rapid selection resolves only the latest binding");
            await Frames(); Near(a.Value, 0.2f, "rapid selection has no previous-pose interpolation");
            Select(0); Check(!TryReadSelectedValue(outputA, out _), "clearing immediately removes the tracked pose");
            await Frames(); Near(a.Value, 0.4f, "cleared selection restores tracking");
            tracking.Value = 0.8f; await Frames(); Near(a.Value, 0.8f, "live Base continues updating without an expression");
            Select(6);
            Near(b.Value, 0, "an explicit zero binding is not treated as missing");
            Check(!TryReadSelectedValue(outputA, out _), "sparse selection has no binding for tracked A");
            await Frames(); Near(a.Value, 0.8f, "missing tracked binding starts from current Base");
            tracking.Value = 0.35f; await Frames();
            Near(a.Value, 0.35f, "missing tracked binding follows later Base changes");
            Near(b.Value, 0, "tracking does not rewrite the static output");
            var shortA = BindingVariable(catalog.FindChild("Short"), outputA);
            string originalName = shortA.VariableName.Value;
            shortA.VariableName.Value = originalName + ".Renamed";
            await Frames(); Select(1); await Frames();
            Near(a.Value, 0.35f, "renamed variable is missing and falls back to Base");
            Check(!TryReadSelectedValue(outputA, out _), "lookup requires the output's exact variable name");
            shortA.VariableName.Value = originalName;
            await Frames(); Near(a.Value, 1, "restoring a variable name restores live tracking without selection");
            shortA.Value.Value = 0.55f;
            await Frames(); Near(a.Value, 0.55f, "named tracking values are read live");
            shortA.Slot.Destroy();
            await Frames(); Near(a.Value, 0.35f, "deleted variable follows Base");
            var replacement = VrmToResonitePackage.Expressions.ExpressionFlux.Data(
                catalog.FindChild("Short"), Get<string>(outputA, "Id"), 1f);
            await Frames(); Select(1); await Frames();
            Near(a.Value, 1, "new variable with the same name is resolved without Output references");
            tracking.Value = 0.8f; await Frames();
            // A worn source can copy a transient true wear flag and trigger initialization.
            Select(1); await Frames();
            var unworn = avatar.Duplicate(avatar.World.RootSlot);
            await Frames();
            var unwornOutput = unworn.FindExpressionRoot().FindChild("Outputs").FindChild("A");
            Near(Get<float>(unwornOutput, "Result"), SelectedValue(unwornOutput), "clone tracks its own selection after initialization");
            Near(a.Value, 1, "unworn clone does not change the original result");
            unworn.Destroy();
            // Dequip must also work while the avatar remains beneath the same UserRoot.
            avatar.AvatarSystem().FindChild("Avatar Root Identification")
                .GetComponent<FrooxEngine.CommonAvatar.AvatarUserReferenceAssigner>().OnDequip(null);
            await Frames(30);
            Check(Get<int>(core, "State.Gesture.Right") == 1 && Reference<Slot>(core, "State.CurrentExpression") == shortClip,
                "identification dequip retains selection without a hierarchy change");
            Near(a.Value, 1, "dequip retains the tracked pose");
            Near(b.Value, 0.8f, "dequip retains static output even on the host");
            b.Value = 0.123f;
            var unwornCopy = avatar.Duplicate(avatar.World.RootSlot);
            await Frames();
            var copiedOutputs = unwornCopy.FindExpressionRoot().FindChild("Outputs");
            Near(Get<float>(copiedOutputs.FindChild("A"), "Result"), 1, "an unworn copy keeps the tracked pose");
            var unwornStatic = copiedOutputs.FindChild("B");
            Near(Get<float>(unwornStatic, "Result"), 0.123f, "cloning an unworn avatar does not write static Base on startup");
            unwornCopy.Destroy();
            Playback(ramp);
            Check(Reference<Slot>(core, "State.CurrentExpression") == ramp, "unworn Playback accepts a new pose");
            Near(b.Value, 0, "unworn Playback writes static output");
            Playback(null);
            Check(Reference<Slot>(core, "State.CurrentExpression") == null, "unworn Playback accepts explicit clearing");
            Near(b.Value, 0.3f, "unworn clearing restores static Base");
            Playback(shortClip);
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulse(api, "ExpressionSystem/Internal.ResetState", true);
            await Frames();
            Near(b.Value, 0.3f, "unworn ResetState restores static Base");
            Near(a.Value, 0.8f, "unworn ResetState restores tracking Base");
            Select(1);
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(api, ExpressionSystemSetup.SetGestureRightTag, true, 1);
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(api, ExpressionSystemSetup.MenuSelectTag, true,
                catalog.FindChild("Short"));
            await Frames();
            Check(Get<int>(core, "State.Gesture.Right") == 0 && BothHandsAllowed(core) &&
                Reference<Slot>(core, "State.CurrentExpression") == shortClip && ContextMenuSelected(core),
                "unworn menu selection clears hands and holds the pose");
            Near(a.Value, 1, "unworn menu selection applies the tracked pose");
            Near(b.Value, 0.8f, "unworn menu selection applies the static pose");
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(api, ExpressionSystemSetup.MenuSelectTag, true, catalog);
            Playback(ramp);
            Check(ContextMenuSelected(core) && Reference<Slot>(core, "State.CurrentExpression") == shortClip,
                "invalid menu and direct playback requests preserve the unworn hold");
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument<Slot>(api, ExpressionSystemSetup.MenuSelectTag, true, null);
            Check(!ContextMenuSelected(core) && Reference<Slot>(core, "State.CurrentExpression") == null,
                "unworn menu clearing releases the hold and clears saved selection");
            Near(b.Value, 0.3f, "unworn menu clearing restores static Base");
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(api, ExpressionSystemSetup.MenuSelectTag, true,
                shortClip);
            Set(outputA, "TrackingWeight", 0.5f);
            tracking.Value = 0.65f; await Frames();
            Near(a.Value, 0.825f, "unworn tracking mixes the selected pose with live Base");
            Near(b.Value, 0.8f, "unworn tracking leaves the selected static output untouched");
            Set(outputA, "TrackingWeight", 0f);
            EquipAvatar(avatar); await Frames(30);
            Check(!ContextMenuSelected(core) && Reference<Slot>(core, "State.CurrentExpression") == null,
                "wear initialization clears a pose selected while unworn");
            Near(a.Value, 0.65f, "re-equip restores tracking Base");
            Near(b.Value, 0.3f, "re-equip restores static Base");
            Select(1); await Frames();
            Near(a.Value, 1, "re-equip re-enables selection without a hierarchy change");
            avatar.Parent = avatar.World.RootSlot; await Frames(30);
            Check(Get<int>(core, "State.Gesture.Right") == 1 && Reference<Slot>(core, "State.CurrentExpression") == shortClip,
                "hierarchy departure retains state despite different worn-flag update order");
            Near(a.Value, 1, "hierarchy departure retains the tracked pose");
            Near(b.Value, 0.8f, "hierarchy departure retains static output without a reset impulse");
            avatar.Parent = parent; await Frames(30);
            Check(Get<int>(core, "State.Gesture.Right") == 0 && Reference<Slot>(core, "State.CurrentExpression") == null,
                "reattachment resets retained state before input");
            Near(b.Value, 0.3f, "reattachment restores static Base before input");
            Select(1); await Frames(); Near(a.Value, 1, "reattachment accepts input after worn flags update");
            Check(expressions.GetComponentsInChildren<ProtoFluxNode>().Count(n => n.GetType().Name == "LocalUpdate") == 0,
                "output updates are event driven without LocalUpdate");
        }
        finally { avatar.Destroy(); }
        Console.WriteLine("OUTPUT WRITES: immediate final poses, no loop playback, live tracking, missing/reordered tracks and unworn copies passed");
    }

    private static async Task Frames(int count = 8) { for (int i = 0; i < count; i++) await default(NextUpdate); }
    private static T Get<T>(Slot slot, string name) => slot.ExpressionVariables<DynamicVariableBase<T>>().Single(v => v.VariableName.Value == VariablePath(slot, name)).DynamicValue;
    private static void Set<T>(Slot slot, string name, T value) => Check(slot.WriteDynamicVariable(VariablePath(slot, name), value) == DynamicVariableWriteResult.Success, "write " + name);
    private static void Near(float actual, float expected, string message, float tolerance = 0.01f) => Check(Math.Abs(actual - expected) < tolerance, $"{message}: {actual} ~= {expected}");
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
