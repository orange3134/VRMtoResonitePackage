# Prefab scene regression checks

Run from the root of a Git checkout. See the [Smoke test prerequisites](../README.md#resonite-の-dll-を使って変換処理を検証する) for setup and source ZIP instructions.

`NativeMeshSceneChecks` verifies generated Unity mesh templates, static/skinned
instances sharing one mesh, exact bone indices with same-named bones, and geometry,
skin references and morph weights after package save, inspect and reload.
To compare all generated meshes of a local avatar with an existing converted package:

```powershell
./scripts/run-agent-build.ps1 PrefabSceneSmoke --native-package <prefab> <resonitepackage>
```

This checks source vertex data, shape names and used bone bindings in the reloaded
package. It does not replace a visual/motion check in the Resonite client.

For an unpacked FBX-based avatar in a unitypackage, select its avatar explicitly:

```powershell
./scripts/run-agent-build.ps1 PrefabSceneSmoke --skin-package <unitypackage> <resonitepackage> <avatar>
```

This source-pose oracle requires the copied renderers and bones to belong to one
ordinary unpacked YAML scene. It reconstructs that hierarchy independently and
compares every weighted bone's affine basis in renderer space, accounting for FBX
source units. It covers Ritori's folded identity model container and inserted skirt
parents; the old package fails with a 100-fold bone scale mismatch. The synthetic
helper fixture also checks skinned vertices below added parents, including authored
nonuniform scale in both meter and centimeter models.

`--primary-skin-package <unitypackage> <resonitepackage> <avatar>` explicitly limits
that oracle to copied skins from the primary FBX. Use it when the body is unpacked
but accessory models retain separate imported hierarchies, which the single-YAML
pose oracle does not reconstruct. Nagma's eight primary body/clothing renderers
exercise this mode; matching duplicate renderer names also uses their full source
hierarchy. This does not verify accessory poses or replace client visual checks.
For a copied renderer mounted inside an FBX, the saved renderer frame uses its
parent model's units. Convert the measured basis to meters using the placement
scale, independently of the mesh's own units. Nagma's hip sword exercises this
case in the full 13-copy check. The test covers copied skins recorded in YAML.
The synthetic helper fixture additionally attaches an FBX through an authored mount
before creating skins: the attachment and skin must share the original bone,
including mixed import units, nonuniform mount scale and unchanged skinned vertices.

`ViewpointChecks` uses the SDK's `transform.position + ViewPosition` as its oracle:
prefab rotation/scale and FBX units must not transform the meter offset, while the
converter's whole-import alignment must. It also checks precedence over eye pivots,
explicit meter offsets, and fallback for missing or invalid viewpoint data.

`OutlineExclusionSceneChecks` verifies lilToon zero-width outline removal using a
vertically asymmetric mask, main UV transforms and repeat sampling. Shared mesh
users remain isolated, surface material properties and blendshapes survive reload,
and wholly excluded submeshes need only a material change.

`MaterialLayerChecks` creates small PNG fixtures and verifies lilToon 2nd/3rd
texture baking: linear-light alpha blending, transparent pixels, ordered blend
modes, mask UVs, offsets/wrapping, alpha modes, material variant inheritance,
explicit texture clearing, unsupported UV diagnostics and saving to LocalDB.
It also checks alpha-mask modes/scale/offset, all three independent tints,
HSVG/gradation correction, and production material assignment for no bake,
alpha-only bake and combined color/alpha bake (no double tint multiplication).

`TransparentMaterialChecks` exercises both Prefab and UnityPackage inputs: Alpha
candidate discovery, duplicate material names, path/name/GUID selection, variant
cutoff overridden to 0.5, unchanged defaults and non-Alpha materials, CLI compatibility,
GUI child-process arguments, and package inspection and reload.
The VRM path also checks the 0.5 override while retaining authored Cutout thresholds
and leaving unselected Alpha and non-MToon materials unchanged, including save/reload.

`EmissionUvChecks` verifies lilToon emission UV1 selection, material variant
inheritance and explicit UV0 overrides, shared texture isolation, retained texture
transforms, disabled emission, UV0 fallback for cleared maps and unsupported modes,
and material UV selection after package inspection and reload.

`EmissionBakeChecks` verifies linear-light emission/map/mask/main compositing,
layer alpha weights, emission alpha processing, partial/clamped main strength,
independent texture transforms and density, sRGB metadata, missing textures,
variant mask inheritance, unsupported UV and failed-bake fallbacks. Saved package
pixels must use the corrected main bake without applying its transform again;
emission assignments and identity ST must survive inspection and reload.
Fractional emission/mask/main tiling and nonperiodic wrap modes must fall back
instead of truncating their sampling domain to one UV0 tile. Saved fractional
emission is sampled outside both positive and negative tiles and checked after
reload; even mirror tiling and constant clamp sampling remain supported.

`MixedScaleSkinChecks` builds synthetic skinned meshes and checks actual vertex
positions (including a blendshape) before and after Merge Armature. It covers
meter/centimeter units in either direction, equal units, nonuniform scale and
rotation, successive merges, unmatched helper bones, shared mesh isolation and
initial expression weights. Model placement checks also preserve authored parent
scale while converting the child model's units and Unity-authored translation.
Primary-node scale overrides also cover retained/absent RootNode, Assimp scaling
helpers, meter/centimeter units, nonuniform prefab-root scale and partial-axis
overrides. After wrapper collapse, world scale and a descendant's world position
must still include both unit conversion and prefab-root placement.
An additional FBX's single-payload reset must run before its authored scale override.

The final checks build a temporary Unity project containing the supplied FBX and a
Prefab Variant, invoke the production converter, and decode the saved package.
They verify embedded assets and the overridden hierarchy name. This uses the test's
isolated engine data/cache directories and `NoAvatar` mode; no Unity Editor or
Library folder is needed. Full humanoid setup is outside this end-to-end fixture.

A second production conversion removes a renderer component directly from the FBX;
the saved package must omit that renderer while retaining its GameObject. Scene
checks also retain child renderers, bone/field references, other same-named branches
and model instances, authored copies and objects with unknown imported paths.

Default-weight checks distinguish same-named imported branches using captured
paths after reparenting and renaming, include authored copies, preserve explicit
zero overrides, and leave namesakes unchanged when a source path is missing.

Mesh-template cleanup checks remove a whole unused imported skeleton, while
preserving models with live skin/field references, authored objects, foreign
attachments, renderers, behavior components, or Rig registrations for moved bones.
Ordinary model instances remain outside this cleanup's candidate set.

`SkeletonModelRendererChecks` removes original renderers from FBXs imported only
for skeletons/templates, even when standalone generated meshes have the same names.
It preserves bone/field references, authored geometry and actual model instances.

Custom-eye rig assignment distinguishes same-named transforms and rejects missing
or destroyed explicit references. Bone Proxy checks cover repeated accessories,
descriptor-relative paths, avatar-root targets, humanoid targets after armature
merging, missing references, and target paths changed by an earlier proxy move.

Humanoid head checks put clothing Head/Hips namesakes first, then verify primary
model selection for alignment, rig assignment and first-person erase-bone indices.
First-person fallback rejects clothing rigs and missing/destroyed explicit heads;
the VRM node-name resolution behavior remains unchanged.

Also verifies static-mesh import scale outside the source hierarchy, empty Animator
bindings below the export root, and separate DynamicBoneChains on same-named bones
in repeated model instances.
Merge Armature checks reproduce the destroyed-source lookup and verify that physics
targets follow successive bone replacements while another instance remains intact.
References on the source armature itself also follow successive replacements.
Descriptor wrappers created by intact FBX placement resolve without authored mesh
copies, so descriptor-relative Merge Armature paths connect clothing to body bones.
Physics-only hierarchies are created without mesh copies and resolve independently
of the exported avatar root.

Also checks that EditorOnly removal follows captured model paths after reparenting and preserves a separate branch containing identically named nodes.
Top-level namesakes also remain intact, including their child bones. Mesh template
selection distinguishes a nested renderer from a top-level renderer with the same
name, using the captured path even after reparenting.

Copied-bone checks distinguish same-named bones in two branches of the primary
model and in an additional model, including targets moved after path capture.
The shared imported-skeleton check applies a 1.1 authored root scale to both the
copied renderer and its reused bones, so descriptor viewpoints and the face agree.
Index-based overrides also distinguish identical source bone names and restore a
binding whose imported source entry is null.
Renamed unpacked bones retain the original binding when unresolved, or use their
prefab transform identity once authored parent slots have been created.

Static-renderer checks cover copying an imported MeshRenderer, retaining its
placement and disabled/inactive states, replacing its template, applying prefab
materials after reparenting, and using a skinned FBX mesh as a static renderer.

Animator binding checks include empty paths resolving the root renderer without
falling back to child renderers.
Descriptor visemes and index-based blink select the second same-named renderer by
object identity, retain it after reparenting, and reject missing identities.
Captured empty and nonempty binding paths also retain the original renderer after
reparenting and eye-pivot insertion, while a late capture reproduces the missing binding.
Root-renderer replacement also covers a mesh source nested beneath the placeholder.
Model-root physics references survive both primary-wrapper and alignment collapse,
while another model's root identity remains independent.
Additional RootNode wrapper collapse preserves synthetic-root physics identities.
Primary imports retaining a RootNode resolve empty, RootNode and //RootNode paths
to that node before and after wrapper and alignment collapse.
Unpacked attachments reuse the imported skin bone, and same-path authored physics
targets install independent chains on their respective slots.
Reused imported bones apply authored inactive state to their attachment hierarchy.
Physics on authored static renderer copies resolves through prefab transform
identity before imported template paths, including repeated local file IDs in
different prefab instances and targets without an FBX identity.
Converter-order regressions verify that physics placements created after mesh copies
share their authored bones with copied skins when multiple FBX sources are present,
and retain unit position and scale under a static renderer with a 0.01 import correction.

This integration check boots Resonite's headless engine and imports a local FBX containing a skinned mesh with at least one blendshape. It copies the renderer from an additional model under a primary model, then checks explicit material overrides, FBX default material mappings, initial blendshape weights, inactive state, and isolation from an identically named primary-model renderer.
`SkinBoneIndexChecks` also copies each imported skin using the unsplit FBX bone
table and checks bone identities and every weighted vertex. An FBX with unused
bones removed by `LimitBoneWeights` exercises source/imported index differences.
It also verifies that copied skins, physics placements, and humanoid name lookup
share the same primary imported skeleton.

```powershell
./scripts/run-agent-build.ps1 PrefabSceneSmoke "D:\Models\avatar.fbx" Body
```

The FBX is read-only and is not included in the repository. Set `RESONITE_PATH` for a non-default Resonite installation. The test creates an isolated temporary Unity fixture, engine data, cache, and logs under `%TEMP%\ResoPonSceneSmoke`; it does not use the user's Resonite profile. It exits after the assertions without invoking asynchronous engine shutdown callbacks. Success is indicated by `Prefab scene smoke checks passed.` and exit code 0.
