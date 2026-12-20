#!/usr/bin/env python3
"""Compare Unity, parser and saved package structures. Diagnostic, not visual parity.

Exit 0: covered structure matches; 1: differences or incomplete evidence;
2: invalid input. Name paths produce candidates, never provenance guarantees.
"""
import argparse
import collections
import importlib.util
import json
import math
from pathlib import Path
import re
import sys
from avatar_registry import Capture, sha256


def module(name):
    spec = importlib.util.spec_from_file_location(name.replace('-', '_'), Path(__file__).with_name(name + '.py'))
    result = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(result)
    return result


unity_compare = module('compare-unity-reference')
snapshot_check = module('check-package-snapshot')
geometry = module('avatar_geometry')
merge_tracking = module('merge_trace')
skin_reference = module('skin_size_reference')
evidence = module('structure_evidence')


def read_capture(path, parse=snapshot_check.parse_json, *, expected_digest=None, label=None):
    return Capture.read(path, parse, expected_digest=expected_digest, label=label)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def validate_structure(data):
    require(isinstance(data, dict), 'converted structure must be an object')
    require(data.get('format') == 'resopon.converted-structure' and
            type(data.get('schemaVersion')) is int and data['schemaVersion'] == 1, 'unsupported converted structure')
    require(isinstance(data.get('packageSha256'), str) and
            re.fullmatch('[0-9a-f]{64}', data['packageSha256']), 'invalid package hash')
    require(isinstance(data.get('slots'), list) and data['slots'], 'missing slots')
    slots, components, serialized = {}, set(), set()
    for slot in data['slots']:
        require(isinstance(slot, dict), 'invalid slot record')
        sid = slot.get('id')
        require(isinstance(sid, str) and re.fullmatch(r'r(?:/(?:0|[1-9][0-9]*))*', sid)
                and sid not in slots, 'invalid/duplicate slot id')
        parent = sid.rsplit('/', 1)[0] if '/' in sid else None
        require(slot.get('parent') == parent and (parent is None or parent in slots), 'invalid parent/order')
        require(type(slot.get('siblingIndex')) is int and slot['siblingIndex'] ==
                (int(sid.rsplit('/', 1)[1]) if parent else 0), 'invalid sibling index')
        path = slot.get('path')
        require(isinstance(path, list) and len(path) == sid.count('/') + 1 and
                all(isinstance(p, str) for p in path), 'invalid slot path')
        require(parent is None or path[:-1] == slots[parent]['path'], 'inconsistent slot path')
        require(isinstance(slot.get('serializedId'), str) and slot['serializedId'] not in serialized,
                'invalid/duplicate serialized slot id')
        serialized.add(slot['serializedId'])
        require(type(slot.get('activeSelf')) is bool and type(slot.get('activeInHierarchy')) is bool and
                slot['activeInHierarchy'] == (slot['activeSelf'] and
                (slots[parent]['activeInHierarchy'] if parent else True)), 'invalid active state')
        for field, length in [('localPosition', 3), ('localRotation', 4), ('localScale', 3)]:
            value = slot.get(field)
            require(isinstance(value, list) and len(value) == length and
                    all(type(v) in (float, int) and math.isfinite(v) for v in value), 'invalid ' + field)
        require(isinstance(slot.get('components'), list), 'invalid components')
        for index, component in enumerate(slot['components']):
            require(isinstance(component, dict), 'invalid component record')
            require(component.get('id') == sid + ':' + str(index) and component['id'] not in components,
                    'invalid component id')
            require(isinstance(component.get('type'), str) and component['type'], 'invalid component type')
            require(component.get('enabled') is None or type(component['enabled']) is bool, 'invalid enabled state')
            drawn = component.get('hasGeometry')
            require(drawn is None or type(drawn) is bool, 'invalid saved renderer geometry status')
            components.add(component['id'])
        slots[sid] = slot
    for slot in slots.values():
        for component in slot['components']:
            require(isinstance(component.get('slotReferences'), list), 'missing slot references')
            for ref in component['slotReferences']:
                require(isinstance(ref, dict), 'invalid slot reference record')
                require(isinstance(ref.get('field'), str) and isinstance(ref.get('target'), str) and
                        ref['target'] in slots, 'invalid slot reference')
            bones = component.get('bones')
            rig = component.get('rigBones')
            skin = component['type'] == '[FrooxEngine]FrooxEngine.SkinnedMeshRenderer'
            require(isinstance(bones, list) if skin else bones is None, 'invalid skin bones')
            require(isinstance(rig, dict) if component['type'] == '[FrooxEngine]FrooxEngine.BipedRig'
                    else rig is None, 'invalid rig bones')
            weights = component.get('blendShapeWeights')
            require(isinstance(weights, list) and all(type(v) in (int, float) and math.isfinite(v) for v in weights)
                    if skin else weights is None, 'invalid shape weights')
            for ref in (bones or []) + list((rig or {}).values()):
                require(isinstance(ref, dict), 'invalid bone reference record')
                target, status, raw = ref.get('target'), ref.get('status'), ref.get('serializedId')
                require((status == 'resolved' and isinstance(target, str) and target in slots and raw == slots[target]['serializedId']) or
                        (status == 'null' and target is None and raw is None) or
                        (status == 'unresolved' and target is None and isinstance(raw, str) and raw not in serialized),
                        'invalid bone reference')
    settings = data.get('avatarSettingsRoots', [])
    require(isinstance(settings, list) and all(isinstance(s, str) and s in slots for s in settings),
            'invalid avatar settings root reference')
    roots = data.get('generatedRoots', [])
    require(isinstance(roots, list) and all(isinstance(s, str) and s in slots and slots[s]['parent'] == 'r'
                                            for s in roots), 'invalid generated root reference')
    return slots


def compare_visemes(unity, converted, slots, transforms, paired, excluded):
    descriptors = unity.get('lipSync')
    drivers = converted.get('visemeDrivers')
    if descriptors is None or drivers is None:
        return {'status': 'unverified', 'reason': 'Viseme capture missing; recapture both sides'}
    if len(descriptors) != 1:
        return {'status': 'unverified', 'reason': 'Expected one selected avatar descriptor'}
    descriptor, = descriptors
    reason = descriptor.get('reason')
    if reason and descriptor['mode'] not in (3, 4):
        return {'status': 'unverified', 'reason': descriptor['reason']}
    phonemes = ('Silence', 'PP', 'FF', 'TH', 'DD', 'kk', 'CH', 'SS', 'nn', 'RR', 'aa', 'E', 'ih', 'oh', 'ou')
    skins = {s['id']: s for s in unity['sections']['renderers'] if s['type'] == 'UnityEngine.SkinnedMeshRenderer'}
    source_bindings = list(descriptor['bindings'])
    sampled = {b['phoneme'] for b in source_bindings}
    unavailable = set()
    if reason and descriptor['mode'] == 3:
        # Older Unity captures reported "-none-" as unavailable. Only an authored,
        # uncaptured shape can leave a direct viseme uncertain.
        names = descriptor.get('declaredShapes')
        unavailable = {phonemes[i] for i in range(len(phonemes)) if i not in sampled and
                       (names is None or i < len(names) and names[i] and names[i] != '-none-')}
    declared = []
    if descriptor['mode'] == 4:
        skin = skins.get(descriptor.get('renderer'))
        if skin:
            names = {b['name'] for b in skin['blendShapes']}
            for index, name in enumerate(descriptor.get('declaredShapes', [])[:len(phonemes)]):
                if index not in sampled and name and name != '-none-' and name in names:
                    declared.append(dict(phoneme=index, renderer=skin['id'], shape=name))
        source_bindings.extend(declared)
        if reason and not source_bindings:
            return {'status': 'unverified', 'reason': reason}
    owners = {t['sourceId']: t for t in transforms}
    actual = collections.Counter()
    for driver in drivers:
        for b in driver['bindings']:
            actual[(b['phoneme'], b['renderer'], b['shape'])] += 1
    expected = collections.Counter()
    skin_paths = collections.Counter(s['path'] for s in skins.values() if s['transform'] not in excluded)
    paired_components = set(paired.values())
    unknown = []
    for b in source_bindings:
        skin = skins[b['renderer']]
        owner = owners[skin['transform']]
        if skin['transform'] in excluded:
            continue
        target = paired.get(skin['id'])
        if target is None and skin_paths[skin['path']] == 1:
            # Generated expression controls may share a name with the mesh. Only
            # use an unclaimed, unique skin when there is no established pair.
            candidates = [owner['target']] if owner['target'] else owner['candidates']
            matches = [c['id'] for sid in candidates for c in slots[sid]['components']
                       if c['type'] == '[FrooxEngine]FrooxEngine.SkinnedMeshRenderer']
            if len(matches) == 1 and matches[0] not in paired_components:
                target = matches[0]
        if target is None:
            unknown.append(b)
        else:
            require(type(b['phoneme']) is int and 0 <= b['phoneme'] < len(phonemes), 'invalid Unity phoneme')
            expected[(phonemes[b['phoneme']], target, b['shape'])] += 1
    def bindings(counter):
        return [dict(phoneme=p, renderer=r, shape=s) for p, r, s in counter.elements()]
    # The converter leaves a shared speech vowel undriven at rest. An independent
    # silence shape must still be connected, and a silence-to-vowel drive is an error.
    vowels = {(r, s) for p, r, s in expected if p in ('aa', 'E', 'ih', 'oh', 'ou')}
    shared_silence = {key: expected[key] for key in expected if key[0] == 'Silence' and key[1:] in vowels}
    for key in shared_silence:
        del expected[key]
    invalid = [d['component'] for d in drivers if not d['enabled'] or not d['analyzer']]
    missing, extra = bindings(expected - actual), bindings(actual - expected)
    unsampled = (set(phonemes) - {phonemes[b['phoneme']] for b in source_bindings}
                 if descriptor['mode'] == 4 else set())
    forbidden_silence = actual.keys() & shared_silence.keys()
    uncertain = unavailable | unsampled | {phonemes[b['phoneme']] for b in unknown}
    unexpected = any(b['phoneme'] not in uncertain for b in extra)
    status = ('different' if missing or invalid or forbidden_silence or unexpected else
              'unverified' if uncertain else 'matched')
    return dict(status=status, mode=descriptor['mode'], expected=expected.total() + len(unknown),
                sharedSilence=bindings(collections.Counter(shared_silence)),
                matched=sum((expected & actual).values()), missing=missing, extra=extra, invalidDrivers=invalid,
                unmapped=unknown, incompleteSampling=descriptor['mode'] == 4 and len(sampled) < len(phonemes),
                declaredFallbacks=len(declared), unavailablePhonemes=sorted(unavailable), samplingReason=reason)


