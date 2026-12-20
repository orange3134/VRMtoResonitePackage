"""Compare eyelid targets using their Unity renderer path, mesh shape and eye."""


def _identity(binding):
    return binding["path"], binding["shape"], binding["index"], binding["side"]


def validate(projection):
    if not isinstance(projection, dict) or projection.get("status") not in ("captured", "unverified"):
        raise ValueError("invalid blink capture status")
    bindings = projection.get("bindings")
    if not isinstance(bindings, list) or (projection["status"] == "unverified" and bindings):
        raise ValueError("invalid blink bindings for capture status")
    if "fallback" in projection:
        fallback = projection["fallback"]
        if (bindings or projection["status"] != "captured" or not isinstance(fallback, dict)
                or fallback.get("source") not in ("neutral-pose", "packaged-pose") or not fallback.get("bindings")):
            raise ValueError("invalid inferred blink evidence")
        validate(dict(status="captured", bindings=fallback["bindings"]))
    seen = set()
    for binding in bindings:
        if (not isinstance(binding, dict) or not isinstance(binding.get("path"), str)
                or not isinstance(binding.get("shape"), str) or not binding["shape"]
                or type(binding.get("index")) is not int or binding["index"] < 0
                or binding.get("side") not in ("Combined", "Left", "Right")):
            raise ValueError("invalid blink target path, shape, index or side")
        identity = _identity(binding)
        if identity in seen:
            raise ValueError("duplicate blink target")
        seen.add(identity)


def compare(expected, actual):
    for projection in (expected, actual):
        if projection is not None:
            validate(projection)
    differences = []
    if expected is None:
        status = "not-captured"
    elif expected["status"] != "captured" or actual is None or actual["status"] != "captured":
        status = "unverified"
    else:
        left, right = ({_identity(binding) for binding in p["bindings"]} for p in (expected, actual))
        for difference, targets in (("missing", left - right), ("unexpected", right - left)):
            for path, shape, index, side in sorted(targets):
                differences.append(f"$.blink.bindings: {difference} {side} {path!r} / {shape!r} [index {index}]")
        status = "different" if differences else "matched"
    return dict(status=status, expected=expected, actual=actual, differences=differences)
