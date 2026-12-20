"""Join pre-merge Slot paths to resolved Unity Transforms and the saved hierarchy."""
import collections


def _path(value):
    return isinstance(value, list) and all(isinstance(p, str) for p in value)


def _source_paths(path, root_name):
    # Only the import root and the FBX container below a placement can be
    # transparent. Do not guess with a partial name suffix or a sibling index.
    path = tuple(path)
    yield path
    if path and path[0] in ('RootNode', root_name):
        path = path[1:]
        yield path
    if len(path) > 2 and path[1] == 'RootNode':
        yield path[:1] + path[2:]


def resolve(trace, package_hash, rows, renderers, mapping, slots, generated, excluded, helpers, parser_status,
            differences, unverified):
    if trace is None:
        return {}
    if (not isinstance(trace, dict) or trace.get('format') != 'resopon.modular-avatar-merges'
            or type(trace.get('schemaVersion')) is not int or trace['schemaVersion'] != 1
            or not isinstance(trace.get('entries'), list)
            or not _path(trace.get('warnings'))):
        raise ValueError('invalid Merge Armature trace')
    if trace.get('packageSha256') != package_hash:
        raise ValueError('merge trace belongs to a different package')
    for warning in trace['warnings']:
        unverified.append(dict(kind='merge-armature', reason=warning))
    if not trace['entries']:
        return {}
    if parser_status != 'matched':
        unverified.append(dict(kind='merge-armature', reason='Unity/parser parity required'))
        return {}

    by_path = collections.defaultdict(list)
    for sid, row in rows.items():
        by_path[tuple(row['sourcePath'])].append(sid)
    root_name = rows['r']['source']['name']
    # An unpacked accessory's Transform IDs refer to the prefab. In that case
    # check the model used by that prefab's own renderers under this placement.
    models = collections.defaultdict(set)
    for renderer in renderers:
        owner = rows[renderer['transform']]
        if owner['sourcePath'] and renderer['mesh'].get('guid'):
            models[owner['sourcePath'][0], renderer['originalSource']['guid']].add(renderer['mesh']['guid'])

    candidates = collections.defaultdict(list)
    indices, surviving = set(), set()
    for entry in trace['entries']:
        if (not isinstance(entry, dict) or type(entry.get('index')) is not int or entry['index'] < 1
                or entry['index'] in indices or not _path(entry.get('sourcePath')) or not entry['sourcePath']
                or not _path(entry.get('destinationPath'))
                or (entry.get('sourceGuid') is not None and not isinstance(entry['sourceGuid'], str))
                or entry.get('action') not in
                ('merged', 'retained', 'reparented', 'proxy', 'descendant')):
            raise ValueError('invalid or duplicate merge trace entry')
        indices.add(entry['index'])
        target = entry['target']
        if target is not None and (not isinstance(target, str) or target not in slots or
                                   slots[target]['path'][1:] != entry['targetPath']):
            raise ValueError(f'merge trace saved Slot ID/path mismatch at {target}')
        if target is not None and entry['action'] in ('reparented', 'proxy', 'descendant'):
            if target in surviving:
                raise ValueError('duplicate surviving merge trace target')
            surviving.add(target)
        ids = {sid for path in _source_paths(entry['sourcePath'], root_name) for sid in by_path.get(path, ())}
        if len(ids) != 1 or 'r' in ids:
            unverified.append(dict(kind='merge-armature', index=entry['index'], sourcePath=entry['sourcePath'],
                                   reason='ambiguous or missing Unity path'))
            continue
        sid, = ids
        candidates[sid].append(entry)

    confirmed = {}
    for sid, matches in candidates.items():
        row = rows[sid]
        source = row['source']
        guid = source['originalSource']['guid']
        owner = row['sourcePath'][0]
        entry = matches[0]
        target = entry['target']
        reason = None
        evidence = 'model-guid'
        if len(matches) != 1 or sid in excluded:
            reason = 'duplicate source or excluded hierarchy'
        elif target is None or target in generated or entry['action'] == 'retained':
            reason = 'missing, generated or retained Slot'
        elif not entry['sourceGuid']:
            # Authored prefab bones need the complete path and a unique,
            # independently placed accessory root in the saved hierarchy.
            roots = by_path[(owner,)]
            if len(roots) != 1 or roots[0] not in mapping or roots[0] == sid:
                reason = 'no independent placement for an authored bone'
            evidence = 'placed-path'
        elif entry['sourceGuid'] != guid:
            if not guid or models[owner, guid] != {entry['sourceGuid']}:
                reason = 'model does not match the Unity source'
            evidence = 'prefab-mesh-guid'
        if reason:
            unverified.append(dict(kind='merge-armature', sourceId=sid, index=entry['index'], reason=reason))
            continue
        if sid in mapping and mapping[sid] != target:
            differences.append(dict(kind='merge-target', sourceId=sid, expected=mapping[sid], actual=target))
            continue
        if entry['action'] == 'proxy':
            parent = entry.get('plannedParent')
            if parent is None:
                unverified.append(dict(kind='proxy-parent', sourceId=sid, reason='missing planned attachment'))
                continue
            if (not isinstance(parent, str) or parent not in slots
                    or slots[parent]['path'][1:] != entry.get('plannedParentPath')):
                raise ValueError('proxy parent Slot ID/path mismatch')
            origin = trace.get('origins', {}).get(parent)
            if not origin or origin['path'] != entry['destinationPath']:
                unverified.append(dict(kind='proxy-parent', sourceId=sid, reason='attachment origin mismatch'))
                continue
            actual = slots[helpers.get(target, target)]['parent']
            if actual != parent:
                differences.append(dict(kind='proxy-parent', sourceId=sid, expected=parent, actual=actual))
                continue
        if entry['action'] == 'merged':
            # Cross-check the destination using the independently matched body
            # path. Never infer the expected target from a saved skin reference.
            anchors = {mapping[i] for path in _source_paths(entry['destinationPath'], root_name)
                       for i in by_path.get(path, ()) if i in mapping}
            if anchors and anchors != {target}:
                differences.append(dict(kind='merge-target', sourceId=sid, expected=sorted(anchors), actual=target))
                continue
        elif sid not in mapping and source['activeSelf'] != slots[target]['activeSelf']:
            differences.append(dict(kind='activeSelf', sourceId=sid, target=target,
                                    expected=source['activeSelf'], actual=slots[target]['activeSelf']))
        confirmed[sid] = dict(entry, evidence=evidence)
    # The root of a merge intentionally moves to the destination. Within a
    # traced branch each child must follow its own parent, including singletons.
    for sid, entry in confirmed.items():
        parent = rows[sid]['source']['parent']
        if entry['action'] == 'proxy':
            continue
        if parent not in confirmed:
            if entry['action'] in ('reparented', 'descendant'):
                unverified.append(dict(kind='merge-parent', sourceId=sid, reason='missing planned parent'))
            continue
        target = entry['target']
        actual = slots[helpers.get(target, target)]['parent']
        expected = confirmed[parent]['target']
        if actual != expected:
            differences.append(dict(kind='merge-parent', sourceId=sid, target=target, expected=expected, actual=actual))
    return confirmed
