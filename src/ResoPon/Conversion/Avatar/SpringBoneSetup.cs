using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Vrm;

// Portions adapted from modular-avatar-resonite; see THIRD-PARTY-NOTICES.md.
namespace VrmToResonitePackage;

internal static class SpringBoneSetup
{
    private const string TemplatePath = AvatarVariables.Space + "/dynamic_bone_template";
    private const string LegacyTemplatePath = AvatarVariables.Legacy + "/dynamic_bone_template";
    private const string DynBoneControllerTag = "modular_avatar/dynamic_bone_controller";
    private const string GeneratedColliderTag = "ResoPon.DynamicBoneCollider";
    private const string PhysBoneEndpointTag = "ResoPon.PhysBoneEndpoint";

    internal static string TemplateFromHierarchy(IEnumerable<string> names) =>
        names.Where(name => name != null).Select(TemplateFromObjectName).FirstOrDefault(template => template != null);

    private static string TemplateFromObjectName(string name)
    {
        name = name.ToLowerInvariant();
        if (name.Contains("pony") || name.Contains("twin")) return "long_hair";
        if (name.Contains("hair") || name.Contains("髪")) return "hair";
        if (name.Contains("tail") || name.Contains("尻尾") || name.Contains("しっぽ")) return "tail";
        if (name.Contains("ear") || name.Contains("kemono") || name.Contains("mimi") || name.Contains("耳")) return "ear";
        // VRoid names breast bones "Bust".
        if (name.Contains("breast") || name.Contains("bust") || name.Contains("胸") || name.Contains("おっぱい")) return "breast";
        if (name.Contains("skirt") || name.Contains("スカート")) return "skirt";
        return null;
    }

    public static void Apply(Slot root, AvatarModel vrm, IReadOnlyDictionary<int, Slot> resolvedNodes = null,
        Func<Slot, float> metersPerUnit = null)
        => Prepare(root, vrm, resolvedNodes, metersPerUnit)();

    // VRChat avatar setup inserts eye pivots, anchors and other slots under the rig.
    // Capture the prefab topology now, then attach drivers after the rig is ready.
    internal static Action Prepare(Slot root, AvatarModel vrm, IReadOnlyDictionary<int, Slot> resolvedNodes = null,
        Func<Slot, float> metersPerUnit = null, IReadOnlyDictionary<Slot, IReadOnlyList<Slot>> childOrder = null)
    {
        if (vrm.SpringChains.Count == 0) return () => { };
        return new Converter(root, resolvedNodes, metersPerUnit).Prepare(vrm, childOrder);
    }

    /// <summary>
    /// Holds the per-run state (the shared template root and which templates were already
    /// generated) that the modular-avatar-resonite reference keeps as instance fields.
    /// </summary>
    private sealed class Converter
    {
        private readonly Slot _root;
        private readonly Dictionary<string, Slot> _slotsByName;
        private readonly IReadOnlyDictionary<int, Slot> _resolvedNodes;
        private readonly Func<Slot, float> _metersPerUnit;
        private readonly Dictionary<int, List<IDynamicBoneCollider>> _colliderCache = new();
        private readonly HashSet<string> _generatedTemplates = new();

        private Slot _settingsRoot;
        private Slot _templateRoot;

        public Converter(Slot root, IReadOnlyDictionary<int, Slot> resolvedNodes, Func<Slot, float> metersPerUnit)
        {
            _root = root;
            _resolvedNodes = resolvedNodes;
            _metersPerUnit = metersPerUnit;
            _slotsByName = SlotIndex.Build(root);
        }