def compare_skin_size(source, saved):
    def extent(record, unity):
        if not record or record.get('reason'):
            return None
        count = record.get('weightedVertices')
        require(type(count) is int and count > 0, 'invalid skin vertex count')
        size = record.get('sizeMeters')
        if unity and isinstance(size, dict) and set(size) == set('xyz'):
            size = [size[axis] for axis in 'xyz']
        require(isinstance(size, list) and len(size) == 3 and
                all(type(x) in (int, float) and math.isfinite(x) and x >= 0 for x in size),
                'invalid skinned extent')
        return size

    expected, actual = extent(source, True), extent(saved, False)
    result = {'unitySizeMeters': expected, 'convertedSizeMeters': actual}
    if expected is None or actual is None:
        return dict(result, status='unverified',
                    unityReason=(source or {}).get('reason') or ('not captured' if expected is None else None),
                    convertedReason=(saved or {}).get('reason') or ('not captured' if actual is None else None))
    # Any oriented AABB bounds the actual point-cloud diameter between its longest
    # side and its diagonal. Only flag a size change proved even after rotation.
    if max(actual) > 2 * math.hypot(*expected) + .001:
        return dict(result, status='expanded')
    if max(expected) > 2 * math.hypot(*actual) + .001:
        return dict(result, status='shrunk')
    if not max(expected) or not max(actual):
        return dict(result, status='unverified', reason='degenerate extent')
    return dict(result, status='no-scale-outlier')


AXES = ((1, 0, 0), (0, 1, 0), (0, 0, 1))


def sphere_frames(sources, slots, reverse):
    bones = ('Hips', 'Head', 'LeftUpperArm', 'RightUpperArm')
    rigs = [c['rigBones'] for s in slots.values() for c in s['components'] if c.get('rigBones')]
    if len(rigs) == 1 and all(rigs[0].get(b, {}).get('target') in reverse for b in bones):
        targets = {b: rigs[0][b]['target'] for b in bones}
        frames, landmarks = [], []
        for nodes, ids in ((sources, {b: reverse[t] for b, t in targets.items()}), (slots, targets)):
            anchors = {b: geometry.world(nodes, sid) for b, sid in ids.items()}
            basis = geometry.frame(anchors)
            frames.append((anchors['Hips'], basis))
            landmarks.append([[geometry.dot(geometry.sub(anchors[b], anchors['Hips']), axis)
                               for axis in basis] for b in bones])
        if any(math.dist(a, b) > .003 for a, b in zip(*landmarks)):
            raise ValueError('Humanoid anchors disagree by more than 3 mm')
        return 'humanoid bones', frames
    # Non-humanoid fixtures can supply a reviewed mapping for the authored root.
    root = next((target for target, source in reverse.items() if source == 'r'), None)
    if root is None:
        raise ValueError('Missing mapped humanoid anchors or an explicitly mapped avatar root')
    return 'mapped avatar root', [(geometry.world(nodes, sid),
            [geometry.world(nodes, sid, axis, rotation_only=True) for axis in AXES])
            for nodes, sid in ((sources, 'r'), (slots, root))]


def compare_sphere(sources, source_id, slots, slot_id, component, reverse):
    radius = component.get('sphereRadius')
    result = dict(expectedRadius=.5, actualRadius=radius)
    if 'sphereRadius' not in component:
        return dict(result, status='unverified', reason='sphere provider not captured')
    if radius is None:
        return dict(result, status='different', reason='renderer does not reference a SphereMesh')
    require(type(radius) in (int, float) and math.isfinite(radius) and radius >= 0, 'invalid sphere radius')
    if abs(radius - .5) > 1e-6:
        return dict(result, status='different', reason='sphere provider radius differs')
    try:
        geometry_data = []
        for nodes, sid, r in ((sources, source_id, .5), (slots, slot_id, radius)):
            center = geometry.world(nodes, sid)
            offsets = [geometry.sub(geometry.world(nodes, sid, geometry.mul(axis, r)), center) for axis in AXES]
            geometry_data.append((center, offsets))
    except ValueError as error:
        return dict(result, status='unverified', reason=str(error))
    try:
        method, frames = sphere_frames(sources, slots, reverse)
    except ValueError as error:
        # The mean squared radius is invariant under rotation. A difference
        # proves a size change even when we cannot align the centers.
        rms = [math.sqrt(sum(geometry.dot(v, v) for v in offsets) / 3) for _, offsets in geometry_data]
        return dict(result, status='unverified' if math.isclose(*rms, abs_tol=1e-6, rel_tol=1e-4) else 'different',
                    frameReason=str(error), unityRmsRadiusMeters=rms[0], savedRmsRadiusMeters=rms[1])
    result['referenceFrame'] = method
    # The three axes and three face diagonals determine the symmetric shape
    # matrix of an ellipsoid, including shear from rotated non-uniform parents.
    directions = (*AXES, *(geometry.unit(v) for v in ((1, 1, 0), (1, 0, 1), (0, 1, 1))))
    for field, (center, offsets), (origin, basis) in zip(('unity', 'saved'), geometry_data, frames):
        columns = [[geometry.dot(offset, axis) for axis in basis] for offset in offsets]
        result[field] = dict(centerMeters=[geometry.dot(geometry.sub(center, origin), axis) for axis in basis],
                             radiiMeters=[math.hypot(*(geometry.dot(col, d) for col in columns)) for d in directions])
    a, b = result['unity'], result['saved']
    result['centerDistanceMeters'] = math.dist(a['centerMeters'], b['centerMeters'])
    size_matches = all(math.isclose(x, y, abs_tol=1e-6, rel_tol=1e-4) for x, y in zip(a['radiiMeters'], b['radiiMeters']))
    return dict(result, status='matched' if result['centerDistanceMeters'] <= .001 and size_matches else 'different')


def weighted_palette(record):
    if not record or record.get('reason'):
        return None
    names, used = record.get('names'), record.get('used')
    require(isinstance(names, list) and all(n is None or isinstance(n, str) for n in names)
            and isinstance(used, list) and all(type(i) is int and 0 <= i < len(names) for i in used)
            and len(set(used)) == len(used), 'invalid weighted bone palette')
    maxima = record.get('maxWeights')
    if maxima is not None:
        require(isinstance(maxima, list) and len(maxima) == len(names)
                and all(type(w) in (float, int) and math.isfinite(w) and w >= 0 for w in maxima)
                and {i for i, w in enumerate(maxima) if w > 0} == set(used), 'invalid bone weight maxima')
    return names, used


