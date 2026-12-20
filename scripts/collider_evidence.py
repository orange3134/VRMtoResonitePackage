from collections import Counter, defaultdict
import math
import struct


def _float(value):
    try:
        return struct.unpack('f', struct.pack('f', value))[0]
    except OverflowError as exc:
        raise ValueError('collider value exceeds float32 range') from exc


def _shape(raw):
    if not isinstance(raw, dict) or type(raw.get('shapeType')) is not int or type(raw.get('insideBounds')) is not bool:
        raise ValueError('invalid parser collider shape')
    for field, count in (('position', 3), ('axis', 3), ('radius', 1), ('height', 1)):
        values = raw.get(field) if count == 3 else [raw.get(field)]
        if (not isinstance(values, list) or len(values) != count or
                any(type(v) not in (float, int) or not abs(v) <= 3.403e38 for v in values)):
            raise ValueError('invalid parser collider ' + field)
    if raw['insideBounds']:
        return 'unsupported-inside-bounds', None
    if raw['shapeType'] == 2:
        return 'unsupported-plane', None
    if raw['shapeType'] not in (0, 1):
        return 'unsupported-shape', None
    radius = _float(raw['radius']) if raw['radius'] > 0 else _float(.001)
    if not radius:
        raise ValueError('collider radius underflows float32')
    height = _float(raw['height']) if raw['shapeType'] == 1 and raw['height'] > 0 else 0
    axis = tuple(raw['axis']) if height else (0, 0, 0)
    return 'capsule' if height else 'sphere', (tuple(raw['position']), axis, radius, height)


def _capsule_count(height, radius):
    return 1 + math.ceil(min(255, _float(max(0, _float(height - radius)) / radius)))


def _spheres(geometry):
    center, axis, radius, height = geometry
    yield center, radius
    if height:
        count = _capsule_count(height, radius)
        for i in range(1, count):
            yield tuple(c + a * height * (i / count - .5) for c, a in zip(center, axis)), radius


def _geometric_world_scale(nodes, node):
    result = 1
    while node:
        scale = nodes[node]['localScale']
        result *= abs(math.prod(scale.values() if isinstance(scale, dict) else scale))
        node = nodes[node]['parent']
    return result ** (1 / 3)


def _ordered_spheres(groups):
    expected = []
    for (target, geometry), indices in groups.items():
        for position, radius in _spheres(geometry):
            indices.append(len(expected))
            expected.append((target, position, radius))
    return expected


def _index(slots):
    chains, spheres = defaultdict(list), {}
    for slot in slots.values():
        for component in slot['components']:
            if component['type'] == '[FrooxEngine]FrooxEngine.DynamicBoneChain':
                chains[slot['parent']].append((slot, component))
            elif component['type'] == '[FrooxEngine]FrooxEngine.DynamicBoneSphereCollider':
                raw = (component.get('physics') or {}).get('serializedId')
                if raw is None:
                    continue
                if not isinstance(raw, str) or raw in spheres:
                    raise ValueError('invalid or duplicate collider component ID')
                spheres[raw] = slot, component
    return chains, spheres