        public Action Prepare(AvatarModel vrm, IReadOnlyDictionary<Slot, IReadOnlyList<Slot>> childOrder)
        {
            var chains = new List<PreparedChain>();
            foreach (VrmSpringChain chain in vrm.SpringChains)
            {
                Predicate<Slot> include = null;
                HashSet<Slot> ignoredRoots = null;
                if (chain.JointNodes.Count > 0)
                {
                    var joints = chain.JointNodes.Select(index => ResolveNode(vrm, index)).ToHashSet();
                    if (joints.Contains(null))
                    {
                        UniLog.Warning($"揺れもののジョイントを解決できないためスキップしました: {chain.Name}");
                        continue;
                    }
                    include = joints.Contains;
                }
                else if (chain.ExcludedRootNodes.Count > 0)
                {
                    ignoredRoots = chain.ExcludedRootNodes.Select(index => ResolveNode(vrm, index)).ToHashSet();
                    include = slot => !ignoredRoots.Contains(slot);
                }
                foreach (int rootNode in chain.RootNodes)
                {
                    Slot boneRoot = ResolveNode(vrm, rootNode);
                    if (boneRoot == null)
                    {
                        UniLog.Warning($"揺れものボーンのノードが見つかりません: {vrm.GetNodeName(rootNode) ?? rootNode.ToString()}");
                        continue;
                    }
                    var depths = new OrderedDictionary<Slot, int>();
                    Include(boneRoot, 0);
                    VisitChildren(boneRoot, 1);
                    var owner = chain.ComponentOwnerNode is int index ? ResolveNode(vrm, index) : null;
                    bool isLeaf = !(childOrder?.GetValueOrDefault(boneRoot) ?? boneRoot.Children)
                        .Any(child => include == null || include(child));
                    chains.Add(new(boneRoot, owner, chain, depths, isLeaf));

                    void Include(Slot slot, int depth)
                    {
                        if ((include == null || include(slot)) && (!chain.IgnoreMultiChild ||
                            slot.Children.Count(child => include == null || include(child)) <= 1))
                            depths.Add(slot, depth);
                    }

                    void VisitChildren(Slot parent, int depth)
                    {
                        // Only an ignored transform reached from this chain's root prunes a branch.
                        if (ignoredRoots?.Contains(parent) == true) return;
                        // Record siblings together while their authored hierarchy is intact.
                        var children = childOrder?.GetValueOrDefault(parent) ?? parent.Children;
                        foreach (Slot child in children) Include(child, depth);
                        foreach (Slot child in children) VisitChildren(child, depth + 1);
                    }
                }
            }
            return () => Attach(vrm, chains);
        }

        private sealed record PreparedChain(Slot Root, Slot Owner, VrmSpringChain Source,
            OrderedDictionary<Slot, int> Depths, bool IsLeaf)
        {
            public bool InitiallyActive => Source.Enabled && Root.IsActive && (Owner?.IsActive ?? true);
        }

        private void Attach(AvatarModel vrm, List<PreparedChain> chains)
        {
            int count = 0;
            // SetupFromChildren claims position and rotation drives even for a disabled chain.
            // Reserve shared bones for enabled chains first, preserving source order within each group.
            foreach (var (root, owner, source, depths, isLeaf) in chains.OrderByDescending(c => c.InitiallyActive)
                         .ThenByDescending(c => c.Source.Enabled))
            {
                if (root.IsDestroyed || depths.Count == 0) continue;
                if (vrm.Source == ModelSource.VrchatFbx && source.AngleSegment is { } segment &&
                    isLeaf && depths.Count == 1 && depths.ContainsKey(root) && root.Parent != null &&
                    !root.Position_Field.IsDriven && !root.Rotation_Field.IsDriven &&
                    AttachAngleSegment(vrm, root, owner, source, segment))
                {
                    count++;
                    continue;
                }
                Slot controller = root.AddSlot("Dynamic Bone");
                // The Inspector lists components in attachment order.
                controller.AttachComponent<ValueField<string>>();
                var dynamicChain = controller.AttachComponent<DynamicBoneChain>();
                dynamicChain.Enabled = source.Enabled;
                dynamicChain.SetupFromChildren(root, false, depths.ContainsKey);
                if (dynamicChain.Bones.Count == 0)
                {
                    controller.Destroy();
                    continue;
                }
                if (vrm.Source == ModelSource.VrchatFbx)
                {
                    ApplyPhysBoneOrder(dynamicChain, depths.Keys);
                    SetPhysBoneRadii(dynamicChain, depths, source);
                }
                else
                    dynamicChain.BaseBoneRadius.Value = MathX.Max(0.001f, source.HitRadius);
                FinishChain(vrm, root, owner, source, controller, dynamicChain);
                count++;
            }
            UniLog.Log($"揺れものを {count} チェーン設定しました（テンプレート: {string.Join(", ", _generatedTemplates.OrderBy(s => s))}）。");
        }

