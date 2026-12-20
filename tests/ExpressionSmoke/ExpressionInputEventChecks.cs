using FrooxEngine;
using FrooxEngine.ProtoFlux;
using VrmToResonitePackage.Expressions;
using Nodes = FrooxEngine.ProtoFlux.Runtimes.Execution.Nodes;
using InputKey = Renderite.Shared.Key;
using static ExpressionTestFields;

// Substitute only sensor outputs, leaving the exported change detectors and actions intact.
internal static class ExpressionInputEventChecks
{
    public static async Task Run(Slot expressions)
    {
        var core = expressions.FindChild("API").FindChild("Internal");
        var api = expressions.FindChild("API");
        var catalog = expressions.FindChild("Clips");
        var modules = expressions.FindChild("Inputs").FindChild("HandGestures").Children
            .ToArray();
        var mocks = expressions.Parent.AddSlot("Temporary sensor inputs");
        var restore = new List<(ISyncRef Port, IWorldElement Target)>();
        // Save the equip-assigned reference so the worn flags can also exercise dequip.
        var assigner = expressions.Parent.FindChild("Avatar Root Identification")
            .GetComponent<FrooxEngine.CommonAvatar.AvatarUserReferenceAssigner>();
        var wearerReferences = assigner.References.Select(r => (Reference: r, User: r.Target)).ToArray();
        var originalStability = modules.ToDictionary(module => module, module => Get<float>(module, "StabilitySeconds"));
        void Gesture(string side, int value) => ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(
            api, side == "Left" ? ExpressionSystemSetup.TrySetGestureLeftTag : ExpressionSystemSetup.TrySetGestureRightTag, true, value);
        void Allow(bool value) => SetHandGesturesAllowed(core, value);
        Nodes.ValueInput<T> Replace<T>(Slot board, IWorldElement original) where T : unmanaged
        {
            var input = mocks.AddSlot("Sensor " + restore.Count).AttachComponent<Nodes.ValueInput<T>>();
            foreach (var port in board.GetComponentsInChildren<ProtoFluxNode>().SelectMany(n => n.AllInputs).ToArray())
                if (port.Target == original)
                {
                    restore.Add((port, port.Target));
                    port.Target = input;
                }
            return input;
        }
        try
        {
            foreach (var entry in wearerReferences) entry.Reference.Target = expressions.World.LocalUser;
            Allow(true); Gesture("Left", 1); Gesture("Right", 0);
            await Frames(30);
            var table = expressions.FindChild("DV").FindChild("GestureTable");
            var idleSelection = Reference<Slot>(core, "State.CurrentExpression");
            var mapped = Reference<Slot>(table, "L1R0");
            Set(table, "L1R0", catalog.FindChild("Angry"));
            await Frames(10);
            Check(Reference<Slot>(core, "State.CurrentExpression") == idleSelection, "idle frames do not reevaluate an edited table entry");
            Gesture("Left", 1);
            Check(Reference<Slot>(core, "State.CurrentExpression") == catalog.FindChild("Angry"), "next input evaluates the edited table entry");
            Set(table, "L1R0", mapped);
            Gesture("Left", 1);
            var smile = catalog.FindChild("Smile");
            var menuItem = smile.GetComponent<ContextMenuItemSource>();
            smile.ActiveSelf = false;
            await Frames(30);
            Check(Reference<Slot>(core, "State.CurrentExpression") == smile, "clip state edits do not reevaluate the gesture pair");
            Gesture("Left", 1);
            Check(Reference<Slot>(core, "State.CurrentExpression") == smile, "next gesture accepts the inactive clip");
            Check(menuItem.EnabledField.Value, "inactive expression does not change the menu Enabled field");
            smile.ActiveSelf = true;
            await Frames(30);
            Gesture("Left", 1);
            Check(Reference<Slot>(core, "State.CurrentExpression") == smile && menuItem.EnabledField.Value,
                "gesture event selects the restored clip");

            foreach (var module in modules)
            foreach (string side in new[] { "Left", "Right" })
            {
                var hand = module.FindChild(side);
                bool pad = module.Name is "Vive" or "WindowsMR";
                var controller = hand.GetComponentsInChildren<ProtoFluxNode>().Single(n => n.GetType().Name == module.Name + "Controller");
                var active = Replace<bool>(hand, ExpressionFlux.Out(controller, "IsActive"));
                var vrNode = hand.GetComponentsInChildren<Nodes.FrooxEngine.Users.UserVR_Active>().Single();
                var vrActive = Replace<bool>(hand, vrNode);
                Action<int> setCode;
                Nodes.ValueInput<Elements.Core.float2> axis = null;
                Nodes.ValueInput<bool> touch = null;
                var rotations = new List<Nodes.ValueInput<Elements.Core.floatQ>>();
                if (pad)
                {
                    axis = Replace<Elements.Core.float2>(hand, ExpressionFlux.Out(controller, "Touchpad"));
                    touch = Replace<bool>(hand, ExpressionFlux.Out(controller, "TouchpadTouch"));
                    setCode = code =>
                    {
                        double angle = (code - 4) * Math.PI / 4;
                        axis.Value.Value = new((float)Math.Sin(angle), (float)Math.Cos(angle));
                        touch.Value.Value = true;
                    };
                }
                else if (module.Name == "Index")
                {
                    string[] fingers = { "IndexFinger", "MiddleFinger", "RingFinger", "Pinky", "Thumb" };
                    foreach (string finger in fingers)
                    {
                        var pose = hand.GetComponentsInChildren<ProtoFluxNode>().Single(n => n.GetType().Name == "FingerPose" &&
                            ((Nodes.ValueInput<Renderite.Shared.BodyNode>)((ISyncRef)ExpressionFlux.Member(n, "FingerNode")).Target)
                                .Value.Value.ToString() == side + finger + "_Proximal");
                        rotations.Add(Replace<Elements.Core.floatQ>(hand, ExpressionFlux.Out(pose, "Rotation")));
                    }
                    setCode = code =>
                    {
                        for (int i = 0; i < 4; i++) rotations[i].Value.Value = Elements.Core.floatQ.Euler((code & (1 << i)) != 0 ? 60f : 10f, 0, 0);
                        float threshold = side == "Left" ? 25f : -25f;
                        rotations[4].Value.Value = Elements.Core.floatQ.Euler(0, threshold + ((code & 16) != 0 ? -10f : 30f), 0);
                    };
                }
                else
                {
                    string[] ports = module.Name == "Touch"
                        ? new[] { "ButtonYB_Touch", "ButtonXA_Touch", "GripClick", "JoystickTouch", "TriggerClick", "TriggerTouch", "ThumbRestTouch" }
                        : new[] { "JoystickTouch", "GripClick", "TriggerTouch", "TriggerClick" };
                    var sensors = ports.Select(port => Replace<bool>(hand, ExpressionFlux.Out(controller, port))).ToArray();
                    setCode = code => { for (int bit = 0; bit < sensors.Length; bit++) sensors[bit].Value.Value = (code & (1 << bit)) != 0; };
                }
                // Touch uses the contact-state specification below; other devices
                // retain the independent oracle from the live editor's drivers.
                int[] expected = module.Name switch
                {
                    "Touch" => Enumerable.Range(0, 128).Select(TouchExpected).ToArray(),
                    "Index" => new[] { 2,0,0,0,0,0,5,0,0,0,0,0,0,0,6,7,0,0,0,0,0,0,5,0,0,0,0,0,4,0,3,1 },
                    "Cosmos" => new[] { 2,4,6,3,7,0,0,0,0,0,0,0,1,0,0,0 },
                    _ => new[] { 0,1,2,3,4,5,6,7 }
                };
                async Task WaitSeconds(double seconds)
                {
                    double end = expressions.World.Time.WorldTime + seconds;
                    while (expressions.World.Time.WorldTime < end) await default(NextUpdate);
                }
                // Each task captures the value and duration at its start. Begin
                // with Neutral to catch accidental default-int suppression.
                setCode(Array.FindIndex(expected, value => value == 0));
                await Frames(10);
                Set(module, "StabilitySeconds", 0.3f);
                Gesture(side, 1);
                active.Value.Value = true;
                await WaitSeconds(0.4);
                Check(Get<int>(core, "State.Gesture." + side) == 1,
                    module.Name + "/" + side + ": desktop ignores active controller sensors");
                vrActive.Value.Value = true;
                await WaitSeconds(0.1);
                Check(Get<int>(core, "State.Gesture." + side) == 1,
                    module.Name + "/" + side + ": first Neutral waits for the captured delay");
                Set(module, "StabilitySeconds", 0.05f);
                await WaitSeconds(0.1);
                Check(Get<int>(core, "State.Gesture." + side) == 1,
                    module.Name + "/" + side + ": editing delay does not shorten a pending task");
                await WaitSeconds(0.2);
                Check(Get<int>(core, "State.Gesture." + side) == 0,
                    module.Name + "/" + side + ": first Neutral sends after the captured delay");
                setCode(0); await WaitSeconds(0.12);
                Check(Get<int>(core, "State.Gesture." + side) == expected[0],
                    module.Name + "/" + side + ": next change uses the edited delay");
                Gesture(side, 1); await Frames(10);
                Check(Get<int>(core, "State.Gesture." + side) == 1, module.Name + "/" + side + ": idle sensors preserve newer input");
                Set(core, "Config.AllowHandGesture." + side, false); await Frames(10);
                Check(Get<int>(core, "State.Gesture." + side) == 1,
                    module.Name + "/" + side + ": gate retains the accepted value");
                Check(HandGesturesAllowed(core, side == "Left" ? "Right" : "Left"),
                    module.Name + "/" + side + ": disabling one hand preserves the opposite permission");
                Set(core, "Config.AllowHandGesture." + side, true); await Frames(30);
                Check(Get<int>(core, "State.Gesture." + side) == expected[0], module.Name + "/" + side + ": re-enable detects current pose");
                active.Value.Value = false; await Frames(10);
                Check(Get<int>(core, "State.Gesture." + side) == -1,
                    module.Name + "/" + side + ": disconnect immediately sends the unavailable sentinel");
                Gesture(side, 4); active.Value.Value = true; await Frames(30);
                Check(Get<int>(core, "State.Gesture." + side) == expected[0], module.Name + "/" + side + ": reconnect submits physical pose");
                // VR exit clears just this hand without waiting for StabilitySeconds.
                int opposite = Get<int>(core, "State.Gesture." + (side == "Left" ? "Right" : "Left"));
                Set(module, "StabilitySeconds", 0.3f);
                vrActive.Value.Value = false; await Frames(3);
                Check(Get<int>(core, "State.Gesture." + side) == -1 &&
                    Get<int>(core, "State.Gesture." + (side == "Left" ? "Right" : "Left")) == opposite,
                    module.Name + "/" + side + ": VR exit immediately clears only its own hand");
                Gesture(side, 7); await WaitSeconds(0.4);
                Check(Get<int>(core, "State.Gesture." + side) == 7,
                    module.Name + "/" + side + ": idle desktop does not repeatedly send the sentinel");
                vrActive.Value.Value = true; await WaitSeconds(0.1);
                Check(Get<int>(core, "State.Gesture." + side) == 7,
                    module.Name + "/" + side + ": VR re-entry waits for a stable pose");
                await WaitSeconds(0.3);
                Check(Get<int>(core, "State.Gesture." + side) == expected[0],
                    module.Name + "/" + side + ": VR re-entry submits the unchanged physical pose");
                int nextCode = Array.FindIndex(expected, value => value != expected[0]);
                int thirdCode = Array.FindIndex(expected, value => value != expected[0] && value != expected[nextCode]);
                Set(module, "StabilitySeconds", 0.3f);
                Gesture(side, 7);
                setCode(nextCode); await WaitSeconds(0.15);
                Check(Get<int>(core, "State.Gesture." + side) == 7, module.Name + "/" + side + ": changed pose waits for its task");
                setCode(0); await WaitSeconds(0.4);
                Check(Get<int>(core, "State.Gesture." + side) == 7, module.Name + "/" + side + ": returning pose during timeout is dropped without a queued resend");
                Gesture(side, 7);
                setCode(nextCode); await WaitSeconds(0.15);
                setCode(thirdCode); await WaitSeconds(0.2);
                Check(Get<int>(core, "State.Gesture." + side) == 7, module.Name + "/" + side + ": expired snapshot for a different pose is discarded");
                await WaitSeconds(0.2);
                Check(Get<int>(core, "State.Gesture." + side) == 7, module.Name + "/" + side + ": replacement during timeout stays unsent even after holding it");
                Gesture(side, 7);
                setCode(nextCode); await WaitSeconds(0.1);
                Allow(false); await WaitSeconds(0.3);
                Check(Get<int>(core, "State.Gesture." + side) == 7, module.Name + "/" + side + ": pending task is rejected while input is disabled");
                // The authored false branch sends -1, but the public API rejects
                // it while AllowHandGestures is false.
                vrActive.Value.Value = false; await Frames(3);
                Check(Get<int>(core, "State.Gesture." + side) == 7,
                    module.Name + "/" + side + ": permission gate rejects the VR-exit sentinel");
                vrActive.Value.Value = true; await Frames(3);
                // Settle the mocked sensor while disabled before testing re-enable.
                setCode(0); await Frames(3); Allow(true); await WaitSeconds(0.4);
                Check(Get<int>(core, "State.Gesture." + side) == expected[0], module.Name + "/" + side + ": re-enable starts a new task");
                // Only the first snapshot survives an A -> B -> A round trip.
                // Dropped impulses do not extend the cooldown or capture a value.
                setCode(nextCode); await WaitSeconds(0.08);
                setCode(0); await WaitSeconds(0.08);
                setCode(nextCode); await WaitSeconds(0.19);
                Check(Get<int>(core, "State.Gesture." + side) == expected[nextCode], module.Name + "/" + side + ": admitted snapshot still sends when its pose returns");
                Gesture(side, 7);
                setCode(thirdCode); await WaitSeconds(0.22);
                Check(Get<int>(core, "State.Gesture." + side) == 7, module.Name + "/" + side + ": suppressed matching change did not create another delayed task");
                await WaitSeconds(0.18);
                Check(Get<int>(core, "State.Gesture." + side) == expected[thirdCode], module.Name + "/" + side + ": suppressed impulses do not extend the timeout and a later change sends");
                // A short disable/re-enable neither resets the timeout nor queues
                // another copy. The original snapshot may still match on completion.
                setCode(0); await WaitSeconds(0.08);
                Allow(false); await WaitSeconds(0.04);
                Allow(true); await WaitSeconds(0.23);
                Check(Get<int>(core, "State.Gesture." + side) == expected[0], module.Name + "/" + side + ": original admitted snapshot may send after quick re-enable");
                Gesture(side, 7); await WaitSeconds(0.2);
                Check(Get<int>(core, "State.Gesture." + side) == 7, module.Name + "/" + side + ": quick re-enable does not reset timeout or schedule a duplicate");
                // Exit during an admitted delay: -1 bypasses Timeout, and the
                // pending snapshot must not overwrite it when the delay expires.
                setCode(nextCode); await WaitSeconds(0.08);
                vrActive.Value.Value = false; await Frames(3);
                Check(Get<int>(core, "State.Gesture." + side) == -1,
                    module.Name + "/" + side + ": VR exit bypasses an active timeout");
                await WaitSeconds(0.35);
                Check(Get<int>(core, "State.Gesture." + side) == -1,
                    module.Name + "/" + side + ": pending snapshot cannot overwrite the VR-exit sentinel");
                setCode(0); await Frames(3);
                vrActive.Value.Value = true; await WaitSeconds(0.4);
                foreach (var entry in wearerReferences) entry.Reference.Target = null;
                await Frames(10);
                foreach (var entry in wearerReferences) entry.Reference.Target = expressions.World.LocalUser;
                await WaitSeconds(0.45);
                Check(Get<int>(core, "State.Gesture." + side) == expected[0], module.Name + "/" + side + ": rewear submits the unchanged physical pose");
                Set(module, "StabilitySeconds", 0f);
                int other = Get<int>(core, "State.Gesture." + (side == "Left" ? "Right" : "Left"));
                for (int code = 0; code < expected.Length; code++)
                {
                    setCode(code); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == expected[code],
                        $"{module.Name}/{side}: sensor input code {code} selects {expected[code]}");
                    Check(Get<int>(core, "State.Gesture." + (side == "Left" ? "Right" : "Left")) == other, "device input does not change the opposite hand");
                }
                if (module.Name == "Touch")
                {
                    // A real contact-only transition must select Neutral through
                    // the normal delay and table, rather than clearing expression.
                    string otherSide = side == "Left" ? "Right" : "Left";
                    var neutralRow = Reference<Slot>(core, "GestureTable.L0R0");
                    try
                    {
                        Set(core, "GestureTable.L0R0", smile);
                        Gesture(otherSide, 0);
                        setCode(8); await Frames(6); // Thumb on stick, index lifted.
                        Check(Get<int>(core, "State.Gesture." + side) == 4, side + ": lifted index selects Victory");
                        Set(module, "StabilitySeconds", 0.3f);
                        setCode(8 | 32); await WaitSeconds(0.1); // Index touches, no pull.
                        Check(Get<int>(core, "State.Gesture." + side) == 4, side + ": resting index waits before Neutral");
                        await WaitSeconds(0.3);
                        Check(Get<int>(core, "State.Gesture." + side) == 0 &&
                            Reference<Slot>(core, "State.CurrentExpression") == smile,
                            side + ": resting index selects the mapped Neutral expression");
                        setCode(8); await WaitSeconds(0.4);
                        Check(Get<int>(core, "State.Gesture." + side) == 4, side + ": lifting index restores Victory");
                        Set(module, "StabilitySeconds", 0f);
                        setCode(0); await Frames(6);
                        Check(Get<int>(core, "State.Gesture." + side) == 2, side + ": releasing all contacts selects Open");
                        setCode(32 | 4); await Frames(6);
                        Check(Get<int>(core, "State.Gesture." + side) == 7, side + ": grip plus resting index selects ThumbsUp");
                        setCode(32 | 4 | 64); await Frames(6);
                        Check(Get<int>(core, "State.Gesture." + side) == 1, side + ": thumbrest plus grip and resting index selects Fist");
                        Gesture(side, 7);
                        setCode(32 | 4 | 1 | 2 | 8 | 64); await Frames(6);
                        Check(Get<int>(core, "State.Gesture." + side) == 7,
                            side + ": changing thumb contacts within the same pose does not resend");
                    }
                    finally
                    {
                        Set(core, "GestureTable.L0R0", neutralRow);
                        Gesture(otherSide, other);
                    }
                }
                if (pad)
                {
                    foreach (float x in new[] { -0.001f, 0f, 0.001f })
                    {
                        axis.Value.Value = new(x, -1); await Frames(6);
                        Check(Get<int>(core, "State.Gesture." + side) == 0, "both sides of the downward seam select Direction.0");
                    }
                    foreach (float degrees in new[] { 22.4f, 22.6f, -22.4f, -22.6f })
                    {
                        double radians = degrees * Math.PI / 180;
                        axis.Value.Value = new((float)Math.Sin(radians), (float)Math.Cos(radians)); await Frames(6);
                        int sector = degrees > 22.5f ? 5 : degrees < -22.5f ? 3 : 4;
                        Check(Get<int>(core, "State.Gesture." + side) == sector, "pad sector boundary " + degrees);
                    }
                    setCode(4); Set(module, "Direction.4", 7); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 7, "editing a direction assignment refreshes the gesture");
                    Set(module, "Direction.4", 4); touch.Value.Value = false; await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 0, "pad release returns Neutral");
                }
                if (module.Name == "Index")
                {
                    // Exercise the exported graph and normal event path for all
                    // 3^5 states; this oracle describes hand shapes, not angles.
                    for (int states = 0; states < 243; states++)
                    {
                        int remaining = states;
                        string shape = "";
                        for (int finger = 0; finger < 5; finger++)
                        {
                            int state = remaining % 3; remaining /= 3;
                            shape += "OMC"[state];
                            rotations[finger].Value.Value = finger == 4
                                ? Elements.Core.floatQ.Euler(0, (side == "Left" ? 25f : -25f) + new[] { 30f, 10f, -10f }[state], 0)
                                : Elements.Core.floatQ.Euler(new[] { 10f, 30f, 60f }[state], 0, 0);
                        }
                        int selected = shape switch
                        {
                            "CCCCC" => 1, "OOOOO" => 2, "OCCCC" => 3, "OOCCC" => 4,
                            "OCCOO" or "OCCOM" or "OCCOC" => 5, "OCCCO" => 6, "CCCCO" => 7,
                            _ => 0
                        };
                        await Frames(6);
                        Check(Get<int>(core, "State.Gesture." + side) == selected, $"Index/{side}: {shape} selects {selected}");
                        Check(Get<int>(core, "State.Gesture." + (side == "Left" ? "Right" : "Left")) == other,
                            "intermediate Index input does not change the opposite hand");
                    }
                    setCode(30); await Frames(6);
                    rotations[0].Value.Value = Elements.Core.floatQ.Euler(19.9f, 0, 0); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 3, "index angle below open boundary makes FingerPoint");
                    rotations[0].Value.Value = Elements.Core.floatQ.Euler(20.1f, 0, 0); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 0, "index angle above open boundary enters Neutral");
                    rotations[0].Value.Value = Elements.Core.floatQ.Euler(39.9f, 0, 0); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 0, "index angle below closed boundary remains Neutral");
                    rotations[0].Value.Value = Elements.Core.floatQ.Euler(40.1f, 0, 0); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 1, "index angle above threshold makes Fist");
                    Set(module, "FingerThreshold", 70f); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 0, "editing finger threshold refreshes detection");
                    Set(module, "FingerThreshold", 40f);
                    rotations[0].Value.Value = Elements.Core.floatQ.Euler(30f, 0, 0); await Frames(6);
                    Set(module, "FingerNeutralRange", 0f); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 3, "zero finger neutral range restores binary detection");
                    Set(module, "FingerNeutralRange", -10f); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 3, "negative finger neutral range cannot overlap states");
                    Set(module, "FingerNeutralRange", 20f); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 0, "editing finger neutral range restores intermediate detection");
                    setCode(15); await Frames(6);
                    float boundary = side == "Left" ? 25f : -25f;
                    rotations[4].Value.Value = Elements.Core.floatQ.Euler(0, boundary + 20.1f, 0); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 7, "thumb angle above open boundary makes ThumbsUp");
                    rotations[4].Value.Value = Elements.Core.floatQ.Euler(0, boundary + 19.9f, 0); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 0, "thumb angle below open boundary enters Neutral");
                    rotations[4].Value.Value = Elements.Core.floatQ.Euler(0, boundary + 0.1f, 0); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 0, "thumb angle above closed boundary remains Neutral");
                    Set(module, "ThumbNeutralRange", 0f); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 7, "zero thumb neutral range restores binary detection");
                    Set(module, "ThumbNeutralRange", -10f); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 7, "negative thumb neutral range cannot overlap states");
                    Set(module, "ThumbNeutralRange", 20f); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 0, "editing thumb neutral range restores intermediate detection");
                    rotations[4].Value.Value = Elements.Core.floatQ.Euler(0, boundary - 0.1f, 0); await Frames(6);
                    Check(Get<int>(core, "State.Gesture." + side) == 1, "thumb angle below side threshold makes Fist");
                    string otherSide = side == "Left" ? "Right" : "Left";
                    var neutralRow = Reference<Slot>(core, "GestureTable.L0R0");
                    try
                    {
                        Set(core, "GestureTable.L0R0", smile); Gesture(otherSide, 0);
                        setCode(31); await Frames(6);
                        Set(module, "StabilitySeconds", 0.3f);
                        rotations[0].Value.Value = Elements.Core.floatQ.Euler(30f, 0, 0);
                        await WaitSeconds(0.1);
                        Check(Get<int>(core, "State.Gesture." + side) == 1, "intermediate Index pose waits for stability");
                        await WaitSeconds(0.3);
                        Check(Get<int>(core, "State.Gesture." + side) == 0 && Reference<Slot>(core, "State.CurrentExpression") == smile,
                            "intermediate Index pose selects the mapped Neutral expression");
                        setCode(30); await WaitSeconds(0.4);
                        Check(Get<int>(core, "State.Gesture." + side) == 3, "extending the intermediate finger restores FingerPoint");
                        setCode(31); await WaitSeconds(0.4);
                        Check(Get<int>(core, "State.Gesture." + side) == 1, "closing the intermediate finger restores Fist");
                        setCode(0); await WaitSeconds(0.4);
                        Check(Get<int>(core, "State.Gesture." + side) == 2, "fully open Index hand remains HandOpen");
                    }
                    finally
                    {
                        Set(core, "GestureTable.L0R0", neutralRow); Gesture(otherSide, other);
                    }
                }
                active.Value.Value = false;
                Set(module, "StabilitySeconds", originalStability[module]);
                await Frames(10);
            }
            var keys = new Dictionary<InputKey, List<Nodes.ValueInput<bool>>>();
            var keyboard = expressions.FindChild("Inputs").FindChild("Keyboard");
            foreach (var board in keyboard.Children.Select(hand => hand.FindChild("Logic")))
            {
                foreach (var keyNode in board.GetComponentsInChildren<ProtoFluxNode>().Where(n => n.GetType().Name == "KeyHeld").ToArray())
                {
                    IWorldElement input = ((ISyncRef)ExpressionFlux.Member(keyNode, "Key")).Target;
                    InputKey key;
                    if (input is Nodes.ValueInput<InputKey> literal) key = literal.Value.Value;
                    else
                    {
                        while (input is not ProtoFluxNode) input = input.Parent;
                        string path = ((ProtoFluxNode)input).Slot.GetComponentsInChildren<GlobalValue<string>>().Single().Value.Value;
                        string name = path.Split('/').Last();
                        key = Get<InputKey>(board.Parent.FindChild("DV").FindChild(name), name);
                    }
                    if (!keys.TryGetValue(key, out var sensors)) keys[key] = sensors = new();
                    sensors.Add(Replace<bool>(board, keyNode));
                }
            }
            void Key(InputKey key, bool held)
            {
                foreach (var sensor in keys[key]) sensor.Value.Value = held;
            }
            await Frames(10);
            Gesture("Left", 0); Gesture("Right", 0);
            Key(InputKey.Keypad1, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 0 && Get<int>(core, "State.Gesture.Right") == 0,
                "keypad alone does not trigger either hand");
            Key(InputKey.Shift, true);
            await Frames(10);
            Check(Get<int>(core, "State.Gesture.Left") == 1 && Get<int>(core, "State.Gesture.Right") == 0,
                "Shift plus keypad sends only the left-hand input");
            Gesture("Left", 4);
            await Frames(10);
            Check(Get<int>(core, "State.Gesture.Left") == 4, "held keyboard chord does not repeatedly overwrite later input");
            Key(InputKey.Keypad1, false);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 4, "keyboard release preserves the last input");
            Allow(false);
            Key(InputKey.Keypad1, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 1 && NoHandsAllowed(core) &&
                Reference<Slot>(core, "State.CurrentExpression") == smile, "keyboard selects a pose while hand gestures are disabled");
            Gesture("Left", 4); await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 1, "disabled gesture API cannot overwrite keyboard selection");
            Allow(true);
            Gesture("Left", 4); await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 4, "enabling gestures does not resend a held keyboard chord");
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(api, ExpressionSystemSetup.MenuSelectTag, true, smile);
            Key(InputKey.Keypad1, false); await Frames(5);
            Key(InputKey.Keypad1, true); await Frames(5);
            Check(ContextMenuSelected(core) && Gestures(core) == (1, 0) && Reference<Slot>(core, "State.CurrentExpression") == smile,
                "a fresh physical keyboard chord updates hand state without overwriting the held menu expression");
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulse(api, ExpressionSystemSetup.ResetTag, true);
            Key(InputKey.Keypad1, false);
            await Frames(5);
            Key(InputKey.Keypad1, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 1, "keyboard chord fires again after release and repress");
            Key(InputKey.Keypad2, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 1, "pressing another keypad key while holding the first does not retrigger");
            Key(InputKey.Keypad2, false);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 1, "releasing another key does not retrigger the held chord");
            Key(InputKey.Keypad1, false);
            await Frames(5);
            Key(InputKey.Keypad1, true); Key(InputKey.Keypad3, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 1, "simultaneous keys select the lowest gesture index");
            Key(InputKey.Keypad1, false); Key(InputKey.Keypad3, false);
            await Frames(5);
            var leftSettings = keyboard.FindChild("Left").FindChild("DV");
            var rightSettings = keyboard.FindChild("Right").FindChild("DV");
            Set(leftSettings.FindChild("Tag"), "Tag", ExpressionSystemSetup.SetGestureRightTag);
            Key(InputKey.Keypad1, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Right") == 1, "keyboard sender reads the edited hand tag");
            Key(InputKey.Keypad1, false);
            Set(leftSettings.FindChild("Tag"), "Tag", ExpressionSystemSetup.SetGestureLeftTag);
            await Frames(5);
            Check(Get<InputKey>(rightSettings.FindChild("Modifier"), "Modifier") == InputKey.Control,
                "right-hand modifier remains Ctrl");
            Key(InputKey.Keypad0, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 0, "keypad zero sends Neutral through the shared sender");
            Key(InputKey.Keypad0, false);
            Key(InputKey.Shift, false);
            Key(InputKey.Control, true);
            Gesture("Left", 4); Gesture("Right", 4);
            await Frames(5);
            Key(InputKey.Keypad1, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 4 && Get<int>(core, "State.Gesture.Right") == 1,
                "Ctrl plus keypad sends only the right-hand input");
            Key(InputKey.Shift, true);
            await Frames(10);
            Check(Get<int>(core, "State.Gesture.Left") == 1 && Get<int>(core, "State.Gesture.Right") == 1,
                "adding Shift to a held Ctrl chord updates Left and retains Right");
            Key(InputKey.Keypad1, false);
            await Frames(5);
            Key(InputKey.Control, false);
            await Frames(5);
            var retainedExpression = Reference<Slot>(core, "State.CurrentExpression");
            Check(retainedExpression != null, "wearer gate check begins with a selected expression");
            foreach (var entry in wearerReferences) entry.Reference.Target = null;
            await Frames(5);
            Gesture("Left", 6);
            Key(InputKey.Keypad1, true);
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 6 && Reference<Slot>(core, "State.CurrentExpression") == retainedExpression,
                "HasLocalUser false permits direct API values while keyboard input and Internal selection stay gated");
            // Simulate another wearer by keeping HasLocalUser false and supplying HasUser=true.
            foreach (var board in new[] { api.FindChild("Method").FindChild("SelectMenuExpression"), core.FindChild("ResetState") })
            {
                var hasUser = board.GetComponentsInChildren<Nodes.FrooxEngine.Variables.DynamicVariableValueInput<bool>>()
                    .Single(n => n.Slot.GetComponentInChildren<GlobalValue<string>>().Value.Value == "Avatar/HasUser");
                Replace<bool>(board, ExpressionFlux.Out(hasUser, "Value")).Value.Value = true;
            }
            await Frames(5);
            var hands = Gestures(core);
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulseWithArgument(api, ExpressionSystemSetup.MenuSelectTag, true, smile);
            Check(Gestures(core) == hands && !ContextMenuSelected(core) && Reference<Slot>(core, "State.CurrentExpression") == retainedExpression,
                "menu selection leaves another wearer's hands, hold and pose untouched");
            ProtoFluxHelper.DynamicImpulseHandler.TriggerDynamicImpulse(api, ExpressionSystemSetup.ResetTag, true);
            Check(Gestures(core) == hands && Reference<Slot>(core, "State.CurrentExpression") == retainedExpression,
                "reset leaves another wearer's hands and pose untouched");
            foreach (var entry in wearerReferences) entry.Reference.Target = expressions.World.LocalUser;
            await Frames(5);
            Check(Get<int>(core, "State.Gesture.Left") == 1, "HasLocalUser true accepts a held chord when wearing begins");
            Key(InputKey.Keypad1, false);
            Key(InputKey.Shift, false);
            await Frames(5);
        }
        finally
        {
            foreach (var entry in wearerReferences) entry.Reference.Target = entry.User;
            foreach (var (port, target) in restore) port.Target = target;
            mocks.Destroy();
            foreach (var (module, stability) in originalStability) Set(module, "StabilitySeconds", stability);
        }
        await Frames(10);
        Allow(true); Gesture("Left", 0); Gesture("Right", 0);
        await Frames(30);
    }

    private static int TouchExpected(int sensors)
    {
        bool thumb = (sensors & (1 | 2 | 8 | 64)) != 0;
        bool grip = (sensors & 4) != 0;
        // Columns: off, contact only, click without contact, contact and click.
        // This table is the posture specification, independent of packed Flux codes.
        int[] poses = (thumb, grip) switch
        {
            (false, false) => new[] { 2, 0, 0, 0 },
            (true, false) => new[] { 4, 0, 5, 5 },
            (false, true) => new[] { 6, 7, 7, 7 },
            (true, true) => new[] { 3, 1, 1, 1 }
        };
        return poses[((sensors & 32) != 0 ? 1 : 0) | ((sensors & 16) != 0 ? 2 : 0)];
    }

    private static async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await default(NextUpdate);
    }
    private static T Get<T>(Slot slot, string name) =>
        slot.ExpressionVariables<DynamicValueVariable<T>>().Single(v => v.VariableName.Value == VariablePath(slot, name)).Value.Value;
    private static void Set<T>(Slot slot, string name, T value)
    {
        if (slot.WriteDynamicVariable(VariablePath(slot, name), value) != DynamicVariableWriteResult.Success)
            throw new InvalidOperationException("Cannot write " + name);
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("EVENTS: " + message);
    }
}
