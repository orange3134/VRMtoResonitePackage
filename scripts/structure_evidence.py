from collections import defaultdict

import collider_evidence


ENGINE = '[FrooxEngine]FrooxEngine.'
MERGE_ARMATURE = '2df373bf91cf30b4bbd495e11cb1a2ec'
BONE_PROXY = '42581d8044b64899834d3d515ab3a144'


def import_evidence(trace, package_hash, slots):
    if not isinstance(trace, dict) or ('origins' not in trace and 'added' not in trace):
        return {}, set()
    origins, added = trace.get('origins'), trace.get('added')
    if (trace.get('packageSha256') != package_hash or not isinstance(origins, dict)
            or not isinstance(added, list) or not all(isinstance(i, str) for i in added)
            or len(set(added)) != len(added) or not origins.keys().isdisjoint(added)
            or set(origins).union(added) != slots.keys() or 'r' not in origins):
        raise ValueError('incomplete or stale import evidence')
    for info in origins.values():
        if not isinstance(info, dict) or not all(isinstance(info.get(field), list)
                and all(isinstance(s, str) for s in info[field]) for field in ('path', 'keys', 'owners')):
            raise ValueError('invalid import origin')
    return origins, set(added)


def setup_roles(slots, children, added):
    roles = {}
    for sid in added:
        slot = slots[sid]
        if children.get(sid):
            continue
        types = {c['type'] for c in slot['components']}
        name = slot['path'][-1]
        if (types == {ENGINE + 'CapsuleCollider'} or
                name == 'Collider' and types in ({ENGINE + 'BoxCollider'},
                                                {ENGINE + 'BoxCollider', ENGINE + 'DynamicValueVariableDriver<bool>'})):
            roles[sid] = 'avatar-collider'
        elif (name == '_headless_' + slots[slot['parent']]['path'][-1]
              and {ENGINE + 'SkinnedMeshRenderer', ENGINE + 'ValueCopy<bool>'} <= types):
            roles[sid] = 'first-person-mesh'
        elif {ENGINE + 'MeshRenderer', ENGINE + 'SimpleAwayIndicator'} <= types:
            roles[sid] = 'away-indicator'
    return roles


def prefab_bindings(parser, origins, sources):
    if not parser or not origins or 'transformOrigins' not in parser:
        return {}, {}
    records = parser['transformOrigins']
    if not isinstance(records, dict) or records.keys() != sources.keys():
        raise ValueError('incomplete prefab inventory')
    for r in records.values():
        if (not isinstance(r, dict) or not all(isinstance(r.get(k), str) and r[k] for k in ('key', 'owner'))
                or type(r.get('planned')) is not bool or type(r.get('model')) is not bool
                or not isinstance(r.get('components'), list)
                or not all(isinstance(c, dict) and type(c.get('classId')) is int for c in r['components'])):
            raise ValueError('invalid prefab origin')
    if any(len({r[k] for r in records.values()}) != len(records) for k in ('key', 'owner')):
        raise ValueError('incomplete or duplicate prefab identities')
    keys = defaultdict(set)
    for target, info in origins.items():
        for key in info['keys'] + info['owners']:
            keys[key].add(target)
    targets = {}
    for sid, info in records.items():
        matches = keys[info['key']] | keys[info['owner']]
        if len(matches) == 1:
            targets[sid] = next(iter(matches))
    return records, targets


def model_containers(slots, children, incoming, origins, attributed):
    containers = {}
    for sid, slot in reversed(slots.items()):
        origin = origins.get(sid)
        if (sid in attributed or not origin or not origin.get('occurrence') or origin['keys'] or origin['owners']
                or not children.get(sid) or incoming.get(sid) or slot['components']):
            continue
        path = origin.get('modelPath')
        if (path and path.split('/')[0] == 'RootNode' and path.count('/') <= 1
                and all(c['id'] in attributed or c['id'] in containers for c in children[sid])):
            containers[sid] = dict(role='fbx-container', occurrence=origin['occurrence'], modelPath=path)
    return containers


def source_projections(unity, parser, origins, bound, rows, children, slots, placements, tracked,
                       excluded, empty_meshes, differences, unverified):
    if not origins:
        return {}
    sections = unity['sections']
    missing = rows.keys() - placements.keys() - excluded - bound.keys() - {'r'}
    required, empty = set(), set()
    anchors = defaultdict(list)
    for renderer in sections['renderers']:
        if renderer['id'] in empty_meshes:
            empty.add(renderer['transform'])
        else:
            required.add(renderer['transform'])
            required.update(renderer.get('bones', ()))
            if renderer.get('rootBone'):
                anchors[renderer['rootBone']].append(renderer['id'])
    owners = {c['transform'] for c in sections['colliders']}
    for bone in sections['physBones']:
        required.update([bone['transform'], bone['root']])
    colliders = collider_evidence.compare(unity, parser, slots, placements, excluded, missing & owners,
                                          differences, unverified)
    projected = {}
    for sid in sorted(missing - required, key=lambda i: (-i.count('/'), i)):
        info = origins[sid]
        if (info['model'] or info['planned'] or rows[sid]['candidates']
                or any(child['id'] not in projected and child['id'] not in excluded
                       and child['id'] not in tracked for child in children.get(sid, ()))):
            continue
        components = info['components']
        if any(c.get('script') in (MERGE_ARMATURE, BONE_PROXY) for c in components):
            continue
        classes = {c['classId'] for c in components}
        if sid in owners:
            if sid not in colliders:
                continue
            role = 'collider-owner'
        elif sid in empty:
            role = 'empty-mesh'
        elif sid in anchors and not components and not children.get(sid):
            role = 'bounds-anchor'
        elif not components:
            role = 'prefab-group' if children.get(sid) else 'empty-transform'
        elif classes <= {20, 81, 82, 108, 114, 198, 199, 1773428102}:
            role = 'component-only'
        else:
            continue
        evidence = dict(role=role, key=info['key'], components=components)
        if sid in colliders:
            evidence['colliders'] = colliders[sid]
        if sid in anchors:
            evidence['rootBoneFor'] = anchors[sid]
        projected[sid] = evidence
        rows[sid].update(status='projected', reason=role)
    return projected