        private bool AttachAngleSegment(AvatarModel vrm, Slot root, Slot owner, VrmSpringChain source,
            VrmSpringAngleSegment segment)
        {
            float units = _metersPerUnit?.Invoke(root) ?? 1f;
            if (!float.IsFinite(units) || units <= 0f) return false;
            float3 endpoint = (float3)vrm.ToImportedBoneOffset(segment.EndpointPosition) / units;
            if (!float.IsFinite(endpoint.x) || !float.IsFinite(endpoint.y) || !float.IsFinite(endpoint.z) ||
                endpoint.x == 0f && endpoint.y == 0f && endpoint.z == 0f) return false;

            Slot tip = root.AddSlot("Authored Endpoint");
            tip.Tag = PhysBoneEndpointTag;
            tip.LocalPosition = endpoint;
            Slot controller = root.AddSlot("Dynamic Bone");
            controller.AttachComponent<ValueField<string>>();
            var chain = controller.AttachComponent<DynamicBoneChain>();
            chain.Enabled = source.Enabled;
            chain.SetupFromChildren(root, false, slot => slot == root || slot == tip);
            if (chain.Bones.Count != 2)
            {
                controller.Destroy();
                tip.Destroy();
                return false;
            }
            SetAngleSegmentRadii(chain, source, units);
            FinishChain(vrm, root, owner, source, controller, chain, pinAngleSegment: true);
            chain.SimulateTerminalBones.Value = false;
            chain.Gravity.Value = new float3(0f, -segment.Gravity, 0f);
            float limitDegrees = Math.Min(segment.LimitDegrees, 89f);
            chain.Stiffness.Value = 1f - 0.5f * MathF.Sin(float.DegreesToRadians(limitDegrees));
            return true;
        }

        private void FinishChain(AvatarModel vrm, Slot root, Slot owner, VrmSpringChain source,
            Slot controller, DynamicBoneChain chain, bool pinAngleSegment = false)
        {
            foreach (int colliderIndex in source.ColliderIndices.Distinct())
                foreach (IDynamicBoneCollider collider in GetOrCreateColliders(vrm, colliderIndex))
                    chain.StaticColliders.Add().Target = collider;

            EnsureSettingsRoots();
            if (source.Enabled && owner != null && owner != root && !root.IsChildOf(owner))
                BindOwnerActivity(root, owner, chain);
            string template = GuessTemplateName(root) ?? (owner != null ? GuessTemplateName(owner) : source.ComponentOwnerTemplate);
            GenerateTemplateControls(chain, template, vrm.Source, pinAngleSegment);
            controller.Tag = DynBoneControllerTag;
        }

        private static void SetAngleSegmentRadii(DynamicBoneChain chain, VrmSpringChain source, float units)
        {
            float radius = source.HitRadius / units;
            chain.BaseBoneRadius.Value = radius;
            var curve = source.BuildRadiusCurve?.Invoke(1);
            if (curve == null) return;
            float rootRadius = Math.Max(0f, curve.Sample(0f));
            float tipRadius = Math.Max(0f, curve.Sample(1f));
            float peak = Math.Max(rootRadius, tipRadius);
            chain.BaseBoneRadius.Value = radius * peak;
            chain.Bones[0].RadiusModifier.Value = peak > 0f ? rootRadius / peak : 0f;
            chain.Bones[1].RadiusModifier.Value = peak > 0f ? tipRadius / peak : 0f;
        }

