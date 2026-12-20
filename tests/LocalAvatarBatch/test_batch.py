"""Exercise registry inputs across the batch runner's per-case working directories."""
import contextlib
import importlib.util
import io
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "scripts"))
spec = importlib.util.spec_from_file_location("avatar_batch", REPO / "scripts/convert-all-local-avatars.py")
batch = importlib.util.module_from_spec(spec)
spec.loader.exec_module(batch)


class BatchFixture:
    def setUp(self):
        (REPO / ".tmp_verify").mkdir(exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(dir=REPO / ".tmp_verify", prefix="batch-path-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.repo = self.root / "repo"
        (self.repo / ".local").mkdir(parents=True)
        self.caller = self.root / "caller"
        self.caller.mkdir()
        self.input = self.repo / ".local" / "avatar with spaces 日本語.vrm"
        self.input.write_bytes(b"self-authored fixture")
        self.converted = []
        self.after_inspect = None

    def invoke(self, command, *, cwd, **kwargs):
        if command[1] == "build":
            output = Path(command[command.index("-o") + 1])
            output.mkdir()
            (output / "ResoPon.dll").write_bytes(b"test converter")
            (output / "ResoPon.Core.dll").write_bytes(b"test core")
            (output / "ResoPon.Contracts.dll").write_bytes(b"test contracts")
            (output / "UnityReferenceDump.dll").write_bytes(b"test reference producer")
        elif command[2] == "--inspect":
            self.assertEqual(b"package fixture", (Path(cwd) / command[3]).read_bytes())
            if self.after_inspect:
                self.after_inspect()
        else:
            # Resolve exactly as a child process would, against its supplied cwd.
            source = Path(cwd) / command[2]
            if not source.is_file():
                return subprocess.CompletedProcess(command, 1)
            self.assertEqual(self.input.read_bytes(), source.read_bytes())
            self.assertTrue(Path(command[2]).is_absolute())
            self.converted.append(command[2])
            output = Path(command[command.index("--output") + 1])
            output.mkdir()
            (output / "Avatar.resonitepackage").write_bytes(b"package fixture")
        return subprocess.CompletedProcess(command, 0)

    def run_batch(self, paths, metadata=None, extra_args=()):
        registry = self.repo / ".local/avatar-tests.json"
        batch.write_json(registry, {"version": 1, "cases": [
            {"id": f"case-{index}", "inputPath": path, "arguments": [], **(metadata or {})}
            for index, path in enumerate(paths)]})
        original = registry.read_bytes()
        with (mock.patch.object(batch, "__file__", str(self.repo / "scripts/batch.py")),
              mock.patch.object(batch.subprocess, "run", side_effect=self.invoke),
              mock.patch.object(batch.subprocess, "check_output", return_value=""),
              mock.patch("sys.argv", ["batch.py", "--jobs", "1", *extra_args]),
              contextlib.chdir(self.caller), contextlib.redirect_stdout(io.StringIO())):
            code = batch.main()
        self.assertEqual(original, registry.read_bytes())
        report_path = next(self.repo.glob(".tmp_verify/all-avatar-conversions/*/report.json"))
        return code, json.loads(report_path.read_text(encoding="utf-8"))


class BatchInputTests(BatchFixture, unittest.TestCase):
    def test_blink_summary_distinguishes_absence_from_an_unreadable_package(self):
        smoke = self.root / "ExpressionSmoke.exe"
        smoke.touch()
        invoke = self.invoke

        def run(command, **kwargs):
            if command[0] != str(smoke):
                return invoke(command, **kwargs)
            _, mode, output, package = command
            self.assertEqual("--blink", mode)
            if "case-1__" in Path(package).name:
                raise subprocess.CalledProcessError(1, command)
            batch.write_json(Path(output) / "blink.json", {
                "status": "absent", "bindings": [], "packageSha256": batch.sha256(package)})
            return subprocess.CompletedProcess(command, 0)

        with mock.patch.object(self, "invoke", side_effect=run):
            code, report = self.run_batch([str(self.input)] * 2, extra_args=["--blink-smoke", str(smoke)])
        self.assertEqual((1, "passed", "failed"), (code, report["conversionStatus"], report["status"]))
        self.assertEqual({"absent": 1, "unverified": 1}, report["blinkSummary"])
        self.assertEqual("failed", report["cases"][1]["validationStatus"])

    def test_saved_registry_describes_the_executed_arguments(self):
        # Simulate an editor replacing the working registry after parsing and before
        # the run directory is created. Keep that edit visible until build starts.
        registry = self.repo / ".local/avatar-tests.json"
        mint_id, invoke = batch.uuid.uuid4, self.invoke
        original = None

        def edit_registry():
            nonlocal original
            original = registry.read_bytes()
            updated = json.loads(original)
            updated["cases"][0]["arguments"] = ["--no-avatar"]
            batch.write_json(registry, updated)
            return mint_id()

        def build_and_convert(command, **kwargs):
            if command[1] == "build":
                registry.write_bytes(original)
            return invoke(command, **kwargs)

        with mock.patch.object(batch.uuid, "uuid4", side_effect=edit_registry), \
             mock.patch.object(self, "invoke", side_effect=build_and_convert):
            code, report = self.run_batch([self.input.name])
        self.assertEqual("passed", report["conversionStatus"])
        self.assertEqual((1, "incomplete"), (code, report["status"]))
        saved = Path(report["packageDirectory"]).parent / "registry.json"
        self.assertEqual(original, saved.read_bytes())
        self.assertEqual(batch.sha256(saved), report["registrySha256"])
        self.assertNotIn("--no-avatar", report["cases"][0]["commands"][0]["arguments"])

    def test_selection_follows_cli_option_consumption(self):
        select = batch.avatar_registry.selected_avatar
        self.assertIsNone(select(["--transparent-cutout", "--avatar"]))
        self.assertEqual("LastName", select(["--AvAtAr", "First", "-O", "--avatar", "--AVATAR", "LastName"]))
        self.assertEqual("--avatar", select(["--avatar", "--avatar"]))
        self.assertIsNone(select(["--avatar", "First", "--Avatar", ""]))
        with self.assertRaises(ValueError):
            select(["--AVATAR"])

    def test_changed_input_is_not_collected(self):
        self.after_inspect = lambda: self.input.write_bytes(b"replaced input")
        code, report = self.run_batch([str(self.input)])
        self.assertEqual(1, code)
        self.assertEqual("failed", report["cases"][0]["validationStatus"])
        self.assertIn("input changed", report["cases"][0]["error"])
        self.assertEqual([], list(Path(report["packageDirectory"]).iterdir()))

    def test_package_replaced_during_inspection_is_not_collected(self):
        def replace_package():
            package = next(self.repo.glob(".tmp_verify/all-avatar-conversions/*/cases/case-0/output/*.resonitepackage"))
            package.write_bytes(b"replacement package")

        self.after_inspect = replace_package
        code, report = self.run_batch([str(self.input)])
        self.assertEqual(1, code)
        self.assertEqual("failed", report["cases"][0]["status"])
        self.assertIn("hash differs", report["cases"][0]["error"])
        self.assertEqual([], list(Path(report["packageDirectory"]).iterdir()))

    def test_failed_copy_does_not_publish_partial_package(self):
        def fail_copy(source, target):
            Path(target).write_bytes(b"partial")
            raise OSError("copy interrupted")

        with mock.patch.object(batch.shutil, "copy2", side_effect=fail_copy):
            code, report = self.run_batch([str(self.input)])
        self.assertEqual(1, code)
        self.assertIn("copy interrupted", report["cases"][0]["error"])
        self.assertEqual([], list(Path(report["packageDirectory"]).iterdir()))

    def test_relative_input_uses_registry_directory_for_hash_and_conversion(self):
        (self.caller / self.input.name).write_bytes(b"different avatar at the same relative path")
        code, report = self.run_batch([self.input.name])
        self.assertEqual((1, "incomplete"), (code, report["status"]))
        self.assertEqual([str(self.input)], self.converted)
        self.assertEqual(str(self.input), report["cases"][0]["inputPath"])
        self.assertEqual(batch.sha256(self.input), report["cases"][0]["inputSha256"])
        self.assertEqual(1, len(list(Path(report["packageDirectory"]).glob("*.resonitepackage"))))

    def test_absolute_input_preserved(self):
        code, report = self.run_batch([str(self.input)])
        self.assertEqual((1, {"not-captured": 1}), (code, report["unityComparisonSummary"]))
        self.assertEqual([str(self.input)], self.converted)
        self.assertEqual("passed", report["cases"][0]["status"])

    def test_missing_relative_input_does_not_prevent_next_conversion(self):
        code, report = self.run_batch(["missing.vrm", self.input.name])
        self.assertEqual(1, code)
        self.assertEqual(["failed", "passed"], [item["status"] for item in report["cases"]])
        self.assertEqual([str(self.input)], self.converted)
        self.assertEqual((1, 1), (report["passed"], report["failed"]))


class SavedBlinkTests(BatchFixture, unittest.TestCase):
    def compare(self, capture, saved, *, vrm=False, prefix=(), inventory=(), author_paths=(), legacy=False):
        if not vrm:
            self.input = self.input.rename(self.input.with_suffix(".unitypackage"))
        self.smoke, self.saved = self.root / "ExpressionSmoke.exe", saved
        self.smoke.touch()
        model_root = ["CenteredRoot"]
        bones = {"hips": "Rig/Hips", "head": "Rig/Hips/Spine/Head"}
        renderers = []
        for binding in saved:
            path = binding.get("RendererPath")
            if path is not None and path not in renderers:
                renderers.append(path)
        self.evidence = {
            "modelRoot": model_root,
            "rigPaths": {role: [*model_root, *prefix, *path.split("/")] for role, path in bones.items()},
            "rendererPaths": [*inventory, *renderers],
        } if not legacy else {}
        if capture is None:
            comparison = {"status": "not-captured"}
        else:
            projection = {"status": "captured", "bindings": capture}
            comparison = {"status": "matched", "blinkComparison": {
                "status": "matched", "expected": projection, "actual": projection, "differences": []}}
        if vrm:
            reference = self.root / "univrm-bones.json"
            batch.write_json(reference, {"bones": [dict(role=role.capitalize(), path=path) for role, path in bones.items()]})
            comparison.update(projection="vrm-humanoid", bonesAndVisibilityPath=str(reference),
                              bonesAndVisibilitySha256=batch.sha256(reference))
        else:
            reference = self.root / "unity-structure.json"
            paths = {*author_paths, *bones.values(), *(b["path"] for b in capture or [])}
            batch.write_json(reference, {"sections": {"transforms": [
                dict(path="", name="Avatar", parent=""),
                *(dict(path=path, name=path.split("/")[-1], parent="r") for path in sorted(paths - {""})),
            ]}})
            comparison.update(expectedPath=str(reference), expectedSha256=batch.sha256(reference))
        with mock.patch.object(batch, "compare_unity", return_value=(comparison, None)):
            return self.run_batch([str(self.input)], extra_args=["--blink-smoke", str(self.smoke)])

    def invoke(self, command, *, cwd=None, **kwargs):
        if command[0] != str(self.smoke):
            return super().invoke(command, cwd=cwd, **kwargs)
        _, mode, output, package = command
        self.assertEqual("--blink", mode)
        batch.write_json(Path(output) / "blink.json", {"status": "verified" if self.saved else "absent",
                                                       "bindings": self.saved, "packageSha256": batch.sha256(package),
                                                       **self.evidence})
        return subprocess.CompletedProcess(command, 0)

    def test_inferred_blink_must_survive_on_the_selected_renderer_and_channel(self):
        target = dict(path="Body", shape="Blink", index=3, side="Combined")
        absent = dict(status="captured", bindings=[])
        inferred = dict(absent, fallback=dict(source="packaged-pose", bindings=[target]))
        unity = dict(blinkComparison=dict(status="matched", expected=absent, actual=inferred))
        saved = dict(RendererPath=["Body"], Side="Combined", Shape="Blink", ShapeIndex=3)
        with mock.patch.object(batch, 'saved_renderer_paths', return_value={("Body",): "Body"}):
            result = batch.compare_saved_blink(unity, dict(bindings=[saved]))
            self.assertEqual("matched", result["status"])
            self.assertEqual("packaged-pose", result["fallbackSource"])
            for bindings in ([], [dict(saved, ShapeIndex=2)], [dict(saved, Shape="Other")]):
                self.assertEqual("different", batch.compare_saved_blink(unity, dict(bindings=bindings))["status"])

    def test_missing_saved_blink_fails_even_when_unity_and_parser_match(self):
        target = dict(path="Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [])
        item, = report["cases"]
        self.assertEqual((1, "passed", "failed"), (code, report["conversionStatus"], report["status"]))
        self.assertEqual("matched", item["unityComparison"]["blinkComparison"]["status"])
        self.assertEqual("absent", item["blink"]["status"])
        self.assertEqual({"status": "different", "differences": [
            {"kind": "missing", "path": "Face", "side": "Combined", "shape": "Blink", "index": 0, "count": 1}
        ]}, item["blink"]["sourceComparison"])

    def test_motion_on_a_different_shape_does_not_replace_the_expected_blink(self):
        target = dict(path="Head/Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=["CenteredRoot", "Head", "Face"],
                 Shape="Unrelated", ShapeIndex=0)])
        item, = report["cases"]
        self.assertEqual((1, "failed"), (code, report["status"]))
        self.assertEqual("verified", item["blink"]["status"])
        self.assertEqual("different", item["blink"]["sourceComparison"]["status"])

    def test_motion_on_a_different_renderer_does_not_replace_the_expected_blink(self):
        target = dict(path="Head/Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=["CenteredRoot", "Pet", "Face"],
                 Shape="Blink", ShapeIndex=0)])
        item, = report["cases"]
        self.assertEqual("verified", item["blink"]["status"])
        comparison = item["blink"]["sourceComparison"]
        self.assertEqual("different", comparison["status"])
        self.assertEqual([("missing", "Head/Face"), ("unexpected", "Pet/Face")],
                         [(d["kind"], d["path"]) for d in comparison["differences"]])
        self.assertEqual((1, "failed"), (code, report["status"]))

    def test_legacy_motion_report_without_renderer_path_remains_incomplete(self):
        target = dict(path="Head/Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", Shape="Blink", ShapeIndex=0)], legacy=True)
        item, = report["cases"]
        self.assertEqual("verified", item["blink"]["status"])
        self.assertEqual("unverified", item["blink"]["sourceComparison"]["status"])
        self.assertEqual((1, "incomplete"), (code, report["status"]))

    def test_nested_vrchat_renderer_uses_independently_anchored_fbx_root(self):
        target = dict(path="Head/Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=["CenteredRoot", "RootNode", "Avatar", "Head", "Face"],
                 Shape="Blink", ShapeIndex=0)], prefix=("RootNode", "Avatar"))
        self.assertEqual("matched", report["cases"][0]["blink"]["sourceComparison"]["status"])
        self.assertEqual((0, "passed"), (code, report["status"]))

    def test_competing_anchored_fbx_roots_do_not_prove_a_renderer_mismatch(self):
        target = dict(path="Avatar/Head/Face", shape="Blink", index=0, side="Combined")
        saved = ["CenteredRoot", "RootNode", "Avatar", "Head", "Face"]
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=saved, Shape="Blink", ShapeIndex=0)],
            prefix=("RootNode", "Avatar"),
            author_paths=("Avatar", "Avatar/Head", "Avatar/Rig/Hips", "Avatar/Rig/Hips/Spine/Head"))
        blink = report["cases"][0]["blink"]
        self.assertEqual("verified", blink["status"])
        self.assertEqual({"status": "unverified", "differences": [], "unresolvedRendererPaths": [saved]},
                         blink["sourceComparison"])
        self.assertEqual((1, "incomplete"), (code, report["status"]))

    def test_competing_anchored_fbx_roots_do_not_prove_a_renderer_match(self):
        target = dict(path="Head/Face", shape="Blink", index=0, side="Combined")
        saved = ["CenteredRoot", "RootNode", "Avatar", "Head", "Face"]
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=saved, Shape="Blink", ShapeIndex=0)],
            prefix=("RootNode", "Avatar"),
            author_paths=("Avatar", "Avatar/Head", "Avatar/Head/Face", "Avatar/Rig/Hips", "Avatar/Rig/Hips/Spine/Head"))
        blink = report["cases"][0]["blink"]
        self.assertEqual("verified", blink["status"])
        self.assertEqual({"status": "unverified", "differences": [], "unresolvedRendererPaths": [saved]},
                         blink["sourceComparison"])
        self.assertEqual((1, "incomplete"), (code, report["status"]))

    def test_authored_avatar_parent_is_preserved_under_an_anchored_fbx_root(self):
        target = dict(path="Avatar/Head/Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=["CenteredRoot", "RootNode", "Avatar", "Head", "Face"],
                 Shape="Blink", ShapeIndex=0)], prefix=("RootNode",), author_paths=("Avatar", "Avatar/Head"))
        self.assertEqual("matched", report["cases"][0]["blink"]["sourceComparison"]["status"])
        self.assertEqual((0, "passed"), (code, report["status"]))

    def test_unanchored_fbx_root_does_not_certify_a_renderer_by_suffix(self):
        target = dict(path="Head/Face", shape="Blink", index=0, side="Combined")
        saved = ["CenteredRoot", "RootNode", "Head", "Face"]
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=saved, Shape="Blink", ShapeIndex=0)])
        item, = report["cases"]
        self.assertEqual("verified", item["blink"]["status"])
        self.assertEqual({"status": "unverified", "differences": [], "unresolvedRendererPaths": [saved]},
                         item["blink"]["sourceComparison"])
        self.assertEqual((1, "incomplete"), (code, report["status"]))

    def test_authored_rootnode_parent_is_preserved_when_its_renderer_path_is_unique(self):
        target = dict(path="RootNode/Head/Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=["CenteredRoot", "RootNode", "Head", "Face"],
                 Shape="Blink", ShapeIndex=0)], author_paths=("RootNode", "RootNode/Head"))
        self.assertEqual("matched", report["cases"][0]["blink"]["sourceComparison"]["status"])
        self.assertEqual((0, "passed"), (code, report["status"]))

    def test_authored_rootnode_cannot_disambiguate_a_competing_fbx_wrapper(self):
        target = dict(path="RootNode/Head/Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=["CenteredRoot", "RootNode", "Head", "Face"],
                 Shape="Blink", ShapeIndex=0)], prefix=("RootNode",),
            author_paths=("RootNode", "RootNode/Head", "Head/Face"))
        self.assertEqual("unverified", report["cases"][0]["blink"]["sourceComparison"]["status"])
        self.assertEqual((1, "incomplete"), (code, report["status"]))

    def test_competing_renderer_under_a_different_wrapper_leaves_identity_unresolved(self):
        target = dict(path="Head/Face", shape="Blink", index=0, side="Combined")
        code, report = self.compare([target], [
            dict(Side="Combined", Renderer="Face", RendererPath=["CenteredRoot", "RootNode", "Head", "Face"],
                 Shape="Blink", ShapeIndex=0)], prefix=("RootNode",), inventory=(["CenteredRoot", "Head", "Face"],))
        self.assertEqual("unverified", report["cases"][0]["blink"]["sourceComparison"]["status"])
        self.assertEqual((1, "incomplete"), (code, report["status"]))

    def test_capture_with_no_bindings_matches_a_saved_package_with_no_bindings(self):
        code, report = self.compare([], [])
        item, = report["cases"]
        self.assertEqual((0, "passed"), (code, report["status"]))
        self.assertEqual("absent", item["blink"]["status"])
        self.assertEqual("matched", item["blink"]["sourceComparison"]["status"])

    def test_absence_without_a_capture_remains_incomplete(self):
        code, report = self.compare(None, [])
        item, = report["cases"]
        self.assertEqual((1, "incomplete"), (code, report["status"]))
        self.assertEqual("absent", item["blink"]["status"])
        self.assertNotIn("sourceComparison", item["blink"])

    def test_vrm_separate_eyes_take_precedence_over_combined(self):
        capture = [dict(path="Head/Face", shape=shape, index=index, side=side)
                   for side, shape, index in [("Combined", "Blink", 0), ("Left", "Blink_L", 1), ("Right", "Blink_R", 2)]]
        code, report = self.compare(capture, [
            dict(Side=side, Renderer="Face", RendererPath=["CenteredRoot", "ROOT", "Head", "Face"],
                 Shape=shape, ShapeIndex=index)
            for side, shape, index in [("Left", "Blink_L", 1), ("Right", "Blink_R", 2)]],
            vrm=True, prefix=("ROOT",))
        self.assertEqual((0, "passed"), (code, report["status"]))
        self.assertEqual("matched", report["cases"][0]["blink"]["sourceComparison"]["status"])


