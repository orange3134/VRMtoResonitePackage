using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage;

/// <summary>
/// Maps a VRM morph-target bind (mesh index + morph index) onto an imported
/// SkinnedMeshRenderer blendshape field, preferring name matches via targetNames
/// and falling back to raw indices.
/// </summary>
internal sealed class BlendshapeResolver
{
    private readonly VrmModel _vrm;
    private readonly List<SkinnedMeshRenderer> _renderers;
    private readonly Dictionary<string, Slot> _slotsByName;
    private readonly Dictionary<SkinnedMeshRenderer, string> _rendererPaths;
    private readonly Dictionary<int, SkinnedMeshRenderer[]> _identityRenderers = new();
    private readonly Dictionary<IField<float>, float> _initialWeights = new();

    public BlendshapeResolver(Slot root, VrmModel vrm) : this(root, vrm, null) { }

    public BlendshapeResolver(Slot root, VrmModel vrm, IReadOnlyDictionary<int, Slot> resolvedNodes,
        IReadOnlyDictionary<Expressions.ExpressionBinding, float> initialOverrides = null)
    {
        _vrm = vrm;
        _renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>();
        _slotsByName = SlotIndex.Build(root);
        _rendererPaths = _renderers.ToDictionary(skin => skin, skin => RelativePath(skin.Slot));
        ApplyInitialOverrides(initialOverrides);
        foreach (var skin in _renderers)
            for (int i = 0; i < skin.MeshBlendshapeCount; i++)
            {
                var field = skin.BlendShapeWeights.GetElement(i);
                _initialWeights[field] = field.Value;
            }
        foreach (int node in vrm.Source == ModelSource.VrchatFbx && resolvedNodes != null
                     ? vrm.NodeTargets.Keys.Union(resolvedNodes.Keys) : vrm.NodeTargets.Keys)
        {
            Slot slot = null;
            resolvedNodes?.TryGetValue(node, out slot);
            _identityRenderers[node] = _renderers.Where(skin => skin.Slot == slot).ToArray();
        }
        if (vrm.Source is ModelSource.Vrm0 or ModelSource.Vrm1)
        {
            foreach (var (node, _, skin) in AvatarSetup.FindVrmMeshRenderers(vrm, _renderers, resolvedNodes))
                _identityRenderers.TryAdd(node, [skin]);
            if (resolvedNodes != null)
                foreach (int node in resolvedNodes.Keys)
                    _identityRenderers.TryAdd(node, []);
        }

        string RelativePath(Slot slot)
        {
            var parts = new Stack<string>();
            for (; slot != null && slot != root; slot = slot.Parent) parts.Push(slot.Name);
            return string.Join("/", parts);
        }
    }

    public IField<float> Resolve(VrmExpressionBind bind)
    {
        return ResolveWithRenderer(bind).field;
    }

    public IField<float> ResolveExpression(Expressions.ExpressionBinding binding)
    {
        string path = string.Join("/", new[] { _vrm.MeshBindingRootPath, binding.Path }.Where(p => !string.IsNullOrEmpty(p)));
        var matches = _renderers.Where(skin => !skin.IsDestroyed && (_rendererPaths[skin] == path ||
            (_vrm.MeshBindingRootPath == null && binding.Path.Length > 0 &&
             _rendererPaths[skin].EndsWith("/" + binding.Path, StringComparison.Ordinal)))).ToArray();
        return matches.Length == 1 ? matches[0].TryGetBlendShape(binding.Shape) : null;
    }

    internal IReadOnlyDictionary<Expressions.ExpressionBinding, float> ExpressionFaceValues(
        IEnumerable<Expressions.ExpressionBinding> bindings)
    {
        var result = new Dictionary<Expressions.ExpressionBinding, float>();
        if (_vrm.ExpressionFaceMeshIndex < 0) return result;
        var faces = EnumerateCandidates(new VrmExpressionBind { MeshIndex = _vrm.ExpressionFaceMeshIndex })
            .Distinct().ToArray();
        if (faces.Length != 1) return result;
        var fields = Enumerable.Range(0, faces[0].BlendShapeWeights.Count).Select(i => (IField<float>)faces[0].BlendShapeWeights.GetElement(i)).ToHashSet();
        foreach (var binding in bindings.Distinct())
        {
            if (_vrm.ExpressionVisemeNames.Contains(binding.Shape) || Vrchat.VrchatExpressionDetection.IsViseme(binding.Shape)) continue;
            var field = ResolveExpression(binding);
            if (field != null && fields.Contains(field) && _initialWeights.TryGetValue(field, out float baseline))
                result[binding] = baseline;
        }
        return result;
    }

    public float? InitialWeight(IField<float> field) => field != null && _initialWeights.TryGetValue(field, out float value) ? value : null;

    internal Dictionary<Expressions.ExpressionBinding, float> ApplyBaseExpressionDefaults(
        IReadOnlyDictionary<Expressions.ExpressionBinding, float> values)
    {
        // Use the same exact face identity and viseme exclusions as expression import.
        // Candidate clips can still contain clothing curves at this stage.
        var applied = new Dictionary<Expressions.ExpressionBinding, float>();
        foreach (var binding in ExpressionFaceValues(values.Keys).Keys)
        {
            var field = ResolveExpression(binding);
            if (field.IsDriven) continue;
            field.Value = values[binding];
            _initialWeights[field] = values[binding];
            applied.Add(binding, values[binding]);
        }
        return applied;
    }