        private static void BindOwnerActivity(Slot bone, Slot owner, DynamicBoneChain chain)
        {
            // The bone already inherits activity from their common ancestors. Bind
            // the remaining owner-side fields after all converter reparenting.
            var drive = bone.AttachComponent<MultiBoolConditionDriver>();
            drive.Mode.Value = MultiBoolConditionDriver.ConditionMode.All;
            for (var slot = owner; slot != null && slot != bone && !bone.IsChildOf(slot); slot = slot.Parent)
                drive.Conditions.Add().Field.Target = slot.ActiveSelf_Field;
            chain.Enabled = owner.IsActive;
            drive.Target.Target = chain.EnabledField;
        }

        private static void ApplyPhysBoneOrder(DynamicBoneChain db, IEnumerable<Slot> authoredOrder)
        {
            if (db.Bones.Count < 2) return;
            // Keep FrooxEngine's choice of drivable, non-coincident slots.
            var collected = db.Bones.Select(bone => bone.BoneSlot.Target).ToArray();
            var selected = collected.ToHashSet();
            var ordered = authoredOrder.Where(selected.Contains).ToArray();
            if (collected.SequenceEqual(ordered)) return;
            db.Bones.Clear();
            foreach (Slot slot in ordered) db.Bones.Add().Assign(slot);
        }

        private void SetPhysBoneRadii(DynamicBoneChain db, IReadOnlyDictionary<Slot, int> sourceDepths, VrmSpringChain chain)
        {
            float radius = chain.HitRadius;
            if (_metersPerUnit != null)
            {
                Slot anchor = db.Bones[0].BoneSlot.Target;
                if (anchor != db.Slot.Parent)
                {
                    // When the root is filtered out, the first collected branch need not
                    // anchor the simulation. Match DynamicBoneChain's depth sort, including ties.
                    var slots = db.Bones.Select(bone => bone.BoneSlot.Target).ToArray();
                    Array.Sort(slots, (a, b) => a.HierachyDepth.CompareTo(b.HierachyDepth));
                    anchor = slots[0];
                }
                radius /= _metersPerUnit(anchor);
            }
            db.BaseBoneRadius.Value = radius;
            if (chain.BuildRadiusCurve == null) return;

            // SetupFromChildren can omit coincident bones. They still define the authored curve domain and peak.
            int deepest = sourceDepths.Values.Max();
            var curve = chain.BuildRadiusCurve(deepest + 1);
            if (curve == null) return;
            int maxDepth = Math.Max(1, deepest);
            var factorsByDepth = sourceDepths.Values.Distinct().ToDictionary(depth => depth,
                depth => Math.Max(0f, curve.Sample((float)depth / maxDepth)));
            float peak = factorsByDepth.Values.Max();
            db.BaseBoneRadius.Value = radius * peak;
            foreach (var bone in db.Bones)
            {
                int depth = sourceDepths[bone.BoneSlot.Target];
                bone.RadiusModifier.Value = peak > 0 ? factorsByDepth[depth] / peak : 0f;
            }
        }

        private void EnsureSettingsRoots()
        {
            if (_settingsRoot != null)
            {
                return;
            }

            _settingsRoot = AvatarSetup.EnsureAvatarSettingsRoot(_root);

            _templateRoot = _settingsRoot.AddSlot("Dynamic Bone Settings");
        }