def rig_helpers(slots):
    """Only skip pivots confirmed by both the solver/driver and the rig bone."""
    components = [c for s in slots.values() for c in s['components']]
    rigs = [c['rigBones'] for c in components if c['type'] == '[FrooxEngine]FrooxEngine.BipedRig']
    if len(rigs) != 1:
        return {}, {}
    rig = {role: ref['target'] for role, ref in rigs[0].items() if ref['status'] == 'resolved'}
    helpers = {}
    eye_driver = '[FrooxEngine]FrooxEngine.CommonAvatar.EyeRotationDriver'
    solver = '[FrooxEngine]FrooxEngine.FinalIK.VRIK'
    for component in components:
        if component['type'] not in (eye_driver, solver):
            continue
        for ref in component['slotReferences']:
            sid, field = ref['target'], ref['field']
            name = slots[sid]['path'][-1]
            for side in ('Left', 'Right'):
                eye = (component['type'] == eye_driver
                       and re.fullmatch(r'Eyes\[\d+\]\.Root', field) and name == side + ' Eye Pivot')
                hand = (component['type'] == solver
                        and field == 'Solver.BoneReferences.' + side.lower() + 'Hand' and name == 'Aligned Hand')
                if eye or hand:
                    bone = rig.get(side + ('Eye' if eye else 'Hand'))
                    if bone and slots[bone]['parent'] == sid:
                        helpers[bone] = sid
    return rig, helpers


def merged_bone_candidates(rows, mapping, hips, slots, generated):
    """Predict accessory bone targets independently of the saved skin's bone references."""
    by_source = {r['sourceId']: r for r in rows}
    primary = next((sid for sid, target in mapping.items() if target == hips), None)
    if not primary:
        return {}
    hip_name = slots[hips]['path'][-1]
    paths = collections.defaultdict(list)
    for sid, slot in slots.items():
        if sid not in generated and (sid == hips or sid.startswith(hips + '/')):
            paths[tuple(slot['path'][len(slots[hips]['path']) - 1:])].append(sid)
    counts = collections.Counter(tuple(r['sourcePath']) for r in rows)
    candidates = {}
    for row in rows:
        sid, path = row['sourceId'], tuple(row['sourcePath'])
        # Require a separate accessory, its removed armature and a unique hips subtree.
        if row['status'] != 'unmapped' or len(path) < 3 or not path[2].startswith(hip_name):
            continue
        suffix = path[2][len(hip_name):]
        if suffix and (not re.fullmatch(r'\.\d+', suffix) or not all(n.endswith(suffix) for n in path[2:])):
            continue
        branch = []
        armature = row
        for _ in path[2:]:
            branch.append(armature)
            armature = by_source[armature['source']['parent']]
        owner = armature['source']['parent']
        if (owner not in mapping or primary.startswith(owner + '/') or
                armature['status'] != 'unmapped' or
                any(b['status'] != 'unmapped' for b in branch) or
                any(counts[path[:i]] != 1 for i in range(2, len(path) + 1))):
            continue
        relative = tuple(n.removesuffix(suffix) for n in path[2:])
        matches = paths[relative]
        if len(matches) == 1:
            # A numeric suffix needs independent evidence from the original Unity mesh.
            required = {b['sourceId']: n for b, n in zip(reversed(branch), relative)} if suffix else {}
            # For other rig names, require the renderer to identify this exact hip.
            required_root = None if path[1].lower().startswith('armature') else branch[-1]['sourceId']
            candidates[sid] = (owner, matches[0], required, required_root)
    return candidates


def shifted_skin_targets(renderer, palette, sources):
    """Check a shortened prefab against the independent Unity mesh palette."""
    names, used = palette
    bones = renderer['bones']
    shift = len(names) - len(bones)
    guid = renderer['mesh'].get('guid')
    if (shift <= 0 or not guid or not used or max(used) < len(bones) or not all(names)
            or len(set(names)) != len(names) or len(set(bones)) != len(bones)):
        return {}
    referenced = [sources.get(b) for b in bones]
    if any(not t or t['originalSource']['guid'] != guid for t in referenced):
        return {}
    by_name = {t['name']: t['id'] for t in referenced}
    if len(by_name) != len(bones) or not by_name.keys() <= set(names):
        return {}
    missing = [i for i, name in enumerate(names) if name not in by_name]
    start = missing[0]
    if (missing != list(range(start, start + shift)) or set(missing).intersection(used)
            or [t['name'] for t in referenced[start:]] != names[start + shift:]):
        return {}
    return {i: by_name[names[i]] for i in used if i >= start + shift}


def compare_bone_targets(renderer, component, source_record, mapping, differences, unverified, *,
                         merged=None, empty_geometry=False, recovered=None, indexed=None):
    bones, refs = renderer['bones'], component['bones']
    expected = [mapping.get(b) for b in bones]
    actual = [r['target'] for r in refs]
    source = weighted_palette(source_record)
    predictions = {}
    if source and merged:
        original_names = dict(zip(bones, source[0]))
        counts = collections.Counter(bones)
        for i in source[1]:
            if i >= len(bones) or bones[i] not in merged:
                continue
            owner, target, required, required_root = merged[bones[i]]
            if ((renderer['transform'] == owner or renderer['transform'].startswith(owner + '/')) and
                    (required_root is None or renderer['rootBone'] == required_root) and
                    all(counts[b] == 1 and original_names.get(b) == n for b, n in required.items())):
                expected[i] = target
                predictions[i] = dict(sourceIndex=i, sourceBone=bones[i], expected=target, status='unverified')
    layout = {'sourceCount': len(bones), 'savedCount': len(refs),
              'sameIndexDifferences': sum(a != b for a, b in zip(expected, actual))}
    if predictions:
        layout['mergedCandidates'] = list(predictions.values())
    if recovered:
        layout['recoveredBindings'] = [dict(sourceIndex=i, original=bones[i] if i < len(bones) else None,
                                            recovered=b, target=mapping.get(b)) for i, b in recovered.items()]
        expected.extend([None] * (len(source[0]) - len(expected)))
        for i, bone in recovered.items():
            expected[i] = mapping.get(bone)
    if indexed:
        for i in source[1]:
            if i < len(bones) and bones[i] in indexed and i not in (recovered or {}) and i not in predictions:
                expected[i] = indexed[bones[i]]
                layout.setdefault('siblingIndexBindings', []).append(
                    dict(sourceIndex=i, sourceBone=bones[i], target=expected[i]))
    saved_record = (component.get('skinSize') or {}).get('bindings')
    saved = weighted_palette(saved_record)
    if empty_geometry and not bones and not refs and not (source and source[1]) and not (saved and saved[1]):
        return dict(**layout, status='excluded', reason='empty geometry without bone targets')
    issues, unknown = [], []
    if saved is not None:
        saved_names, saved_used = saved
        for j in saved_used:
            if j >= len(refs) or refs[j]['status'] != 'resolved':
                issues.append(dict(kind='bone-target', savedIndex=j, name=saved_names[j],
                                   reason='weighted saved bone has no resolved target'))
    if source is None or saved is None:
        unknown.append(dict(reason='missing positive-weight palette', missingUnity=source is None,
                            missingSaved=saved is None, unityReason=(source_record or {}).get('reason'),
                            savedReason=(component.get('skinSize') or {}).get('reason')))
    else:
        names, used = source
        source_counts = collections.Counter(names)
        saved_counts = collections.Counter(saved_names)
        saved_by_name = {saved_names[j]: j for j in saved_used if saved_counts[saved_names[j]] == 1}
        # Some Unity-generated meshes have no source bone names. Only use
        # indexed evidence when all used references and both layouts agree.
        renamed = [i for i, (a, b) in enumerate(zip(names, saved_names)) if a != b]
        single_rename = (len(renamed) == 1 and len(names) > 1 and all(names) and all(saved_names)
                         and source_counts[names[renamed[0]]] == saved_counts[saved_names[renamed[0]]] == 1
                         and names[renamed[0]] not in saved_counts and saved_names[renamed[0]] not in source_counts)
        same_layout = ((not any(names) or single_rename)
                       and len(names) == len(saved_names) == len(bones) == len(refs)
                       and set(used) == set(saved_used)
                       and all(expected[i] and expected[i] == actual[i] for i in used))
        expected_targets = {expected[i] if i < len(expected) else None for i in used}
        actual_targets = {actual[j] for j in saved_used if j < len(actual)}
        # Unnamed palettes can establish which bones are used, but not their assignment.
        if None not in expected_targets and None not in actual_targets and all(j < len(actual) for j in saved_used):
            layout['targetSet'] = 'matched' if expected_targets == actual_targets else 'different'
        paired = set()
        for i in used:
            name = names[i]
            target = expected[i] if i < len(expected) else None
            j = saved_by_name.get(name) if name and source_counts[name] == 1 else None
            if j is None and same_layout and (not name or name not in saved_counts):
                j = i
                layout.setdefault('pairedByIndex', []).append(i)
            detail = dict(sourceIndex=i, name=name, expected=target)
            if i in predictions:
                if j is not None:
                    saved_target = actual[j] if j < len(actual) else None
                    predictions[i].update(savedIndex=j, actual=saved_target,
                                          status='matched' if saved_target == target else 'different')
                elif target not in actual_targets:
                    predictions[i]['status'] = 'different'
            if j is not None:
                paired.add(j)
            if target is None:
                unknown.append(dict(**detail, reason='weighted Unity bone has no mapped target'))
            elif j is not None:
                if j < len(actual) and actual[j] is not None and actual[j] != target:
                    issues.append(dict(kind='bone-target', **detail, savedIndex=j, actual=actual[j]))
            elif target not in actual_targets:
                issues.append(dict(kind='missing-weighted-bone', **detail))
            else:
                unknown.append(dict(**detail, reason='weighted palette entry cannot be uniquely paired'))
        for j in saved_used:
            if j in paired or j >= len(actual) or actual[j] is None:
                continue
            detail = dict(savedIndex=j, name=saved_names[j], actual=actual[j])
            if actual[j] not in expected_targets and None not in expected_targets:
                issues.append(dict(kind='extra-weighted-bone', **detail))
            else:
                unknown.append(dict(**detail, reason='saved weighted palette entry cannot be uniquely paired'))
    for issue in issues:
        if 'savedIndex' in issue and saved_record.get('maxWeights') is not None:
            issue['maxSavedWeight'] = saved_record['maxWeights'][issue['savedIndex']]
        differences.append(dict(sourceId=renderer['id'], **issue))
    if unknown:
        unverified.append(dict(kind='bone-target', sourceId=renderer['id'], entries=unknown))
    status = 'different' if issues else 'unverified' if unknown else 'recovered' if recovered else 'matched'
    return dict(**layout, status=status)