class UnityBatchTests(BatchFixture, unittest.TestCase):
    def setUp(self):
        super().setUp()
        self.input = self.input.with_suffix(".unitypackage")
        self.input.write_bytes(b"invented package; no external assets")
        self.coverage = self.root / "coverage.json"
        self.reference = {"id": "case-0", "inputPath": str(self.input), "status": "captured",
                          "inputSha256": batch.sha256(self.input)}
        self.parity = "matched"
        self.replay_metadata = {"blinkComparison": {"status": "matched"}}
        self.replayed = []

    def invoke(self, command, *, cwd, **kwargs):
        if command[0] == batch.sys.executable:
            manifest = json.loads(Path(command[3]).read_text(encoding="utf-8"))
            self.replayed.append(manifest["cases"][0])
            output = Path(command[command.index("--output") + 1])
            output.mkdir()
            binary = Path(command[command.index("--reference-dump") + 1])
            batch.write_json(output / "report.json", {
                "converterSha256": batch.sha256(binary.with_name("ResoPon.dll")),
                "librarySha256": batch.avatar_registry.library_hashes(binary.parent),
                "cases": [{"id": "case-0", "status": self.parity, "differences": int(self.parity == "different"),
                           **self.replay_metadata}]})
            return subprocess.CompletedProcess(command, int(self.parity != "matched"))
        return super().invoke(command, cwd=cwd, **kwargs)

    def compare(self):
        batch.write_json(self.coverage, {"format": "resopon.unity-resolved-coverage", "schemaVersion": 1,
                                         "cases": [self.reference]})
        before = self.coverage.read_bytes()
        code, report = self.run_batch([str(self.input)], {
            "unityResolvedCollection": {"coveragePath": str(self.coverage)}, "arguments": ["--avatar", "Chosen"]})
        self.assertEqual(before, self.coverage.read_bytes())
        return code, report

    def test_match_includes_selection_and_current_converter(self):
        code, report = self.compare()
        self.assertEqual(0, code)
        self.assertEqual({"matched": 1}, report["unityComparisonSummary"])
        self.assertEqual(["--avatar", "Chosen"], self.replayed[0]["conversionArguments"])
        self.assertEqual("passed", report["status"])

    def test_difference_fails_validation_but_collects_converted_package(self):
        self.parity = "different"
        code, report = self.compare()
        self.assertEqual(1, code)
        self.assertEqual("passed", report["conversionStatus"])
        self.assertEqual("failed", report["status"])
        self.assertTrue(Path(report["cases"][0]["outputPackage"]).is_file())

    def test_legacy_baseline_preserves_field_match_and_marks_validation_incomplete(self):
        self.replay_metadata["blinkComparison"] = {"status": "not-captured"}
        code, report = self.compare()
        self.assertEqual(1, code)
        self.assertEqual({"matched": 1}, report["unityComparisonSummary"])
        self.assertEqual({"not-captured": 1}, report["blinkComparisonSummary"])
        self.assertEqual({"incomplete": 1}, report["validationSummary"])

    def test_external_dependency_match_is_incomplete_for_the_converted_archive(self):
        self.replay_metadata["dependencyScope"] = "archive plus captured project dependencies"
        code, report = self.compare()
        self.assertEqual(1, code)
        self.assertEqual("incomplete", report["status"])
        self.assertEqual("passed", report["conversionStatus"])
        self.assertEqual({"matched": 1}, report["unityComparisonSummary"])
        self.assertEqual({"incomplete": 1}, report["validationSummary"])

    def test_changed_dependency_after_match_is_not_collected(self):
        dependency = self.root / "Model.fbx"
        dependency.write_bytes(b"original model")
        self.reference["dependencyFiles"] = {str(dependency): batch.sha256(dependency)}
        self.after_inspect = lambda: dependency.write_bytes(b"edited model")
        code, report = self.compare()
        self.assertEqual(1, code)
        self.assertIn("dependency changed", report["cases"][0]["error"])
        self.assertEqual([], list(Path(report["packageDirectory"]).iterdir()))

    def test_created_project_file_after_match_is_not_collected(self):
        manifest = self.root / "packages-lock.json"
        self.reference["projectFiles"] = {str(manifest): None}
        self.after_inspect = lambda: manifest.write_text("{}")
        code, report = self.compare()
        self.assertEqual(1, code)
        self.assertIn("configuration changed", report["cases"][0]["error"])
        self.assertEqual([], list(Path(report["packageDirectory"]).iterdir()))

    def test_missing_capture_is_incomplete(self):
        self.reference.update(status="failed", reason="Missing script")
        code, report = self.compare()
        self.assertEqual(1, code)
        self.assertEqual("incomplete", report["status"])
        self.assertEqual("Missing script", report["cases"][0]["unityComparison"]["reason"])
        self.assertEqual([], self.replayed)

    def test_wrong_input_cannot_pass_using_same_case_id(self):
        self.reference["inputPath"] = str(self.root / "different.unitypackage")
        code, report = self.compare()
        self.assertEqual(1, code)
        self.assertEqual("failed", report["cases"][0]["unityComparison"]["status"])
        self.assertEqual([], self.replayed)

    def test_unregistered_capture_is_not_a_match(self):
        code, report = self.run_batch([str(self.input)])
        self.assertEqual(1, code)
        self.assertEqual({"not-captured": 1}, report["unityComparisonSummary"])
        self.assertEqual("incomplete", report["status"])

    def test_unsupported_is_incomplete(self):
        self.parity = "unsupported"
        code, report = self.compare()
        self.assertEqual(1, code)
        self.assertEqual("incomplete", report["status"])


if __name__ == "__main__":
    unittest.main()