        /// <summary>
        /// Ports modular-avatar-resonite's GenerateTemplateControls: a disabled template chain holds
        /// the opinionated defaults and exposes them as template DynamicVariables, while the member
        /// chain reads those same variables back. Both sides key off the template name.
        /// </summary>
        private void GenerateTemplateControls(DynamicBoneChain db, string templateName, ModelSource source,
            bool pinAngleSegment = false)
        {
            if (string.IsNullOrWhiteSpace(templateName))
            {
                templateName = "generic";
            }

            SetTemplateDefaultConfig(db, templateName, source);

            Slot templateRoot = null;
            DynamicBoneChain templateChain = null;
            Slot templateBindings = null;
            Slot variables = null;
            Slot legacyVariables = null;
            if (_generatedTemplates.Add(templateName))
            {
                templateRoot = _templateRoot.AddSlot(templateName);
                templateChain = templateRoot.AttachComponent<DynamicBoneChain>();
                templateChain.Enabled = false;
                templateBindings = templateRoot.AddSlot("(Internal) Bindings");
                SetTemplateDefaultConfig(templateChain, templateName, source);

                var groups = AvatarVariables.VariableSlot(_root, TemplatePath);
                if (groups.FindChild(templateName) == null)
                {
                    variables = groups.AddSlot(templateName);
                    legacyVariables = AvatarVariables.VariableSlot(_root, LegacyTemplatePath).AddSlot(templateName);
                }
            }

            IField<string> templateNameField = db.Slot.GetComponent<ValueField<string>>().Value;
            templateNameField.Value = templateName;

            BindField(chain => chain.Inertia);
            BindField(chain => chain.InertiaForce);
            BindField(chain => chain.Damping);
            BindField(chain => chain.Elasticity);
            BindField(chain => chain.Stiffness, bindMember: !pinAngleSegment);
            BindField(chain => chain.SimulateTerminalBones, bindMember: !pinAngleSegment);
            BindField(chain => chain.DynamicPlayerCollision);
            BindField(chain => chain.CollideWithOwnBody);
            BindField(chain => chain.HandCollisionVibration);
            BindField(chain => chain.CollideWithHead);
            BindField(chain => chain.CollideWithBody);
            BindField(chain => chain.Gravity, bindMember: !pinAngleSegment);
            BindField(chain => chain.GravitySpace.UseParentSpace);
            BindField(chain => chain.GravitySpace.Default);
            BindField(chain => chain.UseUserGravityDirection);
            BindField(chain => chain.LocalForce);
            BindField(chain => chain.IsGrabbable);
            BindField(chain => chain.GrabSlipping);
            BindField(chain => chain.GrabRadiusTolerance);
            BindField(chain => chain.GrabTerminalBones);
            BindField(chain => chain.GrabVibration);

            if (templateRoot != null)
            {
                // MA gives even its bone-less templates a separate activation group.
                var activator = templateRoot.AttachComponent<DynamicValueVariableDriver<bool>>();
                activator.VariableName.Value = AvatarVariables.Space + "/dynamic_bone_activator.DBGroup_" + Guid.NewGuid();
                activator.DefaultValue.Value = false;
                activator.Target.Target = templateChain.EnabledField;
            }

            void BindField<T>(Func<DynamicBoneChain, Sync<T>> getField, bool bindMember = true)
            {
                Sync<T> field = getField(db);

                // Template side: drive the template chain's field from the template variable.
                if (templateRoot != null)
                {
                    DynamicField<T> templateBinding = templateRoot.AttachComponent<DynamicField<T>>();
                    Sync<T> templateField = getField(templateChain);
                    // Keep the binding on the template so a duplicate can still publish its own name.
                    templateBinding.OverrideOnLink.Value = true;
                    if (variables != null)
                    {
                        var parameter = variables.AddSlot(field.Name);
                        var variable = parameter.AttachComponent<DynamicValueVariable<T>>();
                        variable.Value.Value = templateField.Value;
                        DriveTemplateVariableName(parameter, templateRoot.Name_Field, field.Name, variable.VariableName);
                        var alias = AvatarVariables.Alias(legacyVariables.AddSlot(field.Name), variable);
                        var legacyName = DriveTemplateVariableName(alias.Slot, templateRoot.Name_Field, field.Name,
                            alias.VariableName, LegacyTemplatePath);

                        var legacyBinding = templateBindings.AttachComponent<DynamicField<T>>();
                        legacyBinding.OverrideOnLink.Value = true;
                        legacyBinding.TargetField.Target = templateField;
                        var name = templateBindings.AttachComponent<ValueTextFormatDriver<string>>();
                        name.Source.Target = templateRoot.Name_Field;
                        name.Text.Target = legacyBinding.VariableName;
                        var format = templateBindings.AttachComponent<ValueDriver<string>>();
                        format.ValueSource.Target = legacyName.Format;
                        format.DriveTarget.Target = name.Format;
                    }
                    templateBinding.TargetField.Value = templateField.ReferenceID;
                    DriveTemplateVariableName(templateBindings, templateRoot.Name_Field, field.Name, templateBinding.VariableName);
                }

                // Member side: read the variable back into this chain's field.
                if (bindMember)
                {
                    Slot fieldBindingNode = db.Slot.AddSlot(field.Name);
                    DynamicField<T> binding = fieldBindingNode.AttachComponent<DynamicField<T>>();
                    binding.TargetField.Value = field.ReferenceID;
                    binding.OverrideOnLink.Value = false;
                    DriveTemplateVariableName(fieldBindingNode, templateNameField, field.Name, binding.VariableName);
                }
            }
        }