def refine_hierarchy(rows, mapping, reverse, sources, source_children, slots, slot_children, generated, reserved):
    """Use identified parent and child branches, never the first duplicate name."""
    for row in sorted(rows, key=lambda r: len(r['sourcePath'])):
        sid = row['sourceId']
        source = sources[sid]
        parent = mapping.get(source['parent'])
        if (parent is None or row['status'] not in ('ambiguous', 'unmapped') or sid in reserved
                or row.get('reason') or len(row['candidates']) == 1):
            continue
        siblings = [c for c in source_children[source['parent']] if c['name'] == source['name']]
        candidates = [t for t in row['candidates'] if slots[t]['parent'] == parent]
        status = 'parent-path-candidate'
        if not row['candidates'] and len(siblings) == 1:
            # An instantiated FBX can keep a single identity wrapper with the
            # same name as its placement. Match only an original model child.
            root = sources[source['parent']]['originalSource']
            children = slot_children[parent]
            if (root['fileId'] != '-8679921383154817045' or not root['guid']
                    or root['guid'] != source['originalSource']['guid'] or len(children) != 1):
                continue
            wrapper = children[0]
            if (wrapper['id'] in reverse or wrapper['id'] in generated or wrapper['components']
                    or wrapper['path'][-1] != slots[parent]['path'][-1] or not wrapper['activeSelf']
                    or wrapper['localPosition'] != [0, 0, 0] or wrapper['localScale'] != [1, 1, 1]
                    or wrapper['localRotation'] != [0, 0, 0, 1]):
                continue
            candidates = [c['id'] for c in slot_children[wrapper['id']] if c['path'][-1] == source['name']]
            status = 'model-wrapper-candidate'
        if len(siblings) > 1:
            anchors = {slots[mapping[c['id']]]['parent'] for c in source_children[sid] if c['id'] in mapping}
            if len(anchors) != 1:
                continue
            candidates = [t for t in candidates if t in anchors]
            status = 'child-path-candidate'
        if len(candidates) != 1:
            continue
        target, = candidates
        if target in reverse or target in generated or target in reserved.values():
            continue
        row.update(target=target, status=status, converted=slots[target])
        mapping[sid] = target
        reverse[target] = sid


def indexed_skin_bones(rows, mapping, sources, source_children, slots, slot_children, generated, reserved):
    # For the skin comparison only, use an indexed path under an identified
    # parent when both sides have the same complete group of namesakes.
    # Never use this projection to assert that sibling order itself is correct.
    indexed = {}
    for row in sorted(rows, key=lambda r: len(r['sourcePath'])):
        sid = row['sourceId']
        if row['status'] != 'ambiguous' or row.get('reason') or sid in reserved:
            continue
        source = sources[sid]
        parent = mapping.get(source['parent'], indexed.get(source['parent']))
        if parent is None:
            continue
        siblings = [c for c in source_children[source['parent']] if c['name'] == source['name']]
        children = [c for c in slot_children[parent] if c['id'] not in generated and c['path'][-1] == source['name']]
        if len(siblings) != len(children) or not children or (len(siblings) == 1 and source['parent'] not in indexed):
            continue
        if [s['siblingIndex'] for s in siblings] != [c['siblingIndex'] for c in children]:
            continue
        if any(c['id'] not in row['candidates'] or mapping.get(s['id'], c['id']) != c['id']
               for s, c in zip(siblings, children)):
            continue
        target = children[siblings.index(source)]
        if (target['id'] not in mapping.values() and target['id'] not in reserved.values()
                and source['activeSelf'] == target['activeSelf']):
            indexed[sid] = target['id']
    return indexed


def setup_slots(slots, children, incoming, helpers):
    """Classify output-only setup slots after mapping. Never discard an entire rig branch."""
    support = set(helpers.values())
    engine = '[FrooxEngine]FrooxEngine.'
    roles = {engine + name for name in (
        'CommonAvatar.AvatarPoseNode', 'CommonAvatar.AvatarToolAnchor', 'CommonAvatar.EyeManager',
        'AvatarFacetAnchor', 'HeadHapticPointMapper', 'TorsoHapticPointMapper', 'TagHapticPointMapper',
        'LegHapticPointMapper', 'ArmHapticPointMapper')}
    assets = {engine + name for name in ('StaticMesh', 'StaticTexture2D', 'XiexeToonMaterial', 'PBS_RimSpecular',
                                         'UnlitMaterial', 'SphereMesh')}
    for sid, slot in slots.items():
        types = {c['type'] for c in slot['components']}
        if types & roles or (slot['path'][1:2] == ['Assets'] and types and types <= assets):
            support.add(sid)
        for ref in incoming.get(sid, []):
            kind, field = ref['type'], ref['field']
            if ((kind == engine + 'FinalIK.VRIKAvatar' and field.endswith('Proxy') and not types)
                    or (kind == engine + 'FinalIK.VRIK' and field == 'Solver.BoneReferences.root'
                        and slot['path'][1:] == ['CenteredRoot'])
                    or (kind == engine + 'CommonAvatar.AvatarVoiceRangeVisualizer' and field == 'VisualRoot')):
                support.add(sid)
    # Include empty asset folders only when all their children are known resources.
    for sid, slot in reversed(slots.items()):
        if (slot['path'][1:2] == ['Assets'] and not slot['components'] and children.get(sid)
                and all(c['id'] in support for c in children[sid])):
            support.add(sid)
    return support


