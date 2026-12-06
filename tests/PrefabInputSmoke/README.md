Run from the root of a Git checkout. See the [Smoke test prerequisites](../README.md#resonite-の-dll-を使って変換処理を検証する) for setup and source ZIP instructions.

`NativeAssetChecks` covers generated Unity binary/YAML subassets without Unity:
fileID identity, same-file references, material maps, Texture2D orientation/alpha,
vertex streams, half UVs, index offsets/baseVertex, rigid and weighted skinning,
multi-frame sparse morphs, and invalid buffers. Fixtures stay in `.tmp_verify/native-assets`.

```powershell
./scripts/run-agent-build.ps1 PrefabInputSmoke
```

Requires the same Resonite installation as the app build. Set `RESONITE_PATH` for a
nonstandard installation. Checks project GUID lookup, package assets, selected
prefab isolation, invalid inputs, preservation of source files, unitypackage
compatibility, model-scoped exclusion of same-named meshes, EditorOnly ancestors,
nested prefabs, tag overrides, regular-prefab component exclusion, same-named FBX
branches indexed by file ID/path, and exclusion of whole model/object hierarchies
without starting the engine. Fixtures remain in the printed temp directory for
inspection. This does not verify an end-to-end avatar conversion.

`ModelHierarchyChecks` also verifies rotated nonuniform scale, quaternion sign before
partial overrides, and Z-up axis conversion. Importer tests cover enabled, disabled,
and omitted `importBlendShapeDeformPercent` settings without losing channel identity.
Implicit-model physics tests resolve default roots through stripped GameObjects with
no serialized Transform and keep same-named collider targets in distinct branches.

`ModelHierarchyChecks` verifies folded FBX translation/pre-rotation chains, child
local pose isolation, morph-only renderer metadata and non-ASCII Unity fileIDs.
`DefaultBlendShapeChecks` also checks full skin-bone paths for same-named joints
and cluster connection order, including shared geometry and reversed object order.

`ConversionPerformanceChecks` verifies source-model cache reuse across occurrences
and views, isolation for different metadata and newly opened packages, and recovery
after missing-source lookups. Fast LZ4 mesh roundtrips compare complete Plain MeshX
bytes, including attributes, skin, submeshes and multiple morph frames across blocks.

`DefaultBlendShapeChecks` reads a binary FBX fixture with same-named channels on
different models and shared geometry. Reversing object/connection order must keep
the same defaults. It checks the model resolver, avatar metadata, renamed copies,
explicit zero overrides, and strict path lookup for indexed blendshape repair.

`SkinBoneIndexChecks` covers discarded/reordered skin bones, unchanged duplicate
names, ambiguous/missing source entries, and original-index renamed/null overrides.

`ShortenedSkinBoneChecks` reads an FBX with an unused bone between two weighted
bones. Short/reordered prefab arrays recover exact source indices through direct
and stripped model references, including separate mesh-template occurrences.
A binary FBX adds a namesake in another branch and checks that only the joint
connected to the mesh can recover the shortened array.
Missing weighted bones, duplicate/null references, other FBXs and local namesakes
remain errors; full-length arrays retain indexed overrides and source files stay unchanged.

`SceneInstanceSelectionChecks` selects either of two scene instances of the same
avatar prefab through stripped descriptors or added descriptors on stripped owners.
It excludes the sibling while retaining local helpers, added physics and attached
prefabs, with explicit or omitted stripped parent references. Selected roots detach
from scene ancestors, and repeated selections preserve cached scenes and files.

`FbxRendererRemovalChecks` covers direct FBX MeshRenderer, SkinnedMeshRenderer and
MeshFilter removals through direct, omitted and explicit stripped references.
Exclusions retain occurrence and full path, discard removed-renderer overrides,
and distinguish renderer components from other types in hashed and metadata IDs.

Repeated-model checks distinguish mesh-template provenance from an actual
PrefabInstance of the same FBX and preserve that distinction in avatar metadata.

Custom-eye checks cover same-named local transforms, FBX paths, variant reference
overrides and placement of eyes without renderers. Bone Proxy checks preserve
repeated prefab occurrences, their owner placements, complete target paths and
humanoid-relative subpaths. Shared physics/proxy placements remain unique.
Humanoid adaptation preserves the primary model and full paths from its metadata;
ambiguous bone names retain model scope instead of allowing a global name lookup.

`PrefabGraphChecks` exercises composition independently of known component types:
base/variant ordering, separate occurrences, untouched source caches/files, nested
fields, empty strings, integer/reference arrays, explicit zero/null, and centralized
component/subtree removal including components added in an outer prefab. It also
checks that hierarchy extraction follows an outer variant's local parent reference.
Animator layer-conflict checks distinguish reachable competing motions from
disconnected states for both visemes and blink.

Copied-bone checks cover local transform paths and primary skeleton scope,
explicit/omitted stripped references, FBX paths with duplicate node names, and
Variant bone overrides (local references, external references, and null).
Duplicate source bone names retain their individual indices through FBX lookup,
authored renderer parsing, and Variant overrides.
The same skin with two materials retains its two distinct, identically named bones
without counting the repeated Assimp submesh bone arrays twice.

Static-renderer checks cover MeshFilter pairing, regular-prefab placement and
materials, Variant enabled/transform overrides, additional FBX discovery, and
EditorOnly exclusion without changing primary skinned-model selection.

Nested-component checks cover regular-prefab PhysBones, colliders, Modular Avatar
operations, selected-subtree isolation, EditorOnly exclusion, external root
references and null overrides. Cache checks include stale versions without a lock
file and continued access to embedded packages.
Physics-only prefab roots keep their authored identity, enclosing placement,
local transforms and chain descendants without aliasing the primary FBX root.
Removed PhysBones and colliders are excluded per instance, including explicit and
omitted stripped aliases in outer variants; sibling instances retain their components.

Animator checks cover Solo/Mute filtering of State, Entry and Any State transition
lists, condition-independent Solo suppression, priority among multiple Solo
transitions, list isolation, and viseme/silence inference from eligible entries.
Viseme reachability checks reject disabled and enabled toggle gates and disconnected
submachines, while retaining an ungated connected submachine.
Nested Entry checks reject incompatible incoming Viseme conditions, retain compatible
entries and revisits with additional values, and allow later state transitions after
the Viseme value changes.
Equality transitions into nested machines retain Entry and default mouth bindings;
cyclic routing and muted entries without a default remain unsupported.
Ordered transition checks reject shadowed Entry, State and Any State routes,
including overlapping Viseme ranges, while preserving muted/later fallbacks and
an independent route to the same transition.

Descriptor inheritance checks cover FX controller replacement/null, layer type and
default flags, layer-array shrinking, lip-sync mode, explicit/omitted stripped
aliases across multiple variants, unrelated targets, and base-cache preservation.

Descriptor-wrapper checks cover nested authored geometry, direct FBX instances,
and outer renderer/transform overrides. Empty Animator binding paths are checked
for both visemes and blink, including preservation through model adaptation.

Mixed wrappers retain nested body geometry alongside local static/skinned
accessories. Descriptor inheritance also covers viewpoint, viseme strings,
eye/eyelid fields, packed eyelid arrays, null references, and local/stripped/external
object references across multiple variants without mutating the base asset.

Composed-wrapper checks also exclude sibling instances outside the selected
descriptor subtree and preserve repeated direct FBX/nested prefab occurrences,
independent placements and renderer overrides, stable per-occurrence identities,
and unchanged source-scene caches across repeated parsing.

Regression checks cover unpacked template replacement while retaining
separately instantiated models, scene-local bone references, enclosing attachment
transforms, explicit/omitted aliases in outer variants, independent model tags,
partial Animator layer rejection, and per-instance physics node identities.
Logging checks exercise captured callbacks and console writers after log disposal.

`InheritedVariantRemovalChecks` exercises public avatar listing and parsing for
Variants with removed GameObjects, nested inherited descriptors and Variants of
multi-model compositions. It verifies surviving body geometry and descriptor
overrides, accessory/descendant removal, rejection of a deleted descriptor root,
and preservation of source scenes/files through repeated parsing.

Renderer-removal checks cover MeshRenderer and MeshFilter removals through direct,
explicit stripped and omitted stripped references across nested instances. They
retain surviving child/sibling renderers, discard removed material records and
verify that the reusable source scenes remain intact.
GameObject-removal checks cover direct, explicit stripped and omitted stripped parent
references, excluding descendant copies, materials and physics placements while retaining
the same-named hierarchy in another instance and preserving source scenes.

Review regressions also cover rebasing a selected subtree without changing its
source, imported bone parents for unpacked attachments, distinct same-path physics
targets with and without FBX identities, and defaults bypassed by Entry routing.
Imported bone parents retain model scale identity and authored inactive state.
Viseme stability checks include owning and ancestor Any State departures, with
muted and other-phoneme transitions retained as negative controls.
Curve checks reject rising/falling viseme weights and equal keys with nonzero
interpolation slopes while retaining constant visemes and animated blink inference.
Unpacked physics helpers with inferred FBX identities retain their local roots,
descendants and collider placements and reuse verified imported skeleton parents.
Competing Animator layers reject visemes overridden by constant zero curves at full
or partial weight, while unrelated blendshapes and zero-weight layers remain eligible.
The same competing-layer checks cover blink inference. Viseme clips that reset an
authored Smile weight while activating a mouth shape are rejected; single-shape
visemes remain eligible.
Visibility checks reject viseme and blink motions that also enable/disable the target
renderer or activate/deactivate its GameObject or ancestors, including the root.
Sibling/child activation and ancestor renderer enable curves remain eligible.
Multiple local FBX sources preserve the verified primary skeleton in physics
placements, including when an accessory model contains identical bone paths.
Same-named copied renderers retain independent blendshape repair tables and descriptor
blink names. A real top-level FBX child named `root` retains branch-only EditorOnly
exclusion and a nonempty physics target path.
Descriptor blink and visemes preserve the second same-named object's Transform identity
through adaptation. Explicitly cleared viseme references produce no expression bindings.
Repeated unpacked skins retain their owning model's bone targets. Visible authored
geometry keeps an independent mesh template when the same FBX also appears beneath
an EditorOnly parent, and remains eligible as the primary model.

# Humanoid fallback

`HumanoidSkeletonMappingChecks` covers unnamed limbs resolved from rest-pose geometry,
anatomical ancestry, rotated/scaled/mirrored roots, transparent twist helpers,
namespace/numbered-finger naming, and conservative face/finger assignment.
Duplicate names, tied candidates, missing/cyclic parents, missing ancestor poses and
nonfinite transforms cannot manufacture a complete humanoid. Parser integration checks
verify geometric primary-model classification and preservation of explicit mappings,
including partial maps. These checks do not invoke Unity or reproduce Unity's exact scores.

# Model root placement

`ModelRootPlacementChecks` verifies inherited FBX root translation, rotation and
scale through stripped prefab aliases. Position-only variants retain base scale,
explicit zero/one overrides win per axis, repeated model occurrences remain
independent, and parsing does not modify the source prefab.

# Expression animation roots

`ExpressionAnimationRootChecks` verifies Unity generation-2 root/renderer IDs against
an actual FBX hierarchy. Folded roots resolve to the payload; unchanged hierarchies
retain their basis. Missing parents, traversal, non-renderer references, unrelated
roots and duplicate folded paths cannot authorize a correction.

# Material bake decisions

`MaterialBakePlanChecks` verifies the SDK-derived main-texture bake policy without
starting the engine: independent 2nd/3rd UV choices, color-only layers, disabled
layers, alpha-only and color bakes, HSVG/gradation triggers, and material variant
inheritance with explicit zero/null overrides.

`MaterialBakeResolutionChecks` composites generated point-filtered stripe textures
without starting the engine. It checks positive/negative main tiling with a transparent
overlay, rotated rectangular 2nd/3rd layers, blend/color-adjust mask density, composed
alpha-mask tiling, unchanged identity sampling, and rejection of excessive/nonfinite
density. Image fixtures remain under `.tmp_verify/bake-resolution/`.
It also checks tint alpha before all four alpha-mask modes, matching output with
an invisible layer, and independent RGB/alpha material tint reset. Alpha, blend
and color-adjust masks must inherit main-texture wrap on both axes and point/bilinear
filtering despite conflicting mask import settings, while preserving mask color space.