    internal void ApplyInitialOverrides(IReadOnlyDictionary<Expressions.ExpressionBinding, float> values, bool updateBaseline = false)
    {
        if (values == null) return;
        foreach (var (binding, value) in values)
        {
            var field = ResolveExpression(binding);
            if (field != null && !field.IsDriven)
            {
                field.Value = value;
                if (updateBaseline) _initialWeights[field] = value;
            }
        }
    }

    public (SkinnedMeshRenderer skin, IField<float> field) ResolveWithRenderer(VrmExpressionBind bind)
    {
        string targetName = (bind.Target as MorphTarget.Named)?.Name;
        int index = bind.MorphIndex;
        if (index >= 0 && bind.MeshIndex >= 0 && bind.MeshIndex < _vrm.MeshTargetNames.Count)
        {
            List<string> names = _vrm.MeshTargetNames[bind.MeshIndex];
            if (index < names.Count) targetName = names[index];
        }

        foreach (SkinnedMeshRenderer skin in EnumerateCandidates(bind, byIndex: index >= 0 && string.IsNullOrEmpty(targetName)))
        {
            if (!string.IsNullOrEmpty(targetName))
            {
                IField<float> byName = skin.TryGetBlendShape(targetName);
                if (byName != null)
                {
                    return (skin, byName);
                }
            }
            else if (index >= 0 && index < skin.MeshBlendshapeCount)
            {
                return (skin, skin.BlendShapeWeights.GetElement(index));
            }
        }
        UniLog.Warning($"ブレンドシェイプが見つかりません: node={bind.NodeIndex}, mesh={bind.MeshIndex}, morph={bind.MorphIndex}, name={targetName ?? "(なし)"}");
        return (null, null);
    }

    private IEnumerable<SkinnedMeshRenderer> EnumerateCandidates(VrmExpressionBind bind, bool byIndex = false)
    {
        if (bind.NodeIndex >= 0)
        {
            if (_identityRenderers.TryGetValue(bind.NodeIndex, out var skins))
                foreach (var skin in skins)
                    if (!skin.IsDestroyed) yield return skin;
            yield break;
        }
        if (bind.RequiredRendererName != null)
        {
            var matches = _renderers.Where(r => r.Slot.Name == bind.RequiredRendererName).ToArray();
            if (matches.Length == 1) yield return matches[0];
            yield break;
        }
        if (_vrm.MeshToNodes.TryGetValue(bind.MeshIndex, out var identityNodes) &&
            identityNodes.Any(_identityRenderers.ContainsKey))
        {
            foreach (int node in identityNodes)
                if (_identityRenderers.TryGetValue(node, out var renderers))
                    foreach (var skin in renderers)
                        if (!skin.IsDestroyed) yield return skin;
            yield break;
        }
        if (_vrm.MeshBindingPaths.TryGetValue(bind.MeshIndex, out string bindingPath))
        {
            if (_vrm.MeshBindingRootPath != null)
            {
                string path = string.Join("/", new[] { _vrm.MeshBindingRootPath, bindingPath }.Where(p => p.Length > 0));
                var exact = _renderers.Where(skin => _rendererPaths[skin] == path).ToArray();
                if (exact.Length == 1) yield return exact[0];
                yield break;
            }
            // Import wrappers can add ancestors, but every segment of the authored path
            // must match. Ambiguous or missing paths must never target a namesake mesh.
            var matches = _renderers.Where(skin => _rendererPaths[skin] == bindingPath ||
                (bindingPath.Length > 0 && _rendererPaths[skin].EndsWith("/" + bindingPath, StringComparison.Ordinal))).ToArray();
            if (matches.Length == 1) yield return matches[0];
            yield break;
        }
        // A VRM mesh can be uninstantiated or ambiguous. Only its identified renderers are eligible.
        if (_vrm.Source is ModelSource.Vrm0 or ModelSource.Vrm1) yield break;
        _vrm.MeshToNodes.TryGetValue(bind.MeshIndex, out List<int> nodes);
        if (byIndex)
        {
            // A Unity channel number is local to its renderer. A name hint must identify exactly one.
            if (nodes?.Count == 1)
            {
                string name = _vrm.GetNodeName(nodes[0]);
                var matches = _renderers.Where(skin => skin.Slot.Name == name).ToArray();
                if (matches.Length == 1) yield return matches[0];
            }
            yield break;
        }
        // VRChat bindings without an exact path can use the legacy shape-name search.
        if (nodes != null)
        {
            foreach (int nodeIndex in nodes)
            {
                string nodeName = _vrm.GetNodeName(nodeIndex);
                if (nodeName != null && _slotsByName.TryGetValue(nodeName, out Slot slot))
                {
                    foreach (SkinnedMeshRenderer skin in slot.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        yield return skin;
                    }
                }
            }
        }
        foreach (SkinnedMeshRenderer skin in _renderers)
        {
            yield return skin;
        }
    }
}