        /// <summary>
        /// Read the name directly. A concatenation fed by a separate ValueCopy can publish
        /// the same incomplete key for every template before the first copy update.
        /// </summary>
        private static ValueTextFormatDriver<string> DriveTemplateVariableName(Slot host, IField<string> templateName,
            string fieldName, IField<string> target, string path = TemplatePath)
        {
            var driver = host.AttachComponent<ValueTextFormatDriver<string>>();
            driver.Source.Target = templateName;
            driver.Format.Value = path + ".{0}." + fieldName;
            driver.Text.Target = target;
            return driver;
        }

        /// <summary>
        /// Opinionated per-template defaults adapted from modular-avatar-resonite's
        /// SetTemplateDefaultConfig. Generic chains do not intercept ordinary grabs.
        /// All templates explicitly set DynamicPlayerCollision/CollideWithOwnBody to this
        /// project's verified avatar conventions.
        /// </summary>
        private static void SetTemplateDefaultConfig(DynamicBoneChain db, string templateName, ModelSource source)
        {
            // PhysBone templates follow modular-avatar-resonite's Dynamics.cs. Its generic
            // template keeps the runtime defaults. VRM spring bones use the existing presets.
            if (source == ModelSource.VrchatFbx)
            {
                switch (templateName)
                {
                    case "skirt": SetMotion(0.8f, 2f, 50f, 600f, 0.75f); break;
                    case "breast": SetMotion(0.9f, 0.75f, 10f, 100f, 0.67f); break;
                    case "hair":
                    case "long_hair": SetMotion(0.34f, 2f, 16.2f, 100f, 0.2f); break;
                    case "ear": SetMotion(0.5f, 2f, 12.43f, 100f, 0.2f); break;
                    case "tail": SetMotion(0.2f, 2f, 5f, 100f, 0.2f); break;
                }
            }
            else
            {
                switch (templateName)
                {
                    case "breast":
                    case "hair":
                    case "long_hair": SetMotion(0.4f, -4f, 7f, 100f, 0.92f); break;
                    case "ear": SetMotion(0.4f, -4f, 7f, 100f, 0.9f); break;
                    case "tail": SetMotion(0.4f, -4f, 7f, 100f, 0.55f); break;
                    default: SetMotion(0.7f, -7f, 14f, 100f, 0.75f); break;
                }
            }

            // This project's verified convention; set explicitly even when matching Resonite defaults.
            db.IsGrabbable.Value = templateName != "generic";
            db.DynamicPlayerCollision.Value = true;
            db.CollideWithOwnBody.Value = false;

            void SetMotion(float inertia, float inertiaForce, float damping, float elasticity, float stiffness)
            {
                db.Inertia.Value = inertia;
                db.InertiaForce.Value = inertiaForce;
                db.Damping.Value = damping;
                db.Elasticity.Value = elasticity;
                db.Stiffness.Value = stiffness;
            }
        }

