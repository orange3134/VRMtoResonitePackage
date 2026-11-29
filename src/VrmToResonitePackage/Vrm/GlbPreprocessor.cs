using Elements.Core;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace VrmToResonitePackage.Vrm;

/// <summary>
/// Rewrites the GLB JSON chunk before handing the file to Resonite's importer.
///
/// Older UniVRM exporters (e.g. UniGLTF-1.28 / AliciaSolid) store morph target names
/// only as primitives[].extras.targetNames, which Assimp does not read — every
/// blendshape comes out unnamed. FrooxEngine's duplicate-name guard treats empty
/// names as "not present" (MeshX.HasBlendShape returns false for empty strings),
/// so the second unnamed blendshape crashes the import with
/// "BlendShape with given key already exists".
///
/// This preprocessor guarantees every mesh with morph targets has unique, non-empty
/// mesh.extras.targetNames (taken from primitive extras when available, generated
/// otherwise).
/// </summary>
internal static class GlbPreprocessor
{
    private const uint GlbMagic = 0x46546C67;   // "glTF"
    private const uint JsonChunkType = 0x4E4F534A; // "JSON"
    private const uint BinChunkType = 0x004E4942; // "BIN\0"

    /// <summary>
    /// Copies the VRM to <paramref name="targetPath"/> as an import-ready GLB.
    /// Returns true when a Y180 orientation bake was applied (VRM0 only), which the caller
    /// records on the <see cref="VrmModel"/> so collider offsets are converted correctly.
    /// <paramref name="mirroredX"/> is set when a proper-handed VRM1 (Blender add-on style)
    /// was X-mirrored to match the UniVRM/VRoid ReverseX convention.
    /// </summary>
    public static bool CreateImportableGlb(string sourcePath, string targetPath, out bool mirroredX,
        IReadOnlyDictionary<int, string> nodeMarkers = null, IReadOnlyDictionary<int, string> skinImportAliases = null)
    {
        mirroredX = false;
        byte[] data = File.ReadAllBytes(sourcePath);
        if (data.Length < 12 || BitConverter.ToUInt32(data, 0) != GlbMagic)
        {
            throw new InvalidDataException("GLBファイルではありません（マジックナンバー不一致）。");
        }
        uint containerVersion = BitConverter.ToUInt32(data, 4);

        // Decode the chunk list.
        var chunks = new List<(uint type, int offset, int length)>();
        int position = 12;
        while (position + 8 <= data.Length)
        {
            int length = checked((int)BitConverter.ToUInt32(data, position));
            uint type = BitConverter.ToUInt32(data, position + 4);
            chunks.Add((type, position + 8, length));
            position += 8 + length;
        }

        int jsonIndex = chunks.FindIndex(c => c.type == JsonChunkType);
        if (jsonIndex < 0)
        {
            throw new InvalidDataException("GLBのJSONチャンクが見つかりません。");
        }
        (uint _, int jsonOffset, int jsonLength) = chunks[jsonIndex];

        int binIndex = chunks.FindIndex(c => c.type == BinChunkType);
        int binOffset = binIndex >= 0 ? chunks[binIndex].offset : -1;
        int binLength = binIndex >= 0 ? chunks[binIndex].length : 0;

        JsonNode root = JsonNode.Parse(new ReadOnlySpan<byte>(data, jsonOffset, jsonLength));
        bool changed = false;
        bool baked = false;
        using var appendedBin = new MemoryStream();
        if (root != null)
        {
            if (skinImportAliases is { Count: > 0 })
            {
                foreach (var (node, alias) in skinImportAliases) root["nodes"][node]["name"] = alias;
                changed = true;
            }
            // The importer returns slots without glTF indices. Mark the owner with a
            // temporary leaf so duplicate or absent node names do not lose identity.
            if (nodeMarkers is { Count: > 0 })
            {
                var nodes = root["nodes"].AsArray();
                foreach (var (index, marker) in nodeMarkers)
                {
                    var children = nodes[index]["children"] ??= new JsonArray();
                    children.AsArray().Add(nodes.Count);
                    nodes.Add(new JsonObject { ["name"] = marker });
                }
                changed = true;
            }
            changed |= FixTextureTransforms(root);
            changed |= FixTargetNames(root);
            changed |= FixMorphTargetAttributes(root);
            // VRM0 imports facing -Z, which forces VRIK to spin CenteredRoot 180°. Baking a
            // Y180 (origin-centered) into the glTF makes the imported model face +Z with a
            // zero CenteredRoot rotation. Combined with the importer's X mirror and UniVRM's
            // ReverseZ export this collapses to identity, so engine space becomes Unity space.
            baked = BakeVrm0Y180(root, data, binOffset, binLength);
            changed |= baked;
            // A proper-handed VRM1 (Blender add-on: anatomical left at -X, no UniVRM ReverseX)
            // ends up mirror-flipped by the importer's X mirror; VRIK then spins it 180° so the
            // body/head face backwards. Pre-mirror it across X so it matches the UniVRM/VRoid
            // convention the importer expects, collapsing the round trip to identity.
            mirroredX = MirrorXForProperHandedVrm1(root, data, binOffset, binLength, appendedBin);
            changed |= mirroredX;
            // Stop JoinIdenticalVertices from collapsing morph-bearing vertices. Needs a BIN
            // chunk (GLB-embedded geometry) to append the guard channel's data to.
            if (binIndex >= 0)
            {
                AddMorphVertexGuardChannel(root, binLength, appendedBin);
                if (appendedBin.Length > 0)
                {
                    root["buffers"][0]["byteLength"] = checked(binLength + (int)appendedBin.Length);
                    changed = true;
                }
            }
        }
        if (!changed)
        {
            File.Copy(sourcePath, targetPath, overwrite: true);
            return false;
        }

        // Re-encode the JSON chunk, padded with spaces to 4-byte alignment per spec.
        byte[] jsonBytes = Encoding.UTF8.GetBytes(root.ToJsonString());
        int paddedJsonLength = (jsonBytes.Length + 3) & ~3;

        using var stream = new FileStream(targetPath, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(stream);
        long totalLength = 12 + 8 + paddedJsonLength;
        for (int i = 0; i < chunks.Count; i++)
        {
            if (i != jsonIndex)
            {
                totalLength += 8 + chunks[i].length;
                // New index and vertex data are aligned to the GLB chunk boundary.
                if (i == binIndex)
                {
                    totalLength += appendedBin.Length;
                }
            }
        }
        writer.Write(GlbMagic);
        writer.Write(containerVersion);
        writer.Write(checked((uint)totalLength));

        writer.Write((uint)paddedJsonLength);
        writer.Write(JsonChunkType);
        writer.Write(jsonBytes);
        for (int i = jsonBytes.Length; i < paddedJsonLength; i++)
        {
            writer.Write((byte)0x20);
        }

        for (int i = 0; i < chunks.Count; i++)
        {
            (uint type, int offset, int length) = chunks[i];
            if (type == JsonChunkType)
            {
                continue;
            }
            if (i == binIndex && appendedBin.Length > 0)
            {
                writer.Write((uint)(length + appendedBin.Length));
                writer.Write(type);
                writer.Write(data, offset, length);
                appendedBin.WriteTo(stream);
            }
            else
            {
                writer.Write((uint)length);
                writer.Write(type);
                writer.Write(data, offset, length);
            }
        }
        return baked;
    }

    /// <summary>
    /// Repairs non-conforming KHR_texture_transform values emitted by some VRM exporters.
    /// The glTF extension requires offset and scale to be two-element arrays, but exporters
    /// in the wild sometimes serialize vector objects instead. Assimp rejects the entire
    /// material (and therefore the model) when it encounters one of those values.
    /// </summary>
    private static bool FixTextureTransforms(JsonNode node)
    {
        bool changed = false;
        if (node is JsonObject obj)
        {
            if (obj["KHR_texture_transform"] is JsonObject transform)
            {
                changed |= FixTextureTransformVector(transform, "offset");
                changed |= FixTextureTransformVector(transform, "scale");

                if (transform["rotation"] is JsonNode rotation && !IsNumber(rotation))
                {
                    transform.Remove("rotation");
                    changed = true;
                }
                if (transform["texCoord"] is JsonNode texCoord && !IsInteger(texCoord))
                {
                    transform.Remove("texCoord");
                    changed = true;
                }
            }

            // Snapshot the children because normalization above can replace/remove properties.
            foreach (JsonNode child in obj.Select(property => property.Value).Where(value => value != null).ToArray())
            {
                changed |= FixTextureTransforms(child);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (JsonNode child in array.Where(value => value != null).ToArray())
            {
                changed |= FixTextureTransforms(child);
            }
        }
        return changed;
    }

    private static bool FixTextureTransformVector(JsonObject transform, string propertyName)
    {
        if (transform[propertyName] is not JsonNode value)
        {
            return false;
        }

        if (value is JsonArray array && array.Count == 2 &&
            array[0] is JsonNode x && IsNumber(x) &&
            array[1] is JsonNode y && IsNumber(y))
        {
            return false;
        }

        if (value is JsonObject vector &&
            TryGetVectorComponent(vector, "x", out double objectX) &&
            TryGetVectorComponent(vector, "y", out double objectY))
        {
            transform[propertyName] = new JsonArray(objectX, objectY);
        }
        else
        {
            // Both fields have identity defaults in KHR_texture_transform, so omitting a value
            // that cannot be recovered is preferable to making the whole model unimportable.
            transform.Remove(propertyName);
        }
        return true;
    }

    private static bool TryGetVectorComponent(JsonObject vector, string name, out double result)
    {
        JsonNode component = vector.FirstOrDefault(property =>
            string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
        return TryGetNumber(component, out result);
    }

    private static bool IsNumber(JsonNode node) => TryGetNumber(node, out _);

    private static bool IsInteger(JsonNode node)
    {
        return node is JsonValue value &&
            (value.TryGetValue<int>(out _) || value.TryGetValue<long>(out _));
    }

    private static bool TryGetNumber(JsonNode node, out double result)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue<double>(out result))
            {
                return double.IsFinite(result);
            }
            if (value.TryGetValue<float>(out float single))
            {
                result = single;
                return float.IsFinite(single);
            }
            if (value.TryGetValue<long>(out long integer))
            {
                result = integer;
                return true;
            }
        }
        result = default;
        return false;
    }

