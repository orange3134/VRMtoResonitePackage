import json
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
from zipfile import ZipFile
import package as vpm


class DistributionTests(unittest.TestCase):
    def setUp(self):
        (vpm.ROOT / ".tmp_verify").mkdir(exist_ok=True)
        folder = TemporaryDirectory(dir=vpm.ROOT / ".tmp_verify")
        self.addCleanup(folder.cleanup)
        self.output = Path(folder.name)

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
            for name in package.namelist():
                if not name.endswith(".meta"):
                    self.assertIn(name + ".meta", package.namelist())
            guid = package.read("Editor/ResoPonLogo.png.meta")
        with ZipFile(vpm.build("v1.3.0-rc.1", self.output)) as package:
            self.assertEqual(guid, package.read("Editor/ResoPonLogo.png.meta"))

    def test_upload_and_retry(self):
        tag = "v1.0.0-alpha.1"
        archive = vpm.build(tag, self.output)
        assets = [dict(name="ResoPon.exe", state="uploaded", size=1)]
        release = dict(draft=False, prerelease=True, assets=assets)
        with patch.object(vpm, "gh", side_effect=[json.dumps(release), b""]) as gh:
            vpm.publish(tag, archive)
            gh.assert_called_with("release", "upload", tag, str(archive))
        assets.append(dict(name=archive.name, state="uploaded", size=1, url="test"))
        with patch.object(vpm, "gh", side_effect=[json.dumps(release), archive.read_bytes()]):
            vpm.publish(tag, archive)
        with patch.object(vpm, "gh", side_effect=[json.dumps(release), b"changed"]):
            with self.assertRaisesRegex(ValueError, "Conflicting asset"):
                vpm.publish(tag, archive)


if __name__ == "__main__":
    unittest.main()