        /// <summary>
        /// Walks the bone root and its ancestors from the root downward, returning the first slot
        /// name that maps to a template. modular-avatar-resonite's TemplateFromObjectName plus a
        /// few VRM-specific aliases (Japanese names, VRoid's "Bust" breast bones).
        /// </summary>
        private static string GuessTemplateName(Slot boneRoot)
        {
            return TemplateFromHierarchy(boneRoot.EnumerateParents().Reverse().Append(boneRoot).Select(s => s.Name));
        }

        private List<IDynamicBoneCollider> GetOrCreateColliders(AvatarModel vrm, int colliderIndex)
        {
            if (_colliderCache.TryGetValue(colliderIndex, out List<IDynamicBoneCollider> existing))
            {
                return existing;
            }
            var result = new List<IDynamicBoneCollider>();
            _colliderCache[colliderIndex] = result;
            if (colliderIndex < 0 || colliderIndex >= vrm.SpringColliders.Count)
            {
                return result;
            }
            VrmSpringCollider collider = vrm.SpringColliders[colliderIndex];
            Slot slot = ResolveNode(vrm, collider.NodeIndex);
            if (slot == null)
            {
                return result;
            }
            // Resonite's sphere collider has no offset field; the slot position is the offset.
            float units = _metersPerUnit?.Invoke(slot) ?? 1f;
            float3 offset = (float3)vrm.ToImportedBoneOffset(collider.Offset) / units;
            float radius = collider.Radius / units;
            result.Add(CreateSphere(slot, offset, radius));
            if (collider.CapsuleHeight > 0f)
            {
                // MA places the first sphere at the center and the rest at interior
                // divisions of the full capsule height. Bound expansion on extreme inputs.
                float height = collider.CapsuleHeight;
                int count = 1 + (int)Math.Clamp(Math.Ceiling(Math.Max(0f, height - collider.Radius) / collider.Radius), 0, 255);
                float3 axis = (float3)collider.CapsuleDirection * (height / units);
                for (int i = 1; i < count; i++)
                    result.Add(CreateSphere(slot, offset + axis * ((float)i / count - 0.5f), radius));
            }
            if (collider.Tail.HasValue)
            {
                // VRM1 capsule: approximate with extra spheres along the capsule axis.
                float3 tail = vrm.ToImportedBoneOffset(collider.Tail.Value);
                float3 axis = tail - offset;
                int segments = MathX.Clamp((int)MathX.Ceil(axis.Magnitude / MathX.Max(collider.Radius, 0.01f)), 1, 4);
                for (int i = 1; i <= segments; i++)
                {
                    result.Add(CreateSphere(slot, offset + axis * ((float)i / segments), collider.Radius));
                }
            }
            return result;
        }

        private static IDynamicBoneCollider CreateSphere(Slot parent, float3 localPosition, float radius)
        {
            Slot colliderSlot = parent.AddSlot("DB Collider");
            colliderSlot.Tag = GeneratedColliderTag;
            colliderSlot.LocalPosition = localPosition;
            DynamicBoneSphereCollider sphere = colliderSlot.AttachComponent<DynamicBoneSphereCollider>();
            sphere.Radius.Value = radius;
            return sphere;
        }

        private Slot ResolveNode(AvatarModel vrm, int nodeIndex) =>
            AvatarSetup.ResolveModelNode(vrm, nodeIndex, _slotsByName, _resolvedNodes);
    }
}
