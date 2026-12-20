import json
from pathlib import Path
import tempfile
import unittest

from test_structure import ROOT, comparison, fixtures
import vrm_reference


class VrmReferenceTests(unittest.TestCase):
    def setUp(self):
        scratch = ROOT / ".tmp_verify"
        scratch.mkdir(exist_ok=True)
        workspace = tempfile.TemporaryDirectory(dir=scratch)
        self.addCleanup(workspace.cleanup)
        self.directory = Path(workspace.name)
        self.unity, converted = fixtures(("Pelvis", "Cranium"))
        self.slots = {s["id"]: s for s in converted["slots"]}
        self.slots["r"].update(localPosition=[3, 4, 5], localRotation=[0, 1, 0, 0])
        self.slots["r/1"]["localPosition"][1] = 1
        self.unity["sections"]["transforms"][2]["localPosition"]["y"] = 1
        refs = self.slots["r/1"]["components"][0]["bones"]
        self.slots["r"]["components"] = [dict(type="[FrooxEngine]FrooxEngine.BipedRig",
                                              rigBones=dict(Hips=refs[0], Head=refs[1]))]
        self.digest = "a" * 64
        self.bones = dict(version="Unity", importer="UniVRM", bones=[
            dict(role="Hips", path="Pelvis", world=dict(x=0, y=0, z=0)),
            dict(role="Head", path="Cranium", world=dict(x=0, y=1, z=0))])
        self.blink = dict(format="resopon.univrm-blink", schemaVersion=1, inputSha256=self.digest,
                          unityVersion="Unity", uniVrmVersion="UniVRM", blink=dict(status="captured", bindings=[]))
        self.parser = dict(format="resopon.vrm-humanoid", schemaVersion=1, inputSha256=self.digest,
                           bones=dict(hips=["Pelvis"], head=["Cranium"]), blink=dict(status="captured", bindings=[]))
        self.capture = dict(status="captured", inputSha256=self.digest, unityVersion="Unity", uniVrmVersion="UniVRM",
                            structurePath="structure", bonesAndVisibilityPath="bones")

    def compare(self):
        for name, data in (("structure", self.unity), ("bones", self.bones)):
            (self.directory / name).write_text(json.dumps(data))
        if self.blink is not None:
            path = self.directory / "blink.json"
            path.write_text(json.dumps(self.blink))
            self.capture.update(blinkPath=str(path), blinkSha256=comparison.sha256(path))
        reference = vrm_reference.prepare({"unityVrmCollection": self.capture}, self.directory, self.digest)
        path = self.directory / "parser.json"
        path.write_text(json.dumps(self.parser))
        reference.update(parserPath=str(path), parserSha256=comparison.sha256(path))
        return vrm_reference.compare(reference, self.slots, self.digest, comparison.unity_compare.validate_snapshot)

    def test_legacy_bones_capture_does_not_establish_absence_of_blink(self):
        self.blink = None
        result = self.compare()
        self.assertEqual("not-captured", result["blinkComparison"]["status"])
        self.assertEqual("no-differences", result["status"])
        self.assertEqual("unverified", result["parserStatus"])

    def test_separate_blink_evidence_must_belong_to_same_vrm(self):
        self.blink["inputSha256"] = "b" * 64
        with self.assertRaisesRegex(ValueError, "mismatched UniVRM blink"):
            self.compare()

    def test_swapped_blink_side_fails_even_if_all_bones_match(self):
        self.blink["blink"]["bindings"] = [dict(path="Face", shape="Close", index=3, side="Left")]
        self.parser["blink"]["bindings"] = [dict(path="Face", shape="Close", index=3, side="Right")]
        result = self.compare()
        self.assertEqual("different", result["status"])
        self.assertEqual("different", result["parserStatus"])
        self.assertEqual("different", result["blinkComparison"]["status"])
        self.assertEqual(["parser-blink-bindings"], [d["kind"] for d in result["differences"]])

    def test_slash_in_bone_name_is_one_path_segment(self):
        self.bones["bones"][1]["path"] = "Arm/Head"
        self.unity["sections"]["transforms"][2].update(path="Arm/Head", name="Arm/Head")
        self.unity["sections"]["renderers"][0]["path"] = "Arm/Head"
        self.parser["bones"]["head"] = ["Arm/Head"]
        self.slots["r/1"]["path"] = ["Avatar", "Arm/Head"]
        self.assertEqual("matched-covered-fields", self.compare()["status"])
        self.parser["bones"]["head"] = ["Arm", "Head"]
        self.assertEqual(["parser-bone-path"], [d["kind"] for d in self.compare()["differences"]])

    def test_hips_can_be_the_captured_root(self):
        self.bones["bones"][0]["path"] = ""
        self.parser["bones"] = dict(hips=["ImportedRoot"], head=["ImportedRoot", "Cranium"])
        self.slots["r"]["components"][0]["rigBones"]["Hips"].update(target="r", serializedId="saved:r")
        self.assertEqual("matched-covered-fields", self.compare()["status"])

    def test_package_placement_is_independent_but_scale_is_measured_in_metres(self):
        self.assertEqual("matched-covered-fields", self.compare()["status"])
        self.slots["r"]["localScale"] = [2, 2, 2]
        result = self.compare()
        self.assertEqual("different", result["status"])
        self.assertEqual(1, result["summary"]["maxBonePositionErrorMeters"])
        self.assertEqual("matched", result["parserStatus"])

    def test_incorrect_parser_path_or_missing_saved_target_is_a_difference(self):
        self.parser["bones"]["hips"] = ["Cranium"]
        self.slots["r"]["components"][0]["rigBones"]["Head"] = dict(status="null")
        result = self.compare()
        self.assertEqual("different", result["parserStatus"])
        self.assertEqual({"parser-bone-path", "package-bone-path"}, {d["kind"] for d in result["differences"]})

    def add_eye_pivots(self):
        transforms = self.unity["sections"]["transforms"]
        rig_component = self.slots["r"]["components"][0]
        rig_component.update(id="r:0", slotReferences=[])
        rig = rig_component["rigBones"]
        eye_roots = []
        self.slots["r"]["components"].append(dict(
            id="r:1", type="[FrooxEngine]FrooxEngine.CommonAvatar.EyeRotationDriver", slotReferences=eye_roots))
        for index, side in enumerate(("Left", "Right")):
            role = side + "Eye"
            name = "Eye." + side[0]
            source_id = f"r/1/{index}"
            path = ["Cranium", name]
            transforms.append(dict(transforms[1], id=source_id, parent="r/1", siblingIndex=index,
                                   name=name, path="/".join(path)))
            self.bones["bones"].append(dict(role=role, path="/".join(path), world=dict(x=0, y=1, z=0)))
            self.parser["bones"][side.lower() + "Eye"] = path
            pivot = ["Avatar", "Cranium", side + " Eye Pivot"]
            self.slots[source_id] = dict(self.slots["r/0"], id=source_id, parent="r/1", path=pivot,
                                         siblingIndex=index, serializedId="saved:" + source_id)
            eye_id = source_id + "/0"
            self.slots[eye_id] = dict(self.slots["r/0"], id=eye_id, parent=source_id, path=pivot + [name],
                                      serializedId="saved:" + eye_id)
            rig[role] = dict(status="resolved", target=eye_id, serializedId="saved:" + eye_id)
            eye_roots.append(dict(field=f"Eyes[{index}].Root", target=source_id))
        return self.slots[rig["LeftEye"]["target"]], eye_roots

    def test_saved_eye_pivot_must_be_the_slot_referenced_by_the_driver(self):
        left, eye_roots = self.add_eye_pivots()
        pivot = self.slots[left["parent"]]
        other = "r/1/2"
        self.slots[other] = dict(pivot, id=other, siblingIndex=2, serializedId="saved:" + other)
        eye_roots[0]["target"] = other
        eye_roots.append(dict(field="Eyes[0].Target", target=pivot["id"]))
        comparison.validate_structure(dict(format="resopon.converted-structure", schemaVersion=1,
                                           packageSha256=self.digest, slots=list(self.slots.values())))
        self.assertEqual([("LeftEye", "package-bone-path")],
                         [(d["role"], d["kind"]) for d in self.compare()["differences"]])

    def test_saved_eye_pivots_preserve_humanoid_paths(self):
        left, _ = self.add_eye_pivots()
        self.assertEqual("matched-covered-fields", self.compare()["status"])
        for path, differences in [
            (["Cranium", "Eye.L"], []),
            (["Cranium", "Right Eye Pivot", "Eye.L"], ["package-bone-path"]),
            (["Cranium", "Left Eye Pivot", "Left Eye Pivot", "Eye.L"], ["package-bone-path"]),
            (["Left Eye Pivot", "Cranium", "Eye.L"], ["package-bone-path"]),
        ]:
            with self.subTest(path=path):
                left["path"] = ["Avatar", *path]
                self.assertEqual(differences, [d["kind"] for d in self.compare()["differences"]])

        left["path"] = ["Avatar", "Cranium", "Left Eye Pivot", "Eye.L"]
        left["localPosition"] = [1, 0, 0]
        self.parser["bones"]["leftEye"] = left["path"][1:]
        self.assertEqual({"parser-bone-path", "package-bone-position"},
                         {d["kind"] for d in self.compare()["differences"]})

    def test_mismatched_or_modified_evidence_cannot_pass(self):
        self.parser["inputSha256"] = "b" * 64
        with self.assertRaisesRegex(ValueError, "mismatched"):
            self.compare()
        self.capture["structureSha256"] = "b" * 64
        with self.assertRaisesRegex(ValueError, "evidence changed"):
            self.compare()

    def test_ambiguous_saved_path_remains_unverified(self):
        self.slots["r/2"] = dict(self.slots["r/1"], id="r/2", components=[])
        result = self.compare()
        self.assertEqual("no-differences", result["status"])
        self.assertEqual("Head", result["unverified"][0]["role"])

    def test_dangling_optional_bone_cannot_pass_as_absent(self):
        rig = self.slots["r"]["components"][0]["rigBones"]
        rig["LeftEye"] = dict(status="null", serializedId=None)
        self.assertEqual("matched-covered-fields", self.compare()["status"])
        rig["LeftEye"] = dict(status="unresolved", serializedId="missing-slot")
        result = self.compare()
        self.assertEqual("different", result["status"])
        self.assertEqual("matched", result["parserStatus"])
        self.assertEqual("package-unresolved-bone", result["differences"][0]["kind"])
