"""Invented resolved hierarchy, including duplicate names and repeated source IDs."""
import copy
import unittest
from test_compare import comparison, snapshot as authored


def snapshot():
    source = {"guid": "a" * 32, "fileId": "9223372036854775806"}
    def identity(id, path, type):
        return dict(id=id, path=path, type=type, source=source.copy(), originalSource=source.copy(), activeInHierarchy=True)
    transforms = []
    for id, parent, index, name in [("r", "", 0, "Root"), ("r/0", "r", 0, "Twin"), ("r/1", "r", 1, "Twin")]:
        transforms.append(dict(identity(id, name, "UnityEngine.Transform"), parent=parent, name=name, siblingIndex=index,
                               activeSelf=True, localPosition=dict(x=0., y=0., z=0.), localScale=dict(x=1., y=1., z=1.),
                               localRotation=dict(x=0., y=0., z=0., w=1.)))
    colliders = [dict(identity(id + "/c:Collider:0", "Twin", "Collider"), transform=id, root=id,
                      enabled=True, colliders=[], parameters=[]) for id in ["r/0", "r/1"]]
    bone = dict(identity("r/c:Bone:0", "", "Bone"), transform="r", root="r", enabled=True,
                colliders=[colliders[1]["id"], colliders[0]["id"]], parameters=[dict(name="pull", value=.2)])
    renderer = dict(identity("r/0/c:Renderer:0", "Twin", "Renderer"), transform="r/0", rootBone="r",
                    activeSelf=True, mesh=source.copy(), materials=[source.copy()], bones=["r/0", "r/1"],
                    blendShapes=[dict(index=0, name="Smile", weight=20.)])
    return dict(format=comparison.FORMAT, schemaVersion=2, projection="unity-resolved-prefab", prefabGuid="b" * 32,
                sections=dict(transforms=transforms, renderers=[renderer], physBones=[bone], colliders=colliders))


