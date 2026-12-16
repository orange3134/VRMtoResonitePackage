import json
import subprocess
import sys
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
from zipfile import ZipFile
import package as vpm
from release_version import git_tags, release_plan


class ReleaseVersionTests(unittest.TestCase):
    def test_first_release_ignores_calendar_tags(self):
        with patch("subprocess.check_output", side_effect=[
            b"v2026.12.15.2317\n", b"abc\trefs/tags/v2026.12.11.0151\n"
        ]):
            plan = release_plan(git_tags())
        self.assertEqual(next(iter(plan["choices"].values())), "v1.0.0")

    def test_stable_bumps_and_numeric_sort(self):
        choices = release_plan({"v1.9.0", "v1.10.2", "v1.10.2-rc.2"})["choices"]
        self.assertEqual(next(iter(choices)), "Patch")
        self.assertEqual(choices["Patch"], "v1.10.3")
        self.assertEqual(choices["Minor"], "v1.11.0")
        self.assertEqual(choices["Major"], "v2.0.0")
        self.assertEqual(choices["Alpha"], "v1.11.0-alpha.1")

    def test_remote_and_local_prereleases(self):
        with patch("subprocess.check_output", side_effect=[
            b"v1.2.3\nv1.3.0-alpha.9\n", b"abc\trefs/tags/v1.3.0-alpha.10\n"
        ]):
            plan = release_plan(git_tags())
        self.assertEqual(plan["current"], "v1.3.0-alpha.10")
        self.assertEqual(plan["choices"], {
            "Alpha": "v1.3.0-alpha.11", "Beta": "v1.3.0-beta.1", "RC": "v1.3.0-rc.1",
            "Stable": "v1.3.0", "Patch": "v1.2.4",
        })

    def test_stage_progression_and_patch_candidate(self):
        beta = release_plan({"v1.0.0-beta.2"})["choices"]
        self.assertEqual(list(beta), ["Beta", "RC", "Stable"])
        self.assertEqual(beta["Beta"], "v1.0.0-beta.3")
        rc = release_plan({"v1.0.0", "v1.0.1-rc.1"})["choices"]
        self.assertEqual(rc, {"RC": "v1.0.1-rc.2", "Stable": "v1.0.1"})


class DistributionTests(unittest.TestCase):
    def setUp(self):
        (vpm.ROOT / ".tmp_verify").mkdir(exist_ok=True)
        folder = TemporaryDirectory(dir=vpm.ROOT / ".tmp_verify")
        self.addCleanup(folder.cleanup)
        self.output = Path(folder.name)
        self.exe = self.output / "ResoPon.exe"
        self.exe.write_bytes(b"test executable")

    def test_requires_published_executable(self):
        self.exe.unlink()
        for missing in (True, False):
            if not missing:
                self.exe.touch()
            with self.assertRaisesRegex(ValueError, "Publish ResoPon.exe"):
                vpm.build("v1.2.3", self.output)
            self.assertFalse(list(self.output.glob("*.zip")))

    def test_package(self):
        for tag in ("v2026.12.11.0151", "v1.02.3", "v1.2.3-01", "1.2.3", "v1.2"):
            with self.assertRaises(ValueError):
                vpm.build(tag, self.output)
        archive = vpm.build("v1.2.3", self.output)
        with ZipFile(archive) as package:
            manifest = json.loads(package.read("package.json"))
            self.assertEqual(manifest["name"], "jp.pipipigiken.resopon")
            self.assertEqual(manifest["version"], "1.2.3")
            assembly = json.loads(package.read("Editor/ResoPon.Editor.asmdef"))
            self.assertEqual(assembly["includePlatforms"], ["Editor"])
            self.assertTrue(all(entry.create_system == 3 for entry in package.infolist()))
            self.assertEqual(sum(name.endswith(".cs") for name in package.namelist()), 10)
            self.assertIn(b"YOUR", package.read("THIRD-PARTY-NOTICES.md"))
            self.assertEqual(package.read("Tools~/ResoPon.exe"), self.exe.read_bytes())
            self.assertNotIn("Tools~/ResoPon.exe.meta", package.namelist())
            for name in package.namelist():
                if not name.endswith(".meta") and not name.startswith("Tools~/"):
                    self.assertIn(name + ".meta", package.namelist())
            guid = package.read("Editor/ResoPonLogo.png.meta")
        with ZipFile(vpm.build("v1.3.0-rc.1", self.output)) as package:
            self.assertEqual(guid, package.read("Editor/ResoPonLogo.png.meta"))

    def test_local_release_output(self):
        output = self.output / "release assets"
        output.mkdir()
        for version in ("1.0.0", "1.1.0-alpha.1"):
            (output / "ResoPon.exe").write_bytes(version.encode())
            subprocess.run([sys.executable, vpm.__file__, f"v{version}", "--output", output], check=True)
            archive = output / f"ResoPon.Unity-{version}.zip"
            with ZipFile(archive) as package:
                self.assertEqual(json.loads(package.read("package.json"))["version"], version)
                self.assertEqual(package.read("Tools~/ResoPon.exe"), version.encode())


if __name__ == "__main__":
    unittest.main()