def compare(unity, parser, slots, placements, excluded, owner_ids, differences, unverified):
    """Only return owners whose entire collider projection is accounted for.

    The caller checks parser parity and any other roles of the owner. An unsupported
    shape is reported as such even when the remaining StaticColliders match.
    """
    sections = unity['sections']
    transforms = {t['id']: t for t in sections['transforms']}
    colliders = {c['id']: c for c in sections['colliders']}
    owners, references = defaultdict(list), defaultdict(list)
    for cid, c in colliders.items():
        if c['transform'] in owner_ids and c['transform'] not in excluded:
            owners[c['transform']].append(cid)
    if not owners:
        return {}
    for bone in sections['physBones']:
        for cid in dict.fromkeys(bone['colliders']):
            references[cid].append(bone)
    chains, spheres = _index(slots)
    source_counts = Counter(placements.get(bone['root']) for bone in sections['physBones']
                            if bone['transform'] not in excluded)
    shapes = (parser or {}).get('colliderShapes', {})
    if not isinstance(shapes, dict) or shapes.keys() - colliders.keys():
        raise ValueError('invalid collider shape index')
    projected = {cid: _shape(shape) for cid, shape in shapes.items()}
    checked = {}

    def check_chain(bone):
        record = dict(kind='collider-chain', physBone=bone['id'], root=bone['root'])
        def fail(reason, different=False):
            (differences if different else unverified).append(dict(record, reason=reason))

        root = placements.get(bone['root'])
        if not root:
            return fail('unmapped PhysBone root')
        matches = chains[root]
        if len(matches) != 1 or source_counts[root] != 1:
            return fail('missing or ambiguous DynamicBoneChain')
        controller, chain = matches[0]
        record.update(target=root, chain=chain['id'])
        active = bone['enabled'] and bone['activeInHierarchy'] and transforms[bone['root']]['activeInHierarchy']
        if active != (controller['activeInHierarchy'] and chain['enabled']):
            return fail('chain activity differs', True)
        bones = [r['target'] for r in chain['slotReferences']
                 if r['field'].startswith('Bones[') and r['field'].endswith('].BoneSlot')]
        if not bones or any(target != root and not target.startswith(root + '/') for target in bones):
            return fail('missing or misplaced chain bones')
        refs = (chain.get('physics') or {}).get('staticColliders')
        if not isinstance(refs, list):
            return fail('missing saved StaticColliders evidence')
        if any(not isinstance(r, str) or r not in spheres for r in refs) or len(set(refs)) != len(refs):
            return fail('unresolved or repeated static collider', True)
        ordered, indices = {}, {}
        for cid in bone['colliders']:
            if not cid:
                continue
            source = colliders.get(cid)
            if not source or cid not in projected:
                return fail('missing collider shape or source')
            _, geometry = projected[cid]
            indices[cid] = []
            if not geometry or not source['enabled'] or source['transform'] in excluded:
                continue
            target = placements.get(source['root'])
            if not target:
                return fail('unmapped collider attachment')
            signature = target, geometry
            if signature not in ordered:
                ordered[signature] = indices[cid]
            else:
                indices[cid] = ordered[signature]
        expected = _ordered_spheres(ordered)
        if len(expected) != len(refs):
            record.update(expected=len(expected), actual=len(refs))
            return fail('static collider count differs', True)
        for cid, group in indices.items():
            if not group:
                continue
            attachment = colliders[cid]['root']
            units = _geometric_world_scale(slots, placements[attachment])
            source_scale = _geometric_world_scale(transforms, attachment)
            if not all(math.isfinite(v) and v > 0 for v in (units, source_scale)):
                return fail('indeterminate collider attachment scale')
            units /= source_scale
            for index in group:
                target, position, radius = expected[index]
                slot, sphere = spheres[refs[index]]
                record.update(collider=cid, sphere=sphere['id'], index=index)
                actual = sphere['physics'].get('radius')
                if type(actual) not in (float, int) or not math.isfinite(actual):
                    return fail('missing saved radius')
                if (slot['parent'] != target or not sphere['enabled'] or not slot['activeSelf'] or
                        not math.isclose(actual * units, radius, abs_tol=1e-6, rel_tol=1e-4) or
                        math.dist(position, [v * units for v in slot['localPosition']]) > 1e-5):
                    return fail('static collider attachment or geometry differs', True)
        return {cid: dict(physBone=bone['id'], chain=chain['id'], root=root, active=active,
                          spheres=[spheres[refs[i]][1]['id'] for i in group])
                for cid, group in indices.items()}

    verified = {}
    for owner, ids in owners.items():
        evidence = []
        for cid in ids:
            if cid not in projected:
                unverified.append(dict(kind='collider-owner', sourceId=owner, collider=cid,
                                       reason='missing parser collider shape'))
                continue
            source = colliders[cid]
            projection, _ = projected[cid]
            uses = []
            for bone in references[cid]:
                if bone['transform'] in excluded:
                    uses.append(dict(physBone=bone['id'], reason='EditorOnly'))
                    continue
                if bone['id'] not in checked:
                    checked[bone['id']] = check_chain(bone)
                if checked[bone['id']] is not None:
                    uses.append(checked[bone['id']][cid])
            if len(uses) != len(references[cid]):
                continue
            if not references[cid]:
                projection = 'unreferenced'
            elif not source['enabled']:
                projection = 'disabled'
            evidence.append(dict(collider=cid, root=source['root'], attachment=placements.get(source['root']),
                                 parserShape=shapes[cid], projection=projection, chains=uses))
        if len(evidence) == len(ids):
            verified[owner] = evidence
    return verified