def compare(unity, parser, converted, overrides=None, merge_trace=None):
    unity_compare.validate_snapshot(unity)
    require(unity['schemaVersion'] == 2, 'resolved v2 reference required')
    if parser is not None:
        unity_compare.validate_snapshot(parser)
        require(parser['schemaVersion'] == 2 and unity['prefabGuid'] == parser['prefabGuid'],
                'selected prefab or schema mismatch')
    slots = validate_structure(converted)
    parity = unity_compare.compare_report(unity, parser) if parser is not None else None
    before_diffs = parity["differences"] if parity else None
    parser_status = "unverified" if not parity else "matched" if parity["equal"] else "different" if before_diffs else "unverified"
    sources = {t['id']: t for t in unity['sections']['transforms']}
    source_paths = {}

    def source_path(sid):
        if sid not in source_paths:
            t = sources[sid]
            source_paths[sid] = source_path(t['parent']) + (t['name'],) if t['parent'] else ()
        return source_paths[sid]

    tagged = set(unity.get('editorOnlyTransforms', []))
    require(tagged <= sources.keys(), 'unknown EditorOnly transform')
    source_children = collections.defaultdict(list)
    for source in sources.values():
        if source['parent']:
            source_children[source['parent']].append(source)
    excluded = tagged.copy()
    pending = list(tagged)
    while pending:
        for child in source_children[pending.pop()]:
            if child['id'] not in excluded:
                excluded.add(child['id'])
                pending.append(child['id'])
    by_path = collections.defaultdict(list)
    for sid in sources:
        by_path[source_path(sid)].append(sid)
    slot_children = collections.defaultdict(list)
    for slot in slots.values():
        slot_children[slot['parent']].append(slot)

    def has_dynamic_field(slot):
        return any(c['type'].startswith('[FrooxEngine]FrooxEngine.DynamicField<') for c in slot['components'])

    suffixes = collections.defaultdict(list)
    generated_slots = set(converted.get('generatedRoots', ()))
    origins, added = evidence.import_evidence(merge_trace, converted['packageSha256'], slots)
    setup_roles = evidence.setup_roles(slots, slot_children, added)
    generated_slots.update(setup_roles)
    records, bound = evidence.prefab_bindings(parser if parser_status == 'matched' else None, origins, sources)
    selector_type = '[FrooxEngine]FrooxEngine.ValueField<string>'
    for slot in slots.values():
        if slot['parent'] in generated_slots or slot['id'] in generated_slots:
            generated_slots.add(slot['id'])
            continue
        chain = next((c for c in slot['components'] if c['type'] == '[FrooxEngine]FrooxEngine.DynamicBoneChain'), None)
        children = slot_children.get(slot['id'], ())
        if not children and [c['type'] for c in slot['components']] == ['[FrooxEngine]FrooxEngine.DynamicBoneSphereCollider']:
            generated_slots.add(slot['id'])
            continue
        if not chain or not any(c['type'] == selector_type for c in slot['components']):
            continue
        fields = {c['path'][-1] for c in children if has_dynamic_field(c)}
        if not fields:
            continue
        generated_slots.add(slot['id'])
        if 'Damping' in fields and fields.isdisjoint({'Stiffness', 'Gravity', 'SimulateTerminalBones'}):
            bones = {r['field']: r['target'] for r in chain['slotReferences'] if r['field'].startswith('Bones[')}
            tip = slots.get(bones.get('Bones[1].BoneSlot'))
            if (len(bones) == 2 and bones.get('Bones[0].BoneSlot') == slot['parent'] and tip
                    and tip['parent'] == slot['parent'] and tip['path'][-1] == 'Authored Endpoint'
                    and not tip['components'] and not slot_children.get(tip['id'])):
                generated_slots.add(tip['id'])
    rig, helpers = rig_helpers(slots)
    for slot in slots.values():
        if slot['id'] in generated_slots:
            continue
        for length in range(1, len(slot['path'])):
            suffixes[tuple(slot['path'][-length:])].append(slot['id'])
        ancestor = slot['id']
        while ancestor:
            if ancestor in helpers:
                index = len(slots[helpers[ancestor]]['path']) - 1
                path = slot['path'][:index] + slot['path'][index + 1:]
                for start in range(1, index):
                    suffixes[tuple(path[start:])].append(slot['id'])
            ancestor = slots[ancestor]['parent']
    overrides = overrides or {}
    require(isinstance(overrides, dict) and all(k in sources and v in slots for k, v in overrides.items()),
            'mapping must contain source transform ID -> converted slot ID')
    require(len(set(overrides.values())) == len(overrides), 'mapping must be one-to-one')
    mapping, rows = {}, []
    for sid, source in sources.items():
        path = source_path(sid)
        candidates = suffixes.get(path, []) if path else []
        explicit = sid in overrides
        if sid in excluded:
            target, status = None, 'excluded'
        elif explicit:
            target, status = overrides[sid], 'explicit'
        elif bound.get(sid) in candidates:
            target, status = bound[sid], 'prefab-identity'
        elif len(candidates) == 1 and len(by_path[path]) == 1:
            target, status = candidates[0], 'unique-path-candidate'
        else:
            target, status = None, 'ambiguous' if candidates else 'unmapped'
        if target:
            mapping[sid] = target
        rows.append({'sourceId': sid, 'sourcePath': list(path), 'status': status,
                     'target': target, 'candidates': candidates,
                     'source': source, 'converted': slots[target] if target else None})
    # A reviewed explicit assignment can conflict with a name candidate. Do not silently pick either.
    targets = collections.Counter(mapping.values())
    targets.update(overrides[sid] for sid in excluded if sid in overrides)
    for row in rows:
        if row['target'] and targets[row['target']] > 1:
            mapping.pop(row['sourceId'])
            row.update(status='ambiguous', target=None, converted=None)
    # A merged accessory collider can occupy the path of a discarded body collider.
    # A zero local offset is invariant to a change of units or axis conventions.
    # Leave identity unresolved if the saved offset fits the other collider alone.
    collider_owners = {c['transform'] for c in unity['sections']['colliders']}
    def at_parent_origin(v):
        return all(abs(n) <= 1e-6 for n in (v.values() if isinstance(v, dict) else v))

    def competing_collider(sid, target):
        if (sid not in collider_owners or len(source_path(sid)) < 2
                or at_parent_origin(sources[sid]['localPosition']) or not at_parent_origin(slots[target]['localPosition'])):
            return False
        return any(other not in mapping and other not in excluded and source_path(other)[-2:] == source_path(sid)[-2:]
                   and at_parent_origin(sources[other]['localPosition']) for other in collider_owners)

    for row in rows:
        sid = row['sourceId']
        if row['status'] == 'unique-path-candidate' and competing_collider(sid, row['target']):
            del mapping[sid]
            row.update(status='ambiguous', target=None, converted=None, reason='competing collider at the parent origin')
    reverse = {target: source for source, target in mapping.items()}
    hips = rig.get('Hips')
    root_name = sources['r']['name']
    saved_name = slots['r']['path'][0]
    # Unity may number the selected instance while the capture names its prefab.
    # Require a complete, distinct set of top-level branches and both rig anchors.
    numbered = (re.fullmatch(re.escape(root_name) + r' [1-9][0-9]*', saved_name)
                and rig.get('Head') in reverse and rig['Head'] != hips and len(source_children['r']) >= 2
                and all(c['id'] in mapping and slots[mapping[c['id']]]['path'][1:-1] == ['CenteredRoot']
                        for c in source_children['r']))
    if (hips in reverse and 'r' not in overrides and 'r' not in overrides.values() and
            'r' not in excluded and (root_name == saved_name or numbered) and
            slots[hips]['path'][1:2] == ['CenteredRoot']):
        root = next(r for r in rows if r['sourceId'] == 'r')
        root.update(target='r', converted=slots['r'], status='rig-root-candidate', candidates=['r'])
        mapping['r'] = reverse['r'] = 'r'
    # A top-level mesh can share a name with a bone. Only disambiguate if every
    # other candidate is already under a different identified source branch.
    if 'r' in mapping:
        identified = reverse.copy()
        for row in rows:
            path = tuple(row['sourcePath'])
            if (len(path) != 1 or len(by_path[path]) != 1 or row['status'] != 'ambiguous'
                    or row['sourceId'] in overrides or len(row['candidates']) < 2):
                continue
            direct = []
            for target in row['candidates']:
                ancestor = target
                while ancestor and ancestor not in identified:
                    ancestor = slots[ancestor]['parent']
                if ancestor == mapping['r'] and target not in overrides.values():
                    direct.append(target)
            if len(direct) == 1:
                target = direct[0]
                row.update(target=target, converted=slots[target], status='root-child-candidate')
                mapping[row['sourceId']] = target
                reverse[target] = row['sourceId']
    refine_hierarchy(rows, mapping, reverse, sources, source_children, slots, slot_children, generated_slots, overrides)
    transform_rows = {row['sourceId']: row for row in rows}
    indexed = indexed_skin_bones(rows, mapping, sources, source_children, slots, slot_children, generated_slots, overrides)
    # An inferred hierarchy root is not a reviewed basis for world-space measurements.
    sphere_mapping = {target: sid for target, sid in reverse.items() if sid != 'r' or 'r' in overrides}
    merged = merged_bone_candidates(rows, mapping, hips, slots, generated_slots)
    live_collider_ids = {cid for pb in unity['sections']['physBones'] if pb.get('activeInHierarchy')
                         and pb.get('enabled') and pb['transform'] not in excluded for cid in pb['colliders']}
    live_colliders = {c['transform'] for c in unity['sections']['colliders'] if c['id'] in live_collider_ids
                      and c['enabled'] and c['activeInHierarchy'] and c['transform'] not in excluded}
    differences, unverified = [], []
    tracked = merge_tracking.resolve(merge_trace, converted['packageSha256'], transform_rows,
                                     unity['sections']['renderers'], mapping, slots, generated_slots,
                                     excluded, helpers, parser_status, differences, unverified)
    tracked_targets = {sid: e['target'] for sid, e in tracked.items()}
    placements = tracked_targets | mapping
    for sid in bound.keys() & placements.keys():
        if bound[sid] != placements[sid] and sid not in overrides:
            differences.append(dict(kind='prefab-identity', sourceId=sid, expected=bound[sid], actual=placements[sid]))
    absorbed = {sid for sid, e in tracked.items() if e['action'] == 'merged'}
    for sid, entry in tracked.items():
        row = transform_rows[sid]
        row['mergeTraceIndex'] = entry['index']
        if not row['target']:
            row.update(status='traced', traceTarget=entry['target'])
    retained_editor_only = {}
    ambiguous_editor_only = set()
    for row in rows:
        if row['status'] != 'excluded':
            continue
        sid = row['sourceId']
        row['reason'] = 'EditorOnly hierarchy'
        if sid in overrides:
            candidates = [overrides[sid]]
        else:
            # A suffix can also occur under a different, already identified Unity
            # branch. Only consider slots below the same nearest mapped ancestor.
            parent = sources[sid]['parent']
            while parent and parent not in mapping:
                parent = sources[parent]['parent']
            candidates = []
            for target in row['candidates']:
                ancestor = target
                while ancestor and ancestor not in reverse:
                    ancestor = slots[ancestor]['parent']
                if target not in reverse and ancestor == mapping.get(parent):
                    candidates.append(target)
        row['candidates'] = candidates
        if candidates:
            detail = dict(kind='editor-only-transform', sourceId=sid, candidates=candidates)
            unique = len(candidates) == 1 and len(by_path[source_path(sid)]) == 1
            if sid not in overrides and unique and competing_collider(sid, candidates[0]):
                target = candidates[0]
                # An active accessory can merge its collider into the exact path
                # vacated by a disabled EditorOnly collider. Require evidence
                # from the accessory's live physics and rig hierarchy.
                live = [other for other in live_colliders if other in merged and merged[other][1] == target
                        and not merged[other][2] and not merged[other][3]
                        and at_parent_origin(sources[other]['localPosition'])]
                if (len(live) == 1 and not sources[sid]['activeInHierarchy'] and slots[target]['activeInHierarchy']
                        and not sources[sid]['activeSelf'] and slots[target]['activeSelf']):
                    row.update(reason='EditorOnly path reused by live merged collider', mergedCollider=live[0])
                    continue
                row['reason'] = detail['reason'] = 'competing collider at the parent origin'
                unique = False
            if sid in overrides or unique:
                differences.append(detail)
                retained_editor_only[sid] = candidates[0]
                row.update(status='unexpected', target=candidates[0], converted=slots[candidates[0]])
            else:
                unverified.append(detail)
                row['status'] = 'ambiguous'
                ambiguous_editor_only.add(sid)
    for sid, target in mapping.items():
        source, slot = sources[sid], slots[target]
        for field in ('activeSelf', 'activeInHierarchy'):
            if source[field] != slot[field]:
                differences.append({'kind': field, 'sourceId': sid, 'target': target,
                                    'expected': source[field], 'actual': slot[field]})
        parent = slot['parent']
        while parent and parent not in reverse:
            parent = slots[parent]['parent']
        expected_parent = source['parent']
        if expected_parent in mapping:
            if parent != mapping[expected_parent]:
                differences.append({'kind': 'parent', 'sourceId': sid, 'target': target,
                                    'expected': mapping[expected_parent], 'actual': parent})
        elif expected_parent:
            unverified.append({'kind': 'parent', 'sourceId': sid, 'reason': 'source parent is unmapped'})
    empty_meshes = set(unity.get('emptyMeshRenderers', []))
    require(empty_meshes <= {r['id'] for r in unity['sections']['renderers']}, 'unknown empty mesh renderer')
    exclusions = {}
    for renderer in unity['sections']['renderers']:
        mesh = renderer['mesh']
        if not mesh.get('guid') and mesh.get('fileId') == '0':
            exclusions[renderer['id']] = 'empty Unity mesh reference'
        elif renderer['id'] in empty_meshes:
            exclusions[renderer['id']] = 'Unity mesh has no geometry'
    projected = evidence.source_projections(unity, parser, records, bound, transform_rows, source_children, slots,
                                             placements, tracked, excluded, exclusions, differences, unverified)
    # Compare source siblings by their positions below the mapped source parent.
    # Helper slots may intervene; their indices are part of the ordering path.
    # Missing children must not turn a partial match into a successful group.
    sibling_orders = []
    for parent, children in source_children.items():
        children = [child for child in children if child['id'] not in excluded]
        if len(children) < 2:
            continue
        expected = [c['id'] for c in sorted(children, key=lambda c: c['siblingIndex'])]
        row = {'sourceParent': parent, 'expected': expected, 'status': 'unverified'}
        sibling_orders.append(row)
        omitted = {i: projected[i]['role'] for i in expected if i in projected}
        for i in expected:
            if i in absorbed:
                omitted[i] = 'merged'
            elif (i in tracked and tracked[i]['action'] == 'proxy'
                  and slots[placements[i]]['parent'] != placements.get(parent)):
                omitted[i] = 'relocated'
        if omitted:
            expected = [i for i in expected if i not in omitted]
            row.update(projectedOut=omitted, expected=expected)
            if not expected:
                row.update(status='not-applicable', reason='fewer than two independent siblings')
                continue
        positions = {}
        if parent in placements:
            for child in expected:
                if child not in placements or child in absorbed:
                    continue
                target, indices = placements[child], []
                while target and target != placements[parent]:
                    indices.append(slots[target]['siblingIndex'])
                    target = slots[target]['parent']
                    if target in reverse and target != placements[parent]:
                        break
                if target == placements[parent] and indices:
                    positions[child] = tuple(reversed(indices))
        actual = sorted(positions, key=positions.get)
        if len(positions) != len(expected):
            if len(positions) >= 2:
                subset = [child for child in expected if child in positions]
                row.update(comparedChildren=len(positions), partialOrder='matched' if actual == subset else 'different')
                if actual != subset:
                    differences.append(dict(kind='sibling-order', sourceParent=parent, partial=True,
                                            expected=subset, actual=actual))
            if parent not in placements:
                row['reason'] = 'source parent has no unique slot'
            else:
                row['reason'] = 'some children lack a unique slot below this parent'
                row['unverifiedChildren'] = [child for child in expected if child not in positions]
            unverified.append({'kind': 'sibling-order', **row})
            continue
        if len(expected) == 1:
            row.update(actual=actual, status='not-applicable', reason='only one independent sibling')
            continue
        row.update(actual=actual, status='matched' if actual == expected else 'different')
        if actual != expected:
            differences.append({'kind': 'sibling-order', **row})
    renderer_rows = []
    sizes = {}
    source_skins = {r['id'] for r in unity['sections']['renderers'] if r['type'] == 'UnityEngine.SkinnedMeshRenderer'}
    initial_pose = unity.get('initialPoseWeights', {})
    animator_pose = parser.get('animatorInitialPose', {}) if parser_status == 'matched' else {}
    require(isinstance(animator_pose, dict) and animator_pose.keys() <= source_skins, 'unknown animator pose renderer')
    require(isinstance(initial_pose, dict) and initial_pose.keys() <= source_skins, 'unknown initial pose renderer')
    for size in unity.get('skinSizes', []):
        require(isinstance(size, dict) and size.get('rendererId') in source_skins and
                size['rendererId'] not in sizes, 'unknown or duplicate skin size record')
        sizes[size['rendererId']] = size
    skin_counts = collections.Counter()
    palettes = {}
    for record in unity.get('skinBindings', []):
        require(isinstance(record, dict) and record.get('rendererId') in source_skins and
                record['rendererId'] not in palettes, 'unknown or duplicate skin binding record')
        palettes[record['rendererId']] = record
    supported_renderers = {'UnityEngine.MeshRenderer': '[FrooxEngine]FrooxEngine.MeshRenderer',
                           'UnityEngine.SkinnedMeshRenderer': '[FrooxEngine]FrooxEngine.SkinnedMeshRenderer'}
    expected_counts = collections.Counter((r['transform'], supported_renderers[r['type']])
                                          for r in unity['sections']['renderers'] if r['type'] in supported_renderers)
    optional_counts = collections.Counter((r['transform'], supported_renderers[r['type']])
                                          for r in unity['sections']['renderers'] if r['id'] in exclusions and r['type'] in supported_renderers)
    renderer_slots = {}
    for sid, target in (mapping | retained_editor_only).items():
        for kind in supported_renderers.values():
            count = expected_counts[sid, kind]
            owner = slots[target]
            if count == 1 and not any(c['type'] == kind for c in owner['components']):
                # An imported FBX can keep its same-named mesh directly below the
                # prefab object or under RootNode. Never claim another mapped object.
                candidates = [s for s in slot_children[target] if s['id'] not in reverse]
                wrappers = [s for s in candidates if s['path'][-1] == 'RootNode']
                candidates.extend(s for w in wrappers for s in slot_children[w['id']] if s['id'] not in reverse)
                matches = [s for s in candidates if s['path'][-1] == sources[sid]['name']
                           and s['activeInHierarchy'] == owner['activeInHierarchy']
                           and any(c['type'] == kind for c in s['components'])]
                competing = any(r['transform'] not in excluded and sources[r['transform']]['parent'] == sid and
                                sources[r['transform']]['name'] == sources[sid]['name'] and
                                supported_renderers.get(r['type']) == kind for r in unity['sections']['renderers'])
                if len(matches) == 1 and not competing:
                    owner = matches[0]
            renderer_slots[sid, kind] = owner['id']
            saved_ids = [c['id'] for c in owner['components'] if c['type'] == kind]
            if sid not in excluded and not count - optional_counts[sid, kind] <= len(saved_ids) <= count:
                differences.append({'kind': 'renderer-count', 'sourceId': sid, 'target': target, 'type': kind,
                                    'expected': count, 'actual': len(saved_ids), 'convertedComponents': saved_ids})
    for renderer in unity['sections']['renderers']:
        kind = supported_renderers.get(renderer['type'])
        target = renderer_slots.get((renderer['transform'], kind), mapping.get(renderer['transform']))
        candidates = [c for c in slots[target]['components'] if c['type'] == kind] if target else []
        unique_pair = len(candidates) == 1 and expected_counts[renderer['transform'], kind] == 1
        row = {'sourceId': renderer['id'], 'targetSlot': target, 'sourceBones': renderer.get('bones'),
               'sourceRootBone': renderer.get('rootBone'), 'status': 'unverified'}
        renderer_rows.append(row)
        if renderer['transform'] in excluded:
            row.update(status='excluded', reason='EditorOnly hierarchy')
            if candidates:
                row.update(status='unexpected')
                differences.append(dict(kind='editor-only-renderer', sourceId=renderer['id'], target=target))
            elif renderer['transform'] in ambiguous_editor_only:
                row.update(status='unverified', reason='ambiguous EditorOnly slot')
            continue
        empty_reason = exclusions.get(renderer['id'])
        if empty_reason and not candidates and (target or not transform_rows[renderer['transform']]['candidates']):
            row.update(status='excluded', reason=empty_reason)
            continue
        record = palettes.get(renderer['id'])
        palette = weighted_palette(record)
        recovered = shifted_skin_targets(renderer, palette, sources) if palette and parser_status == 'matched' else {}
        if renderer['id'] in source_skins and not empty_reason:
            saved = (candidates[0].get('skinSize') if unique_pair else
                     {'reason': 'renderer missing or ambiguous on mapped slot'})
            reference = sizes.get(renderer['id'])
            scale = compare_skin_size(reference, saved)
            if recovered and reference and reference.get('reason') == 'missing weighted bone':
                repaired = skin_reference.recovered_skin_size(parser, renderer, palette, recovered, sources)
                if repaired:
                    scale = compare_skin_size(repaired, saved)
                    scale.update(unityReason=reference['reason'], sizeReference='fbx-unity-pose',
                                 referenceSizeMeters=scale.pop('unitySizeMeters'), unitySizeMeters=None,
                                 weightedVertices=repaired['weightedVertices'])
            if (unique_pair and not renderer['bones'] and candidates[0]['bones'] == []
                    and palette == ([], [])
                    and weighted_palette((saved or {}).get('bindings')) == ([], [])
                    and scale.get('unityReason') == 'missing vertex weights'
                    and scale.get('convertedReason') == 'no bone bindings'):
                scale.update(status='not-applicable', reason='no weighted vertices on either side')
            row['skinScale'] = scale
            skin_counts[scale['status']] += 1
            issue = {'kind': 'skin-scale', 'sourceId': renderer['id'], 'path': renderer['path'],
                     'target': target, **scale}
            if scale['status'] == 'unverified':
                unverified.append(issue)
            elif scale['status'] in ('expanded', 'shrunk'):
                differences.append(issue)
        if not unique_pair:
            row.update(reason='renderer missing or ambiguous on mapped slot', candidateCount=len(candidates))
            unverified.append({'kind': 'renderer', **row})
            continue
        component = candidates[0]
        row.update(targetComponent=component['id'], convertedBones=component['bones'], status='compared')
        sphere_mesh = renderer['type'] == 'UnityEngine.MeshRenderer' and renderer['mesh'] == {
            'guid': '0000000000000000e000000000000000', 'fileId': '10207'}
        check_geometry = renderer['type'] == 'UnityEngine.MeshRenderer' or 'emptyMeshRenderers' in unity
        if empty_reason or (check_geometry and not sphere_mesh):
            drawn = component.get('hasGeometry')
            # Earlier dumps can still prove that a SphereMesh is assigned.
            radius = component.get('sphereRadius')
            if radius is not None:
                require(type(radius) in (int, float) and math.isfinite(radius) and drawn is not False,
                        'invalid saved sphere geometry')
                drawn = True
            expected = False if empty_reason else True if 'emptyMeshRenderers' in unity else None
            status = 'unverified' if drawn is None or expected is None else 'matched' if drawn == expected else 'different'
            row.update(geometryStatus=status)
            if empty_reason:
                row['reason'] = empty_reason
            if status != 'matched':
                issues = differences if status == 'different' else unverified
                issues.append(dict(kind='empty-renderer-geometry' if empty_reason else 'renderer-geometry',
                                   sourceId=renderer['id'], targetComponent=component['id'], unityReason=empty_reason,
                                   unityHasGeometry=expected, savedHasGeometry=drawn))
        if sphere_mesh:
            sphere = compare_sphere(sources, renderer['transform'], slots, target, component, sphere_mapping)
            row['sphere'] = sphere
            if sphere['status'] != 'matched':
                issues = differences if sphere['status'] == 'different' else unverified
                issues.append(dict(kind='builtin-sphere', sourceId=renderer['id'], **sphere))
        if component['bones'] is not None:
            shape_names = component.get('blendShapeNames')
            source_shapes = renderer['blendShapes']
            weights = component['blendShapeWeights']
            if shape_names is None:
                if weights or source_shapes:
                    unverified.append(dict(kind='blend-shapes', sourceId=renderer['id'], reason='saved channel names missing'))
            elif shape_names != [s['name'] for s in source_shapes] or len(weights) != len(source_shapes):
                differences.append(dict(kind='blend-shape-channels', sourceId=renderer['id'],
                                        unity=[s['name'] for s in source_shapes], saved=shape_names, weights=len(weights)))
            else:
                neutral = initial_pose.get(renderer['id'], {})
                authored = animator_pose.get(renderer['id'], {})
                require(isinstance(authored, dict) and set(authored).issubset(shape_names) and
                        all(type(v) in (int, float) and math.isfinite(v) for v in authored.values()),
                        'invalid animator initial pose weights')
                if authored:
                    row['animatorInitialPose'] = authored
                require(isinstance(neutral, dict) and set(neutral).issubset(shape_names) and all(type(v) in (int, float) and math.isfinite(v)
                        for v in neutral.values()), 'invalid evaluated initial pose weights')
                for shape, weight in zip(source_shapes, weights):
                    name = shape['name']
                    expected = neutral.get(name, authored.get(name, shape['weight'] / 100))
                    if abs(weight - expected) > 1e-5:
                        differences.append(dict(kind='blend-shape-weight', sourceId=renderer['id'], shape=name,
                                                expected=expected, actual=weight, evaluatedNeutral=name in neutral or name in authored))
            row['boneTargets'] = compare_bone_targets(renderer, component, record,
                                                      placements, differences, unverified, merged=merged,
                                                      recovered=recovered, indexed=indexed if palette else None,
                                                      empty_geometry=bool(empty_reason) and row.get('geometryStatus') == 'matched')
    incoming = collections.defaultdict(list)
    unresolved = []
    for slot in slots.values():
        for component in slot['components']:
            for ref in component['slotReferences']:
                incoming[ref['target']].append({'slot': slot['id'], 'component': component['id'],
                                                'type': component['type'], 'field': ref['field']})
            invalid_refs = [(i, ref) for i, ref in enumerate(component['bones'] or []) if ref['status'] != 'resolved']
            if invalid_refs:
                palette = weighted_palette((component.get('skinSize') or {}).get('bindings'))
                used = set(palette[1]) if palette else None
                unresolved.extend({'component': component['id'], 'index': i,
                                   'weighted': i in used if used is not None else None, **ref} for i, ref in invalid_refs)
            for bone, ref in (component['rigBones'] or {}).items():
                if ref['status'] != 'resolved':
                    unresolved.append({'component': component['id'], 'bone': bone, **ref})
    source_names = collections.defaultdict(list)
    for sid, source in sources.items():
        source_names[source['name']].append(sid)
    traced_slots = set(tracked_targets.values()) - reverse.keys()
    support = (generated_slots | setup_slots(slots, slot_children, incoming, helpers)) - reverse.keys() - traced_slots
    paired_slots = {r['targetSlot'] for r in renderer_rows if 'targetComponent' in r} - reverse.keys() - traced_slots
    containers = evidence.model_containers(slots, slot_children, incoming, origins,
                                           support | reverse.keys() | traced_slots | paired_slots)
    attributed = paired_slots | containers.keys()
    extras = [{'id': s['id'], 'parent': s['parent'], 'path': s['path'],
               'componentTypes': [c['type'] for c in s['components']], 'referencedBy': incoming[s['id']],
               'sameNameSourceIds': source_names[s['path'][-1]]}
              for s in slots.values() if s['id'] not in reverse and s['id'] not in support
              and s['id'] not in traced_slots and s['id'] not in attributed]
    extra_ids = {s['id'] for s in extras}
    branches, groups = [], collections.defaultdict(list)
    for extra in extras:
        root = extra['id']
        while slots[root]['parent'] in extra_ids:
            root = slots[root]['parent']
        groups[root].append(extra)
    for root, descendants in groups.items():
        extra = slots[root]
        branches.append({'id': extra['id'], 'path': extra['path'], 'unmappedSlotCount': len(descendants),
                         'referencedSlotCount': sum(bool(s['referencedBy']) for s in descendants),
                         'componentCounts': dict(collections.Counter(t for s in descendants for t in s['componentTypes']))})
    merged_states = collections.defaultdict(set)
    for renderer in renderer_rows:
        for bone in renderer.get('boneTargets', {}).get('mergedCandidates', []):
            merged_states[bone['sourceBone']].add(bone['status'])
    merged_sources = {sid: merged[sid][1] for sid, states in merged_states.items() if states == {'matched'}}
    unmatched_sources = [r for r in rows if r['target'] is None and r['sourceId'] not in excluded
                         and r['sourceId'] not in merged_sources and r['sourceId'] not in tracked
                         and r['sourceId'] not in projected]
    paired = {r['sourceId']: r['targetComponent'] for r in renderer_rows if 'targetComponent' in r}
    visemes = compare_visemes(unity, converted, slots, rows, paired, excluded)
    if visemes['status'] == 'different':
        differences.append({'kind': 'viseme-bindings', **visemes})
    elif visemes['status'] == 'unverified' and 'lipSync' in unity:
        unverified.append({'kind': 'viseme-bindings', **visemes})
    incomplete = (parser_status != 'matched' or unverified or extras or unmatched_sources
                  or any(r.get('weighted') is not False for r in unresolved))
    bone_counts = collections.Counter(r['boneTargets']['status'] if 'boneTargets' in r else
                                     'excluded' if r['status'] == 'excluded' else 'unpaired'
                                     for r in renderer_rows if r['sourceId'] in source_skins)
    merged_counts = collections.Counter(b['status'] for r in renderer_rows
                                        for b in r.get('boneTargets', {}).get('mergedCandidates', []))
    return {'format': 'resopon.structure-comparison', 'schemaVersion': 1,
            'status': 'needs-review' if differences else 'no-differences' if incomplete else 'matched-covered-fields',
            'parserParity': {'status': parser_status, 'differences': before_diffs,
                             'blinkComparison': parity['blinkComparison'] if parity else {'status': 'not-run'}},
            'visemes': visemes,
            'summary': {'visemeStatus': visemes['status'], 'skinScale': dict(skin_counts), 'boneTargets': dict(bone_counts),
                        'mergedBoneTargets': dict(merged_counts),
                        'unityTransforms': len(sources), 'convertedSlots': len(slots),
                        'mappingCandidates': len(mapping), 'unmappedSources': len(unmatched_sources),
                        'mergedSources': len(merged_sources),
                        'tracedSources': len(tracked), 'tracedSlots': len(traced_slots),
                        'projectedSources': len(projected), 'modelContainers': len(containers),
                        'colliderProjections': dict(collections.Counter(
                            c['projection'] for p in projected.values() for c in p.get('colliders', []))),
                        'separateRendererSlots': len(paired_slots),
                        'traceActions': dict(collections.Counter(e['action'] for e in tracked.values())),
                        'partialSiblingOrders': sum('partialOrder' in group for group in sibling_orders),
                        'unmappedSlots': len(extras), 'generatedSlots': len(support), 'differences': len(differences),
                        'unverified': len(unverified), 'unresolvedOrNullBones': len(unresolved)},
            'limitations': ['Name paths alone cannot distinguish duplicate transforms.',
                            'Local TRS is captured but not compared across different coordinate spaces/parents.',
                            'Weighted bone targets are compared. Per-vertex weights, bind poses, rootBone equivalence, physics behavior and visuals are unverified.',
                            'The collider breakdown covers owners without independent slots.',
                            'Extra slots can be required converter support; do not delete based on this report alone.'],
            'transforms': rows, 'siblingOrders': sibling_orders, 'renderers': renderer_rows,
            'differences': differences, 'unverified': unverified,
            'mergedSources': merged_sources, 'generatedSlots': [i for i in slots if i in support],
            'mergeTrace': tracked, 'tracedSlots': sorted(traced_slots),
            'projections': projected, 'modelContainers': containers, 'setupRoles': setup_roles,
            'separateRendererSlots': sorted(paired_slots),
            'unmappedSlots': extras, 'unmappedSubtrees': branches, 'unresolvedOrNullBones': unresolved}