    /// <summary>
    /// Assimp's JoinIdenticalVertices post-process step (which Resonite's importer always runs)
    /// merges any two vertices that are byte-identical across every attribute it compares —
    /// position, normal, tangent, all UV channels, all colour channels and bone weights — but
    /// it ignores morph target (blendshape) deltas entirely. VRM face meshes routinely contain
    /// vertices that are coincident in the rest pose (e.g. teeth/tongue collapsed to a point,
    /// "deployed" only by a blendshape) yet carry different morph deltas. The merge collapses
    /// them and keeps only one delta, so those vertices no longer move when the blendshape is
    /// driven — the exact symptom that does not occur in UniVRM, whose importer never joins.
    ///
    /// We defeat the merge from the data side: every primitive of a morph-bearing mesh gets an
    /// extra TEXCOORD channel whose value is unique per vertex. Two vertices that differ in any
    /// UV channel are never candidates to join, so morph-distinct vertices survive intact. The
    /// channel is unused by the imported (toon) materials, so it has no visual effect, and the
    /// data is shared per POSITION accessor to keep the appended buffer small.
    /// </summary>
    private static void AddMorphVertexGuardChannel(JsonNode root, int binLength, MemoryStream appended)
    {
        if (root["meshes"] is not JsonArray meshes ||
            root["accessors"] is not JsonArray accessors ||
            root["bufferViews"] is not JsonArray bufferViews)
        {
            return;
        }

        // One guard accessor per POSITION accessor, reused by every primitive that shares it.
        var guardForPosition = new Dictionary<int, int>();
        foreach (JsonNode meshNode in meshes)
        {
            if (meshNode is not JsonObject mesh ||
                mesh["primitives"] is not JsonArray primitives ||
                primitives.Count == 0)
            {
                continue;
            }
            bool hasMorphTargets = primitives[0] is JsonObject first &&
                first["targets"] is JsonArray firstTargets && firstTargets.Count > 0;
            if (!hasMorphTargets)
            {
                continue;
            }
            foreach (JsonNode primitiveNode in primitives)
            {
                if (primitiveNode is not JsonObject primitive ||
                    primitive["attributes"] is not JsonObject attributes ||
                    attributes["POSITION"] is not JsonValue positionRef)
                {
                    continue;
                }
                int positionAccessor = positionRef.GetValue<int>();
                if (!guardForPosition.TryGetValue(positionAccessor, out int guardAccessor))
                {
                    int count = (accessors[positionAccessor] as JsonObject)?["count"]?.GetValue<int>() ?? 0;
                    if (count <= 0)
                    {
                        continue;
                    }
                    // VEC2 float, u = vertex index (distinct, integer-spaced — beats any join
                    // epsilon), v = 0. byteOffset is the BIN chunk's current 4-aligned length.
                    int byteOffset = checked(binLength + (int)appended.Length);
                    var bytes = new byte[count * 8];
                    for (int v = 0; v < count; v++)
                    {
                        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(v * 8), v);
                    }
                    appended.Write(bytes);
                    bufferViews.Add(new JsonObject
                    {
                        ["buffer"] = 0,
                        ["byteOffset"] = byteOffset,
                        ["byteLength"] = count * 8,
                        ["target"] = 34962, // ARRAY_BUFFER
                    });
                    accessors.Add(new JsonObject
                    {
                        ["bufferView"] = bufferViews.Count - 1,
                        ["componentType"] = 5126, // FLOAT
                        ["count"] = count,
                        ["type"] = "VEC2",
                    });
                    guardAccessor = accessors.Count - 1;
                    guardForPosition[positionAccessor] = guardAccessor;
                }
                int channel = 0;
                while (attributes[$"TEXCOORD_{channel}"] != null)
                {
                    channel++;
                }
                attributes[$"TEXCOORD_{channel}"] = guardAccessor;
            }
        }
    }

    /// <summary>Returns true when the JSON was modified.</summary>
    private static bool FixTargetNames(JsonNode root)
    {
        if (root["meshes"] is not JsonArray meshes)
        {
            return false;
        }
        bool changed = false;
        foreach (JsonObject mesh in meshes.OfType<JsonObject>())
        {
            var names = VrmParser.GetMeshTargetNames(mesh);
            var existing = (mesh["extras"] as JsonObject)?["targetNames"] as JsonArray;
            if (names.SequenceEqual(existing?.Select(n => n?.GetValue<string>()) ?? []))
            {
                continue;
            }

            if (mesh["extras"] is not JsonObject extras)
            {
                extras = new JsonObject();
                mesh["extras"] = extras;
            }
            var array = new JsonArray();
            foreach (string name in names)
            {
                array.Add(JsonValue.Create(name));
            }
            extras["targetNames"] = array;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// FrooxEngine merges all primitives of a node into one mesh and assumes morph
    /// target attributes are uniform across primitives: it takes HasNormals from the
    /// first primitive's target and then indexes the other primitives' normal lists,
    /// crashing when a primitive lacks NORMAL on that target. Combined/merged VRMs
    /// (e.g. face-tracking bodies) frequently mix per-target NORMAL presence, so this
    /// strips NORMAL/TANGENT from targets where the primitives disagree.
    /// It also trims target counts to the minimum across primitives for the same
    /// reason (the merge loop iterates the first primitive's count).
    /// </summary>
    private static bool FixMorphTargetAttributes(JsonNode root)
    {
        if (root["meshes"] is not JsonArray meshes)
        {
            return false;
        }
        bool changed = false;
        foreach (JsonNode meshNode in meshes)
        {
            if (meshNode is not JsonObject mesh ||
                mesh["primitives"] is not JsonArray primitives ||
                primitives.Count < 2)
            {
                continue;
            }
            var targetArrays = new List<JsonArray>();
            foreach (JsonNode primitive in primitives)
            {
                if (primitive is JsonObject primitiveObject &&
                    primitiveObject["targets"] is JsonArray targets)
                {
                    targetArrays.Add(targets);
                }
                else
                {
                    targetArrays.Add(null);
                }
            }
            if (targetArrays.All(t => t == null || t.Count == 0))
            {
                continue;
            }

            // Uniform target count across primitives (glTF requires it, tools violate it).
            int minCount = targetArrays.Min(t => t?.Count ?? 0);
            foreach (JsonArray targets in targetArrays)
            {
                if (targets == null)
                {
                    continue;
                }
                while (targets.Count > minCount)
                {
                    targets.RemoveAt(targets.Count - 1);
                    changed = true;
                }
            }

            // Per-target attribute consistency.
            foreach (string attribute in new[] { "NORMAL", "TANGENT" })
            {
                for (int k = 0; k < minCount; k++)
                {
                    bool all = true;
                    bool any = false;
                    foreach (JsonArray targets in targetArrays)
                    {
                        bool has = targets?[k] is JsonObject target && target[attribute] != null;
                        all &= has;
                        any |= has;
                    }
                    if (!any || all)
                    {
                        continue;
                    }
                    foreach (JsonArray targets in targetArrays)
                    {
                        if (targets?[k] is JsonObject target && target[attribute] != null)
                        {
                            target.Remove(attribute);
                            changed = true;
                        }
                    }
                }
            }
        }
        return changed;
    }

    /// <summary>
    /// Bakes a Y180 rotation R = diag(-1, 1, -1) (origin-centered) into a VRM0 glTF so the
    /// imported model faces +Z. Only safe — and only applied — when the file is a normalized,
    /// rotation-free VRM0; otherwise logs a warning and skips.
    ///
    /// Math: in a hierarchy with no node rotations, every joint's world transform is just its
    /// world translation T(p). Applying R to every node translation moves jointWorld to R·p,
    /// and left-multiplying each inverse bind matrix by R (IBM' = R·IBM) makes the skinned
    /// vertex world coordinates exactly R·(original world coordinate). Vertex, normal and morph
    /// data need no change. Returns true when the bake was applied.
    /// </summary>
    private static bool BakeVrm0Y180(JsonNode root, byte[] data, int binOffset, int binLength)
    {
        if (root["extensions"] is not JsonObject extensions || extensions["VRM"] == null)
        {
            return false; // Not VRM0 — bake is VRM0-specific.
        }

        if (!CanBakeVrm0(root, out string reason))
        {
            UniLog.Warning($"VRM0の向き正規化をスキップしました（{reason}）。");
            return false;
        }

        // 1) Mirror translations: [x, y, z] -> [-x, y, -z].
        if (root["nodes"] is JsonArray nodes)
        {
            foreach (JsonNode nodeNode in nodes)
            {
                if (nodeNode is JsonObject node && node["translation"] is JsonArray t && t.Count == 3)
                {
                    t[0] = JsonValue.Create(-t[0].GetValue<float>());
                    t[2] = JsonValue.Create(-t[2].GetValue<float>());
                }
            }
        }

        // 2) Left-multiply each skin's inverseBindMatrices by R. glTF mat4 is column-major,
        //    so R = diag(-1,1,-1) negates rows 0 and 2 = column-major indices 0,4,8,12 and
        //    2,6,10,14. Edit the float群 in place in the binary chunk.
        MirrorInverseBindMatrices(root, data, binOffset, [0, 2, 4, 6, 8, 10, 12, 14]);

        UniLog.Log("VRM0の向きを+Zに正規化しました（CenteredRoot回転0）。");
        return true;
    }

    /// <summary>
    /// Verifies the strict preconditions under which the Y180 bake's "rotation-free hierarchy"
    /// math holds. Sets <paramref name="reason"/> to a Japanese explanation when it does not.
    /// </summary>
    private static bool CanBakeVrm0(JsonNode root, out string reason)
    {
        // Animations would be baked against the old orientation.
        if (root["animations"] is JsonArray animations && animations.Count > 0)
        {
            reason = "アニメーションを含むため";
            return false;
        }

        if (root["nodes"] is JsonArray nodes)
        {
            foreach (JsonNode nodeNode in nodes)
            {
                if (nodeNode is not JsonObject node)
                {
                    continue;
                }
                // A node matrix would not compose cleanly with our translation/IBM edit.
                if (node["matrix"] != null)
                {
                    reason = "ノードにmatrixが指定されているため";
                    return false;
                }
                // The math assumes every node rotation is identity.
                if (node["rotation"] is JsonArray rotation && rotation.Count == 4)
                {
                    if (MathX.Abs(rotation[0].GetValue<float>()) >= 1e-4f ||
                        MathX.Abs(rotation[1].GetValue<float>()) >= 1e-4f ||
                        MathX.Abs(rotation[2].GetValue<float>()) >= 1e-4f)
                    {
                        reason = "ノードに非ゼロ回転があるため";
                        return false;
                    }
                }
                // A mesh node without a skin has un-rotated vertices; the bake would not turn them.
                if (node["mesh"] != null && node["skin"] == null)
                {
                    reason = "スキンを持たないメッシュノードがあるため";
                    return false;
                }
            }
        }

        // Every skin's IBM accessor must be a plain float MAT4 (no sparse) so the in-place
        // binary edit applies cleanly.
        JsonArray accessors = root["accessors"] as JsonArray;
        if (root["skins"] is JsonArray skins)
        {
            foreach (JsonNode skinNode in skins)
            {
                if (skinNode is not JsonObject skin)
                {
                    continue;
                }
                if (skin["inverseBindMatrices"] is not JsonValue ibmRef)
                {
                    reason = "skinにinverseBindMatricesが無いため";
                    return false;
                }
                int accessorIndex = ibmRef.GetValue<int>();
                if (accessors?[accessorIndex] is not JsonObject accessor)
                {
                    reason = "inverseBindMatricesのaccessorが見つからないため";
                    return false;
                }
                int componentType = accessor["componentType"]?.GetValue<int>() ?? 0;
                string type = accessor["type"]?.GetValue<string>();
                if (componentType != 5126 || type != "MAT4" || accessor["sparse"] != null)
                {
                    reason = "inverseBindMatricesがfloat MAT4(非sparse)でないため";
                    return false;
                }
                // A byteStride other than the tight 64-byte mat4 size would break the in-place
                // packing assumption (the spec allows interleaving, though MAT4 IBMs never do).
                int bufferViewIndex = accessor["bufferView"]?.GetValue<int>() ?? -1;
                JsonObject bufferView = bufferViewIndex >= 0
                    ? (root["bufferViews"] as JsonArray)?[bufferViewIndex] as JsonObject : null;
                int byteStride = bufferView?["byteStride"]?.GetValue<int>() ?? 0;
                if (byteStride != 0 && byteStride != 64)
                {
                    reason = "inverseBindMatricesにbyteStrideが指定されているため";
                    return false;
                }
            }
        }

        reason = null;
        return true;
    }

    /// <summary>
    /// Mirrors a "proper-handed" VRM1 across the X axis (P = diag(-1, 1, 1)) so it matches the
    /// ReverseX encoding UniVRM/VRoid produce and Resonite's importer assumes.
    ///
    /// Background: the importer always mirrors the imported scene by scale(-1, 1, 1) (glTF RH ->
    /// engine LH). UniVRM exports VRM1 already X-mirrored (ReverseX, anatomical left at +X), so
    /// the importer's mirror undoes it and the avatar comes out correct. The Blender VRM add-on
    /// instead exports a "proper" glTF (anatomical left at -X), so the importer's mirror leaves it
    /// mirror-flipped; VRIK's CreateCenteredRoot then measures the body forward from the feet,
    /// finds it pointing backwards and injects a 180° Y rotation, which combined with the X mirror
    /// reads as a Z mirror: body and head face backwards while left/right is preserved.
    ///
    /// Applying the mirror here makes (our mirror) ∘ (importer mirror) collapse to identity, so the
    /// avatar imports faithfully and faces forward. The mirror is a full reflection done without any
    /// negative scale: node locals are conjugated by P (translation.x negated, quaternion
    /// (x,y,z,w) -> (x,-y,-z,w), scale unchanged), inverse bind matrices are conjugated (P·IBM·P),
    /// and every POSITION/NORMAL/TANGENT value (base mesh and morph deltas) has its X negated. The
    /// triangle winding is reversed so the reflected surface keeps its front faces.
    ///
    /// Returns true when the mirror was applied.
    /// </summary>
    private static bool MirrorXForProperHandedVrm1(JsonNode root, byte[] data, int binOffset, int binLength, MemoryStream appended)
    {
        if (binOffset < 0)
        {
            return false; // Need embedded geometry to flip vertex/IBM data.
        }
        if (root["extensions"] is not JsonObject extensions ||
            extensions["VRMC_vrm"] is not JsonObject vrm1)
        {
            return false; // VRM1-specific (VRM0 has its own Y180 bake path).
        }
        if (!IsProperHandedVrm1(root, vrm1))
        {
            return false; // VRoid/UniVRM ReverseX convention — the importer already handles it.
        }

        // 1) Conjugate every node's local transform by P = diag(-1, 1, 1).
        if (root["nodes"] is JsonArray nodes)
        {
            foreach (JsonNode nodeNode in nodes)
            {
                if (nodeNode is not JsonObject node)
                {
                    continue;
                }
                if (node["translation"] is JsonArray t && t.Count == 3)
                {
                    t[0] = JsonValue.Create(-t[0].GetValue<float>());
                }
                if (node["rotation"] is JsonArray r && r.Count == 4)
                {
                    r[1] = JsonValue.Create(-r[1].GetValue<float>());
                    r[2] = JsonValue.Create(-r[2].GetValue<float>());
                }
                // A baked node matrix (rare in VRM) gets the same P·M·P conjugation.
                if (node["matrix"] is JsonArray m && m.Count == 16)
                {
                    NegateMatrixConjugationX(m);
                }
            }
        }

        // 2) Negate X of every POSITION / NORMAL / TANGENT value (base attributes + morph targets),
        //    and reverse the winding of every triangle list. The X negation is a reflection, which
        //    flips triangle winding; reversing the indices keeps the glTF a valid, normals-consistent
        //    CCW mesh so Resonite imports it the same way it does a UniVRM file (not inside out).
        //    (The VRM0 Y180 bake is a proper rotation and so deliberately leaves winding alone.)
        MirrorVertexAttributes(root, data, binOffset, binLength, appended);
        GlbTriangleWinding.Reverse(root, data.AsSpan(binOffset, binLength), appended);

        // 3) Conjugate every skin's inverse bind matrices: IBM' = P·IBM·P.
        MirrorInverseBindMatrices(root, data, binOffset, XConjugationIndices);

        UniLog.Log("VRM1の手系をX鏡映でUniVRM規約に正規化しました（前後反転を解消）。");
        return true;
    }

    /// <summary>
    /// A VRM1 is "proper-handed" when its skeleton's anatomical left side sits at -X (the natural,
    /// non-mirrored orientation the Blender add-on exports). UniVRM/VRoid instead mirror-encode the
    /// model (ReverseX), placing the left side at +X. The legs are the reliable signal — arm chains
    /// are occasionally authored with unusual rest rotations.
    /// </summary>
    private static bool IsProperHandedVrm1(JsonNode root, JsonObject vrm1)
    {
        if (vrm1["humanoid"] is not JsonObject humanoid ||
            humanoid["humanBones"] is not JsonObject humanBones ||
            root["nodes"] is not JsonArray nodes)
        {
            return false;
        }
        int[] parents = BuildParentMap(nodes);
        foreach (var (leftRole, rightRole) in new[] { ("leftUpperLeg", "rightUpperLeg"), ("leftFoot", "rightFoot") })
        {
            int left = BoneNode(humanBones, leftRole), right = BoneNode(humanBones, rightRole);
            if (left < 0 || left >= nodes.Count || right < 0 || right >= nodes.Count) continue;
            float leftX = GlobalNodeX(nodes, parents, left), rightX = GlobalNodeX(nodes, parents, right);
            if (leftX != rightX) return rightX > leftX;
        }
        return false;
    }

    private static int BoneNode(JsonObject humanBones, string name)
    {
        return humanBones[name] is JsonObject bone && bone["node"] is JsonValue node
            ? node.GetValue<int>()
            : -1;
    }

    private static int[] BuildParentMap(JsonArray nodes)
    {
        var parents = new int[nodes.Count];
        Array.Fill(parents, -1);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is JsonObject node && node["children"] is JsonArray children)
            {
                foreach (JsonNode child in children)
                {
                    int c = child.GetValue<int>();
                    if (c >= 0 && c < parents.Length)
                    {
                        parents[c] = i;
                    }
                }
            }
        }
        return parents;
    }

    /// <summary>Transform the bone origin into scene space through each glTF local matrix or TRS.</summary>
    private static float GlobalNodeX(JsonArray nodes, int[] parents, int index)
    {
        float3 position = float3.Zero;
        int depth = 0;
        for (int i = index; i >= 0; i = parents[i])
        {
            if (++depth > nodes.Count) throw new InvalidDataException("Cyclic VRM node hierarchy.");
            var node = nodes[i];
            if (node["matrix"] is JsonArray m)
            {
                float3 Column(int start) => new(m[start].GetValue<float>(), m[start + 1].GetValue<float>(), m[start + 2].GetValue<float>());
                position = Column(0) * position.x + Column(4) * position.y + Column(8) * position.z + Column(12);
            }
            else
            {
                float3 scale = ReadFloat3(node["scale"], float3.One);
                position = ReadQuaternion(node["rotation"]) * (scale * position) + ReadFloat3(node["translation"], float3.Zero);
            }
        }
        return position.x;
    }

    private static float3 ReadFloat3(JsonNode node, float3 fallback)
    {
        return node is JsonArray a && a.Count == 3
            ? new float3(a[0].GetValue<float>(), a[1].GetValue<float>(), a[2].GetValue<float>())
            : fallback;
    }

    private static floatQ ReadQuaternion(JsonNode node)
    {
        return node is JsonArray a && a.Count == 4
            ? new floatQ(a[0].GetValue<float>(), a[1].GetValue<float>(), a[2].GetValue<float>(), a[3].GetValue<float>())
            : floatQ.Identity;
    }

    private static void MirrorVertexAttributes(JsonNode root, byte[] data, int binOffset, int binLength, MemoryStream appended)
    {
        if (root["meshes"] is not JsonArray meshes || root["accessors"] is not JsonArray accessors) return;
        var views = (root["bufferViews"] ??= new JsonArray()).AsArray();
        var mirrored = new Dictionary<int, int>();
        var streams = new Dictionary<(int Start, int Stride, int Count, int Width), int>();
        foreach (var primitives in meshes.Select(mesh => mesh?["primitives"]).OfType<JsonArray>())
        foreach (var primitive in primitives.OfType<JsonObject>())
        {
            MirrorAttributes(primitive["attributes"] as JsonObject);
            if (primitive["targets"] is JsonArray targets)
                foreach (var target in targets.OfType<JsonObject>()) MirrorAttributes(target);
        }

        void MirrorAttributes(JsonObject attributes)
        {
            if (attributes == null) return;
            foreach (string semantic in new[] { "POSITION", "NORMAL", "TANGENT" })
            {
                if (attributes[semantic] is not JsonValue reference) continue;
                int index = reference.GetValue<int>();
                if (!mirrored.TryGetValue(index, out int replacement))
                {
                    var source = accessors[index];
                    if (source["componentType"]?.GetValue<int>() != 5126) continue;
                    int width = source["type"]?.GetValue<string>() switch { "VEC3" => 12, "VEC4" => 16, _ => 0 };
                    if (width == 0) continue;
                    // A color or another unreflected attribute may use this very accessor.
                    var accessor = source.DeepClone();
                    CopyValues(accessor, accessor["count"].GetValue<int>(), width, sparse: false);
                    if (accessor["sparse"] is JsonObject sparse)
                        CopyValues(sparse["values"], sparse["count"].GetValue<int>(), width, sparse: true);
                    if (accessor["min"] is JsonArray min && accessor["max"] is JsonArray max)
                    {
                        MirrorBounds(0);
                        if (width == 16) MirrorBounds(3);
                        void MirrorBounds(int axis)
                        {
                            float lower = min[axis].GetValue<float>();
                            min[axis] = -max[axis].GetValue<float>();
                            max[axis] = -lower;
                        }
                    }
                    else
                    {
                        // Optional one-sided bounds cannot describe the reflected extrema.
                        accessor.AsObject().Remove("min");
                        accessor.AsObject().Remove("max");
                    }
                    replacement = accessors.Count;
                    accessors.Add(accessor);
                    mirrored.Add(index, replacement);
                }
                attributes[semantic] = replacement;
            }
        }

        void CopyValues(JsonNode storage, int count, int width, bool sparse)
        {
            if (storage["bufferView"] == null) return; // Implicit zero base.
            var view = views[storage["bufferView"].GetValue<int>()];
            if (view["buffer"].GetValue<int>() != 0)
                throw new InvalidDataException("VRM vertex attributes must be in the embedded GLB buffer.");
            int viewStart = view["byteOffset"]?.GetValue<int>() ?? 0;
            int offset = storage["byteOffset"]?.GetValue<int>() ?? 0;
            int stride = sparse ? width : view["byteStride"]?.GetValue<int>() ?? width;
            var key = (checked(viewStart + offset), stride, count, width);
            int length = checked(count * width);
            var source = data.AsSpan(binOffset, binLength).Slice(viewStart, view["byteLength"].GetValue<int>())
                .Slice(offset, checked((count - 1) * stride + width));
            if (!streams.TryGetValue(key, out int start))
            {
                start = checked((int)appended.Length);
                appended.SetLength(checked(start + length));
                var buffer = appended.GetBuffer();
                var destination = buffer.AsSpan(start, length);
                if (stride == width) source.CopyTo(destination);
                for (int i = 0; i < count; i++)
                {
                    if (stride != width) source.Slice(i * stride, width).CopyTo(destination[(i * width)..]);
                    NegateFloatAt(buffer, start + i * width);
                    if (width == 16) NegateFloatAt(buffer, start + i * width + 12);
                }
                appended.Position = appended.Length;
                streams.Add(key, start);
            }
            storage["bufferView"] = views.Count;
            storage.AsObject().Remove("byteOffset");
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = checked(binLength + start), ["byteLength"] = length });
        }
    }

    private static IEnumerable<int> StoredElementOffsets(JsonNode root, JsonObject accessor, int binOffset, int components)
    {
        if (binOffset < 0 || root["bufferViews"] is not JsonArray views) yield break;
        int size = components * sizeof(float);
        foreach (int offset in Offsets(accessor, accessor, packed: false)) yield return offset;
        // Sparse replacements are tightly packed. The base can be implicit zeroes.
        if (accessor["sparse"] is JsonObject sparse && sparse["values"] is JsonObject values)
            foreach (int offset in Offsets(values, sparse, packed: true)) yield return offset;

        IEnumerable<int> Offsets(JsonObject storage, JsonObject layout, bool packed)
        {
            if (storage["bufferView"] is not JsonValue reference) yield break;
            int index = reference.GetValue<int>();
            if (index < 0 || index >= views.Count || views[index] is not JsonObject view) yield break;
            int start = binOffset + (view["byteOffset"]?.GetValue<int>() ?? 0) + (storage["byteOffset"]?.GetValue<int>() ?? 0);
            int stride = packed ? size : view["byteStride"]?.GetValue<int>() ?? size;
            int count = layout["count"]?.GetValue<int>() ?? 0;
            for (int i = 0; i < count; i++) yield return start + i * stride;
        }
    }

    private static void NegateFloatAt(byte[] data, int byteIndex)
    {
        Span<byte> component = data.AsSpan(byteIndex, sizeof(float));
        BinaryPrimitives.WriteSingleLittleEndian(component, -BinaryPrimitives.ReadSingleLittleEndian(component));
    }


    // Column-major mat4 indices negated by the X reflection conjugation P·M·P (P = diag(-1,1,1)):
    // the elements where exactly one of {row, col} is 0.
    private static readonly int[] XConjugationIndices = { 1, 2, 3, 4, 8, 12 };

    private static void MirrorInverseBindMatrices(JsonNode root, byte[] data, int binOffset, int[] components)
    {
        if (root["skins"] is not JsonArray skins || root["accessors"] is not JsonArray accessors) return;
        var mirrored = new HashSet<int>();
        foreach (var skin in skins.OfType<JsonObject>())
        {
            if (skin["inverseBindMatrices"] is not JsonValue reference) continue;
            int index = reference.GetValue<int>();
            if (index < 0 || index >= accessors.Count || accessors[index] is not JsonObject accessor ||
                accessor["componentType"]?.GetValue<int>() != 5126 || accessor["type"]?.GetValue<string>() != "MAT4") continue;
            foreach (int offset in StoredElementOffsets(root, accessor, binOffset, 16))
            {
                // Skins can share the accessor, or distinct accessors can share its bytes.
                if (!mirrored.Add(offset)) continue;
                foreach (int component in components) NegateFloatAt(data, offset + component * sizeof(float));
            }
        }
    }

    /// <summary>Conjugates a column-major mat4 stored as a JSON number array by P (M' = P·M·P).</summary>
    private static void NegateMatrixConjugationX(JsonArray matrix)
    {
        foreach (int floatIndex in XConjugationIndices)
        {
            matrix[floatIndex] = JsonValue.Create(-matrix[floatIndex].GetValue<float>());
        }
    }
}