class ResolvedTests(unittest.TestCase):
    def test_blink_targets_compare_by_renderer_shape_index_and_eye(self):
        expected = snapshot()
        left = dict(path="Face/Body", shape="Eye_Close_L", index=1, side="Left")
        right = dict(path="Face/Body", shape="Eye_Close_R", index=2, side="Right")
        expected["blink"] = dict(status="captured", bindings=[left, right])
        actual = copy.deepcopy(expected)
        actual["blink"]["bindings"].reverse()
        self.assertEqual([], comparison.compare(expected, actual))
        for key, value in (("path", "Body"), ("index", 3), ("shape", "Wink"), ("side", "Combined")):
            with self.subTest(key=key):
                changed = copy.deepcopy(actual)
                changed["blink"]["bindings"][0][key] = value
                diffs = comparison.compare(expected, changed)
                self.assertEqual(2, len(diffs))
                self.assertIn("missing Right", diffs[0])
                self.assertIn("unexpected", diffs[1])

    def test_absent_blink_compares_only_if_captured(self):
        absent = dict(status="captured", bindings=[])
        unknown = dict(status="unverified", reason="No Animator", bindings=[])
        assigned = dict(status="captured", bindings=[dict(path="", shape="Blink", index=0, side="Combined")])
        compare = comparison.blink_reference.compare
        self.assertEqual("matched", compare(absent, absent)["status"])
        self.assertEqual("different", compare(assigned, absent)["status"])
        self.assertEqual("different", compare(absent, assigned)["status"])
        self.assertEqual("unverified", compare(assigned, None)["status"])
        self.assertEqual("unverified", compare(unknown, absent)["status"])
        self.assertEqual("not-captured", compare(None, assigned)["status"])
        with self.assertRaises(ValueError):
            compare(absent, dict(status="captured", bindings=assigned["bindings"] * 2))

    def test_inferred_blink_is_separate_from_observed_motion(self):
        target = dict(path="Body", shape="Blink", index=3, side="Combined")
        absent = dict(status="captured", bindings=[])
        inferred = dict(absent, fallback=dict(source="neutral-pose", bindings=[target]))
        compare = comparison.blink_reference.compare
        self.assertEqual("matched", compare(absent, inferred)["status"])
        self.assertEqual("different", compare(dict(absent, bindings=[target]), inferred)["status"])
        with self.assertRaises(ValueError):
            compare(absent, dict(inferred, bindings=[target]))
        with self.assertRaises(ValueError):
            compare(absent, dict(absent, fallback=dict(source="unknown", bindings=[target])))

    def test_renderer_enabled_is_ignored_across_capture_versions(self):
        for fixture in (authored, snapshot):
            older = fixture()
            renderer = older["sections"]["renderers"][0]
            renderer["enabled"] = True
            newer = copy.deepcopy(older)
            del newer["sections"]["renderers"][0]["enabled"]
            self.assertEqual([], comparison.compare(older, newer))
            self.assertEqual([], comparison.compare(newer, older))
            newer["sections"]["renderers"][0]["enabled"] = False
            self.assertEqual([], comparison.compare(older, newer))

    def test_quaternion_sign_is_equivalent_but_rotation_changes_fail(self):
        original = snapshot()
        changed = copy.deepcopy(original)
        changed["sections"]["transforms"][0]["localRotation"]["w"] = -1.
        self.assertEqual([], comparison.compare(original, changed))
        changed["sections"]["transforms"][0]["localRotation"]["x"] = .1
        self.assertTrue(comparison.compare(original, changed))

    def test_repeated_instances_are_distinct(self):
        original = snapshot()
        changed = copy.deepcopy(original)
        changed["sections"]["colliders"][1]["enabled"] = False
        self.assertEqual([], comparison.compare(original, original))
        self.assertTrue(any("r/1/c:Collider:0" in d for d in comparison.compare(original, changed)))

    def test_order_of_records_is_irrelevant_but_references_are_ordered(self):
        original = snapshot()
        changed = copy.deepcopy(original)
        changed["sections"]["transforms"].reverse()
        self.assertEqual([], comparison.compare(original, changed))
        changed["sections"]["physBones"][0]["colliders"].reverse()
        self.assertTrue(comparison.compare(original, changed))

    def test_missing_component_is_difference(self):
        original = snapshot()
        changed = copy.deepcopy(original)
        changed["sections"]["renderers"] = []
        self.assertTrue(comparison.compare(original, changed))

    def test_dangling_references_fail(self):
        for section, key, value in [("physBones", "colliders", ["r/7/c:Collider:0"]),
                                    ("renderers", "bones", ["r/7"]), ("colliders", "root", "r/7")]:
            with self.subTest(section=section):
                data = snapshot()
                data["sections"][section][0][key] = value
                with self.assertRaises(ValueError):
                    comparison.validate_snapshot(data)

    def test_duplicate_and_invalid_hierarchy_fail(self):
        for key, value in [("id", "r/1"), ("parent", "r/1"), ("siblingIndex", True)]:
            with self.subTest(key=key):
                data = snapshot()
                data["sections"]["transforms"][1][key] = value
                with self.assertRaises(ValueError):
                    comparison.validate_snapshot(data)

    def test_mixed_projections_rejected(self):
        with self.assertRaises(ValueError):
            comparison.compare(authored(), snapshot())

    def test_transform_and_weight_changes_detected(self):
        for section, key, value in [("transforms", "localScale", dict(x=2., y=2., z=2.)),
                                    ("renderers", "blendShapes", [dict(index=0, name="Smile", weight=80.)])]:
            with self.subTest(section=section):
                original = snapshot()
                changed = copy.deepcopy(original)
                changed["sections"][section][0][key] = value
                self.assertTrue(comparison.compare(original, changed))

    def test_invalid_numeric_state_rejected(self):
        for value in [float("nan"), True, "0"]:
            data = snapshot()
            data["sections"]["transforms"][0]["localPosition"]["x"] = value
            with self.assertRaises(ValueError):
                comparison.validate_snapshot(data)


if __name__ == "__main__":
    unittest.main()
