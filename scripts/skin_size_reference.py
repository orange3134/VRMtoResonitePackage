import math

from avatar_geometry import add, mul, sub, world


def recovered_skin_size(parser, renderer, palette, recovered, sources):
    """Use only matched parser input and independently recovered Unity targets."""
    if not parser or not palette or not recovered:
        return None
    records = parser.get('fbxSkinVertices')
    record = records.get(renderer['id']) if isinstance(records, dict) else None
    names, used = palette
    if (not isinstance(record, dict) or record.get('mesh') != renderer['mesh'] or record.get('names') != names
            or not isinstance(record.get('vertices'), list) or not record['vertices']):
        return None
    targets = {}
    for i in used:
        sid = recovered.get(i)
        if sid is None and i < len(renderer['bones']):
            sid = renderer['bones'][i]
        source = sources.get(sid)
        if (not source or source['name'] != names[i]
                or source['originalSource']['guid'] != renderer['mesh']['guid']):
            return None
        targets[i] = sid

    low, high = [math.inf] * 3, [-math.inf] * 3
    observed = set()
    for vertex in record['vertices']:
        position = [0., 0., 0.]
        total = 0.
        seen = set()
        if not isinstance(vertex, list) or not 1 <= len(vertex) <= 4:
            return None
        for entry in vertex:
            if not isinstance(entry, dict):
                return None
            index, weight, point = entry.get('bone'), entry.get('weight'), entry.get('point')
            if (type(index) is not int or index not in targets or index in seen
                    or type(weight) not in (float, int) or not math.isfinite(weight) or weight <= 0
                    or not isinstance(point, list) or len(point) != 3
                    or not all(type(v) in (float, int) and math.isfinite(v) for v in point)):
                return None
            seen.add(index)
            total += weight
            position = add(position, mul(world(sources, targets[index], point), weight))
        position = mul(position, 1 / total)
        if not all(math.isfinite(v) for v in position):
            return None
        low, high = list(map(min, low, position)), list(map(max, high, position))
        observed.update(seen)
    if observed != set(used):
        return None
    return dict(sizeMeters=sub(high, low), weightedVertices=len(record['vertices']))