def read_merge_capture(record):
    if 'mergeTracePath' not in record and 'mergeTraceSha256' not in record:
        return None
    require(record.get('mergeTracePath') and record.get('mergeTraceSha256'), 'incomplete merge trace evidence')
    return read_capture(record['mergeTracePath'], expected_digest=record['mergeTraceSha256'], label='Merge trace')


def compare_captures(unity, parser, converted, mapping_path=None, initial_pose_path=None, trace=None):
    inputs = {'unity': unity.evidence(), 'converted': converted.evidence()}
    if parser is not None:
        inputs['parser'] = parser.evidence()
    source = unity.data
    overrides = None
    if mapping_path is not None:
        mapping = read_capture(mapping_path)
        require(mapping.data['unitySha256'] == unity.digest and
                mapping.data['packageSha256'] == converted.data['packageSha256'], 'stale mapping hashes')
        overrides = mapping.data['transforms']
        require(isinstance(overrides, dict), 'mapping transforms must be an object')
        require(sha256(mapping_path) == mapping.digest, 'mapping changed during comparison')
        inputs['mapping'] = mapping.evidence()
    if initial_pose_path is not None:
        pose = read_capture(initial_pose_path)
        require(pose.data['unitySha256'] == unity.digest and sha256(initial_pose_path) == pose.digest,
                'stale initial pose evidence')
        source = dict(source, initialPoseWeights=pose.data['initialPoseWeights'])
        inputs['initialPose'] = pose.evidence()
    report = compare(source, parser.data if parser is not None else None, converted.data, overrides,
                     trace.data if trace else None)
    if trace:
        require(sha256(trace.path) == trace.digest, 'merge trace changed during comparison')
        inputs['mergeTrace'] = trace.evidence()
    report.update(inputs=inputs, packageSha256=converted.data['packageSha256'])
    return report


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('unity', type=Path)
    ap.add_argument('parser', type=Path, nargs='?', help='optional pre-conversion snapshot')
    ap.add_argument('converted', type=Path)
    ap.add_argument('--report', type=Path, required=True)
    ap.add_argument('--mapping', type=Path, help='reviewed mapping bound to unitySha256 and packageSha256')
    ap.add_argument('--merge-trace', type=Path, help='conversion trace bound to the saved package')
    ap.add_argument('--initial-pose', type=Path, help='source neutral weights by renderer ID and channel, bound to unitySha256')
    args = ap.parse_args(argv)
    try:
        unity = read_capture(args.unity, unity_compare.parse_snapshot)
        parser = read_capture(args.parser, unity_compare.parse_snapshot) if args.parser else None
        converted = read_capture(args.converted)
        report = compare_captures(unity, parser, converted, args.mapping, args.initial_pose,
                                  read_capture(args.merge_trace) if args.merge_trace else None)
        with args.report.open('x', encoding='utf-8') as stream:
            json.dump(report, stream, ensure_ascii=False, indent=2, allow_nan=False)
        print(json.dumps(report['summary']))
        return 0 if report['status'] == 'matched-covered-fields' else 1
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(str(error), file=sys.stderr)
        return 2


if __name__ == '__main__':
    sys.exit(main())
