"""Compare UniVRM's humanoid and blink captures with the parser, and bones with the saved rig."""
from collections import Counter
import hashlib
import json
import math
from pathlib import Path
import re

from avatar_geometry import values, world
from avatar_registry import sha256
import blink_reference


EYE_PIVOTS = {"LeftEye": "Left Eye Pivot", "RightEye": "Right Eye Pivot"}


def prepare(case, registry_dir, input_hash):
    capture = case.get("unityVrmCollection", {})
    if capture.get("status") != "captured":
        return {"status": "not-captured", "reason": capture.get("reason", "No UniVRM humanoid capture registered")}
    if capture["inputSha256"] != input_hash:
        raise ValueError("UniVRM capture and conversion input checksums differ")
    result = dict(projection="vrm-humanoid", inputSha256=input_hash,
                  unityVersion=capture["unityVersion"], uniVrmVersion=capture["uniVrmVersion"])
    keys = ["structure", "bonesAndVisibility"]
    if "blinkPath" in capture or "blinkSha256" in capture:
        if not capture.get("blinkPath") or not capture.get("blinkSha256"):
            raise ValueError("A registered UniVRM blink capture requires its path and SHA-256")
        keys.append("blink")
    for key in keys:
        path = (registry_dir / capture[key + "Path"]).resolve()
        digest = sha256(path)
        if capture.get(key + "Sha256", digest) != digest:
            raise ValueError("Registered UniVRM evidence changed: " + str(path))
        result.update({key + "Path": str(path), key + "Sha256": digest})
    return result


def checked_json(reference, key):
    data = Path(reference[key + "Path"]).read_bytes()
    if hashlib.sha256(data).hexdigest() != reference[key + "Sha256"]:
        raise ValueError("Comparison evidence changed: " + key)
    return json.loads(data)


def bone_role(name, *, unity):
    # Unity HumanBodyBones keeps the older thumb labels for both VRM generations.
    if not isinstance(name, str) or not name:
        raise ValueError("Empty humanoid role")
    name = name[0].upper() + name[1:]
    finger = re.fullmatch(r"(Left|Right)(Thumb|Index|Middle|Ring|Little)(Metacarpal|Proximal|Intermediate|Distal)", name)
    if not finger:
        return name
    side, digit, joint = finger.groups()
    if unity and digit == "Thumb":
        joint = {"Proximal": "Metacarpal", "Intermediate": "Proximal"}.get(joint, joint)
    digit = {"Index": "IndexFinger", "Middle": "MiddleFinger", "Ring": "RingFinger", "Little": "Pinky"}.get(digit, digit)
    return side + digit + "_" + joint


