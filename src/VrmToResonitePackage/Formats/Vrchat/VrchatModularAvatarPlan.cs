namespace VrmToResonitePackage.Vrchat;

/// <summary>Indices refer to the original hierarchy throughout the plan. Node zero is the export root.</summary>
internal sealed record VrchatModularAvatarPlan(
    IReadOnlyList<VrchatModularAvatarPlan.Merge> Merges,
    IReadOnlyList<VrchatModularAvatarPlan.Proxy> Proxies)
{
    public readonly record struct Node(string Name, int Parent, bool HasRenderer = false, float MetersPerUnit = 1f);
    public sealed record Merge(IReadOnlyDictionary<int, int> Mappings, IReadOnlyList<Edit> Edits, string Warning = null);
    // A null destination removes the consumed bone. Other edits preserve the child's world pose.
    public readonly record struct Edit(int Source, int? Destination);
    public readonly record struct Proxy(int Source, int Target, bool KeepWorldPosition, bool KeepWorldRotation, float? LocalScale);

    public static VrchatModularAvatarPlan Create(IReadOnlyList<Node> nodes,
        IReadOnlyDictionary<VrchatBoneTarget, int> identities, int? descriptorRoot,
        IReadOnlyList<VrchatModularMergeArmature> merges, IReadOnlyList<VrchatModularBoneProxy> proxies)
    {
        var hierarchy = new Hierarchy(nodes, identities, descriptorRoot);
        var steps = merges.Select(hierarchy.MergeArmature).ToArray();
        // Freeze all paths before a proxy moves a parent needed to resolve a later proxy.
        var targets = proxies.Select(hierarchy.ResolveProxy).ToArray();
        var moves = new List<Proxy>();
        foreach (var (proxy, source, target) in targets)
            if (hierarchy.Attach(proxy, source, target) is Proxy move)
                moves.Add(move);
        return new(steps, moves);
    }

    private sealed class Hierarchy
    {
        private readonly Node[] _nodes;
        private readonly List<int>[] _children;
        private readonly Dictionary<VrchatBoneTarget, int> _identities;
        private int? _descriptorRoot;

        public Hierarchy(IReadOnlyList<Node> nodes, IReadOnlyDictionary<VrchatBoneTarget, int> identities,
            int? descriptorRoot)
        {
            _nodes = nodes.ToArray();
            _children = nodes.Select(_ => new List<int>()).ToArray();
            for (int i = 1; i < nodes.Count; i++)
                _children[nodes[i].Parent].Add(i);
            _identities = new(identities);
            _descriptorRoot = descriptorRoot;
        }

        public Merge MergeArmature(VrchatModularMergeArmature merge)
        {
            int target = merge.TargetBoneTarget != null ? Resolve(merge.TargetBoneTarget) :
                _descriptorRoot is int root && merge.TargetPath != null ? ResolvePath(root, merge.TargetPath) :
                FindByName(merge.TargetName);
            var mappings = new Dictionary<int, int>();
            if (target < 0)
                return new(mappings, [], $"Merge Armature target missing: {merge.TargetBoneTarget} ({merge.TargetPath})");

            int source = -1;
            IEnumerable<int> candidates = merge.SourceBoneTarget != null
                ? [Resolve(merge.SourceBoneTarget)]
                : Traverse(0).Where(i => MatchesName(i, merge.SourceName) || MatchesName(i, merge.TargetName));
            foreach (int candidate in candidates)
            {
                // Clothing can already be nested under the body. Never consume an ancestor of the target.
                if (candidate < 0 || Contains(candidate, target)) continue;
                var matches = new Dictionary<int, int>();
                CollectMappings(candidate, target, candidate, merge, matches);
                if (merge.SourceBoneTarget != null || matches.Count > mappings.Count)
                {
                    source = candidate;
                    mappings = matches;
                }
            }
            if (source < 0)
                return new(mappings, [], $"Merge Armature source missing: {merge.SourceBoneTarget} ({merge.SourceName})");

            mappings[source] = target;
            foreach (var (identity, node) in _identities)
                if (mappings.TryGetValue(node, out int replacement))
                    _identities[identity] = replacement;

            var edits = new List<Edit>();
            foreach (var (src, dst) in mappings.OrderByDescending(pair => Depth(pair.Key)))
            {
                foreach (int child in _children[src].ToArray())
                {
                    if (mappings.ContainsKey(child)) continue;
                    Move(child, dst);
                    edits.Add(new(child, dst));
                }
                // Children are processed first. Only branches retaining a renderer can remain.
                if (!_nodes[src].HasRenderer && _children[src].Count == 0)
                {
                    _children[_nodes[src].Parent].Remove(src);
                    if (src == _descriptorRoot) _descriptorRoot = -1;
                    edits.Add(new(src, null));
                }
            }
            return new(mappings, edits);
        }

        private void CollectMappings(int source, int target, int sourceRoot, VrchatModularMergeArmature merge,
            Dictionary<int, int> mappings)
        {
            foreach (int child in _children[source])
            {
                string name = StripAffixes(_nodes[child].Name, merge.Prefix, merge.Suffix);
                if (name == null) continue;
                int match = _children[target].FirstOrDefault(i => i != sourceRoot && _nodes[i].Name == name, -1);
                if (match < 0) continue;
                mappings.Add(child, match);
                CollectMappings(child, match, sourceRoot, merge, mappings);
            }
        }

        private static string StripAffixes(string name, string prefix, string suffix)
        {
            name ??= "";
            prefix ??= "";
            suffix ??= "";
            if (name.Length <= prefix.Length + suffix.Length ||
                !name.StartsWith(prefix, StringComparison.Ordinal) ||
                !name.EndsWith(suffix, StringComparison.Ordinal))
                return null;
            return name.Substring(prefix.Length, name.Length - prefix.Length - suffix.Length);
        }

        public (VrchatModularBoneProxy Proxy, int Source, int Target) ResolveProxy(VrchatModularBoneProxy proxy)
        {
            int source = proxy.SourceBoneTarget != null ? Resolve(proxy.SourceBoneTarget) : FindByName(proxy.SourceName);
            int target = proxy.TargetBoneTarget != null ? Resolve(proxy.TargetBoneTarget) :
                proxy.TargetPath != null ? _descriptorRoot ?? 0 : FindByName(proxy.TargetName, source);
            if (target >= 0 && proxy.TargetPath != null)
                target = ResolvePath(target, proxy.TargetPath);
            return (proxy, source, target);
        }

        public Proxy? Attach(VrchatModularBoneProxy proxy, int source, int target)
        {
            if (source <= 0 || target < 0 || Contains(source, target)) return null;
            Move(source, target);
            return new Proxy(source, target, proxy.AttachmentMode is 2 or 4, proxy.AttachmentMode is 2 or 3,
                proxy.MatchScale ? _nodes[source].MetersPerUnit / _nodes[target].MetersPerUnit : null);
        }

        private void Move(int source, int target)
        {
            _children[_nodes[source].Parent].Remove(source);
            _children[target].Add(source);
            _nodes[source] = _nodes[source] with { Parent = target };
        }

        private int Resolve(VrchatBoneTarget identity) => _identities.GetValueOrDefault(identity, -1);

        private int ResolvePath(int root, string path)
        {
            if (root < 0 || path == "$$AVATAR") return root;
            foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                var matches = _children[root].Where(i => _nodes[i].Name == part).Take(2).ToArray();
                if (matches.Length != 1) return -1;
                root = matches[0];
            }
            return root;
        }

        private bool MatchesName(int i, string name) => string.IsNullOrEmpty(name)
            ? _nodes[i].Name == ""
            : _nodes[i].Name?.StartsWith(name, StringComparison.Ordinal) == true;

        private int FindByName(string name, int except = -1) => string.IsNullOrEmpty(name) ? -1 :
            Traverse(0).FirstOrDefault(i => i != except && _nodes[i].Name == name, -1);

        private IEnumerable<int> Traverse(int root)
        {
            yield return root;
            foreach (int child in _children[root])
                foreach (int node in Traverse(child))
                    yield return node;
        }

        private bool Contains(int ancestor, int node)
        {
            for (; node >= 0; node = _nodes[node].Parent)
                if (node == ancestor) return true;
            return false;
        }

        private int Depth(int node)
        {
            int depth = 0;
            for (; node != 0; node = _nodes[node].Parent) depth++;
            return depth;
        }
    }
}
