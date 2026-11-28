using System.Runtime.InteropServices;

namespace VrmToResonitePackage.Unity;

internal sealed record UnitySkinWeights(float Minimum, int Maximum)
{
    public static readonly UnitySkinWeights Standard = new(.001f, 4);
}

internal static partial class UnityFbxMorphSeams
{
    private sealed class SkinCluster
    {
        public int[] Indices;
        public double[] Weights;
        public Action<double[]> Write;
    }

    private static bool FilterBinaryWeights(List<Node> objects, List<Node> connections, UnitySkinWeights settings)
    {
        var clusters = new Dictionary<long, SkinCluster>();
        var skins = new HashSet<long>();
        foreach (var node in objects.Where(n => n.Name == "Deformer"))
        {
            if (node.Values is not [long or int, _, string kind, ..]) continue;
            long id = Convert.ToInt64(node.Values[0]);
            if (kind == "Skin") skins.Add(id);
            if (kind != "Cluster") continue;
            var field = node.Children.FirstOrDefault(c => c.Name == "Weights");
            if (field == null) continue; // An unused palette entry may have no weights.
            bool singlePrecision = field.Properties.FirstOrDefault() == (byte)'f';
            var weights = singlePrecision
                ? MemoryMarshal.Cast<byte, float>(ReadArrayBytes(field)).ToArray().Select(w => (double)w).ToArray()
                : Array<double>(node, "Weights");
            clusters.Add(id, new SkinCluster
            {
                Indices = Array<int>(node, "Indexes"), Weights = weights,
                Write = values =>
                {
                    if (singlePrecision) StoreArray(field, MemoryMarshal.AsBytes(values.Select(w => (float)w).ToArray().AsSpan()));
                    else StoreArray(field, MemoryMarshal.AsBytes(values.AsSpan()));
                }
            });
        }
        var links = connections.Where(n => n.Name == "C" && n.Values is ["OO", long or int, long or int, ..])
            .Select(n => (Convert.ToInt64(n.Values[1]), Convert.ToInt64(n.Values[2])));
        return FilterSkinWeights(settings, clusters, skins, links);
    }

    // FBX cluster indices address control points, before material splits, vertex welding
    // or normalization. Keep the clusters themselves so prefab bone indices remain stable.
    private static bool FilterSkinWeights(UnitySkinWeights settings, Dictionary<long, SkinCluster> clusters,
        HashSet<long> skins, IEnumerable<(long Child, long Parent)> links)
    {
        var changed = new HashSet<SkinCluster>();
        foreach (var skin in links.Where(p => skins.Contains(p.Parent) && clusters.ContainsKey(p.Child))
                     .Distinct().GroupBy(p => p.Parent))
        {
            var vertices = new Dictionary<int, List<(SkinCluster Cluster, int Index)>>();
            foreach (var link in skin)
            {
                var cluster = clusters[link.Child];
                if (cluster.Indices == null && cluster.Weights is null or { Length: 0 }) continue;
                if (cluster.Indices == null || cluster.Weights?.Length != cluster.Indices.Length)
                    throw new InvalidDataException("FBX skin cluster has inconsistent index and weight arrays.");
                for (int i = 0; i < cluster.Weights.Length; i++)
                {
                    if (cluster.Weights[i] <= 0) continue;
                    int vertex = cluster.Indices[i];
                    if (!vertices.TryGetValue(vertex, out var list)) vertices.Add(vertex, list = new());
                    list.Add((cluster, i));
                }
            }
            foreach (var entries in vertices.Values)
            {
                if (entries.Count <= settings.Maximum && entries.All(e => (float)e.Cluster.Weights[e.Index] >= settings.Minimum))
                    continue;
                // Stable ties follow the cluster connection order. Unity keeps the strongest
                // influence even when every positive weight is below its minimum.
                var ranked = entries.OrderByDescending(e => (float)e.Cluster.Weights[e.Index]).ToArray();
                int keep = 1;
                while (keep < ranked.Length && keep < settings.Maximum &&
                       (float)ranked[keep].Cluster.Weights[ranked[keep].Index] >= settings.Minimum) keep++;
                double sum = ranked.Take(keep).Sum(e => e.Cluster.Weights[e.Index]);
                for (int i = 0; i < ranked.Length; i++)
                {
                    var (cluster, index) = ranked[i];
                    double value = i < keep ? cluster.Weights[index] / sum : 0;
                    if (cluster.Weights[index] == value) continue;
                    cluster.Weights[index] = value;
                    changed.Add(cluster);
                }
            }
        }
        foreach (var cluster in changed) cluster.Write(cluster.Weights);
        return changed.Count > 0;
    }
}