def compare(reference, slots, input_hash, validate_unity):
    structure = checked_json(reference, "structure")
    unity = checked_json(reference, "bonesAndVisibility")
    parser = checked_json(reference, "parser")
    if (structure.get("format") != "resopon.unity-reference" or structure.get("schemaVersion") != 2
            or parser.get("format") != "resopon.vrm-humanoid" or parser.get("schemaVersion") != 1
            or parser["inputSha256"] != input_hash or reference["inputSha256"] != input_hash
            or unity["version"] != reference["unityVersion"] or unity["importer"] != reference["uniVrmVersion"]):
        raise ValueError("Invalid or mismatched UniVRM/parser evidence")
    validate_unity(structure)
    unity_slots = {t["id"]: t for t in structure["sections"]["transforms"]}
    transforms = Counter(t["path"] for t in unity_slots.values())
    unity_ids = {t["path"]: t["id"] for t in unity_slots.values()}
    expected = {bone_role(b["role"], unity=True): b for b in unity["bones"]}
    if len(expected) != len(unity["bones"]) or not {"Head", "Hips"} <= expected.keys():
        raise ValueError("Incomplete or duplicate Unity humanoid roles")
    expected_paths = {}
    for role, bone in expected.items():
        path = bone["path"]
        if transforms[path] != 1:
            raise ValueError("Missing or ambiguous Unity bone path: " + path)
        slot = unity_slots[unity_ids[path]]
        names = []
        while slot["parent"]:
            names.append(slot["name"])
            slot = unity_slots[slot["parent"]]
        expected_paths[role] = names[::-1]
    parser_paths = {bone_role(name, unity=False): path for name, path in parser["bones"].items()}
    rigs = [c["rigBones"] for s in slots.values() for c in s["components"]
            if c["type"] == "[FrooxEngine]FrooxEngine.BipedRig"]
    saved = rigs[0] if len(rigs) == 1 else {}
    differences = []
    if len(rigs) != 1:
        differences.append({"kind": "rig-count", "actual": len(rigs)})
    for role, ref in saved.items():
        if ref["status"] == "unresolved":
            differences.append(dict(kind="package-unresolved-bone", role=role, serializedId=ref["serializedId"]))
    targets = {role: slots[ref["target"]] for role, ref in saved.items() if ref["status"] == "resolved"}
    saved_paths = {role: slot["path"] for role, slot in targets.items()}
    eye_driver_roots = {
        ref["target"]
        for slot in slots.values() for component in slot["components"]
        if component["type"] == "[FrooxEngine]FrooxEngine.CommonAvatar.EyeRotationDriver"
        for ref in component["slotReferences"] if re.fullmatch(r"Eyes\[\d+\]\.Root", ref["field"])
    }
    path_counts = Counter(tuple(slot["path"]) for slot in slots.values())
    distances, unverified = [], []
    for source, paths in (("parser", parser_paths), ("package", saved_paths)):
        # Importers may add common ancestor slots above the Unity hierarchy.
        hips = expected_paths["Hips"]
        actual_hips = paths.get("Hips", [])
        prefix_length = len(actual_hips) - len(hips)
        prefix = actual_hips[:prefix_length] if prefix_length >= 0 and actual_hips[prefix_length:] == hips else []
        for role in sorted(expected.keys() | paths.keys()):
            actual = paths.get(role)
            if role not in expected:
                differences.append(dict(kind=source + "-extra-bone", role=role, actual=actual))
                continue
            bone = expected[role]
            path = bone["path"]
            expected_path = prefix + expected_paths[role]
            allowed_paths = [expected_path]
            if (source == "package" and role in EYE_PIVOTS and expected_paths[role]
                    and role in targets and targets[role]["parent"] in eye_driver_roots):
                allowed_paths.append([*expected_path[:-1], EYE_PIVOTS[role], expected_path[-1]])
            if actual not in allowed_paths:
                differences.append(dict(kind=source + "-bone-path", role=role, expected=path, actual=actual))
            if source == "package" and role in targets:
                if path_counts[tuple(actual)] > 1:
                    unverified.append(dict(kind="ambiguous-package-path", role=role, path=actual))
                position = [bone["world"][axis] for axis in "xyz"]
                unity_id = unity_ids[path]
                capture_error = math.dist(position, world(unity_slots, unity_id))
                if not math.isfinite(capture_error) or capture_error > 0.0001:
                    raise ValueError("Unity captures disagree on bone position: " + role)
                # The saved package root includes its presentation rotation.
                distance = math.dist(root_position(unity_slots, unity_id), root_position(slots, targets[role]["id"]))
                if not math.isfinite(distance):
                    raise ValueError("Nonfinite humanoid bone position: " + role)
                distances.append(distance)
                if distance > 0.0001:
                    differences.append(dict(kind="package-bone-position", role=role, errorMeters=distance))
    blink = None
    if "blinkPath" in reference:
        capture = checked_json(reference, "blink")
        if (capture.get("format") != "resopon.univrm-blink" or capture.get("schemaVersion") != 1
                or capture.get("inputSha256") != input_hash or capture.get("unityVersion") != reference["unityVersion"]
                or capture.get("uniVrmVersion") != reference["uniVrmVersion"] or "blink" not in capture):
            raise ValueError("Invalid or mismatched UniVRM blink evidence")
        blink = capture["blink"]
    blink_comparison = blink_reference.compare(blink, parser.get("blink"))
    if blink_comparison["status"] == "different":
        differences.append(dict(kind="parser-blink-bindings"))
    elif blink_comparison["status"] != "matched":
        unverified.append(dict(kind="parser-blink-bindings", status=blink_comparison["status"]))
    status = "different" if differences else "needs-review" if unverified else "matched-covered-fields"
    parser_status = ("different" if any(d["kind"].startswith("parser-") for d in differences)
                     else "needs-review" if blink_comparison["status"] != "matched" else "matched")
    return dict(status=status, projection="vrm-humanoid",
                parserStatus=parser_status, blinkComparison=blink_comparison,
                summary=dict(unityBones=len(expected), parserBones=len(parser_paths), savedBones=len(targets),
                             maxBonePositionErrorMeters=max(distances, default=None)), differences=differences, unverified=unverified)


def root_position(slots, sid):
    point = world(slots, sid, relative_to="r")
    return [x * scale for x, scale in zip(point, values(slots["r"]["localScale"], "xyz"))]
