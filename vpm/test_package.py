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
            self.assertEqual(json.loads(package.read("package.json"))["version"], "1.2.3")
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

    def test_catalog(self):
        releases = [{"draft": False, "tag_name": "v2026.12.11.0151"}]
        data = {}
        for tag in ("v1.3.0-rc.1", "v1.0.0", "v1.2.3"):
            archive = vpm.build(tag, self.output)
            data[tag] = archive.read_bytes()
            assets = [dict(name=name, size=1, state="uploaded", url=tag,
                           browser_download_url=f"https://example.org/{tag}/{name}")
                      for name in ("ResoPon.exe", archive.name)]
            releases.append(dict(draft=False, prerelease='-' in tag, tag_name=tag, assets=assets))
        with patch.object(vpm, "gh", side_effect=lambda *args: data[args[-1]]):
            vpm.catalog(releases, archive, self.output, "https://example.org/")
            page = (self.output / "index.html").read_text(encoding="utf-8")
            self.assertIn("vcc://vpm/addRepo?url=https%3A%2F%2Fexample.org%2Findex.json", page)
            self.assertIn('id="download" href="https://example.org/v1.2.3/ResoPon.exe"', page)
            listing = json.loads((self.output / "index.json").read_bytes())
            versions = listing["packages"][vpm.NAME]["versions"]
            self.assertEqual(set(versions), {"1.0.0", "1.2.3", "1.3.0-rc.1"})
            data["v1.2.3"] = b"conflict"
            with self.assertRaises(ValueError):
                vpm.catalog(releases, archive, self.output, "https://example.org/")
            self.assertEqual(listing, json.loads((self.output / "index.json").read_bytes()))
        with patch.object(vpm, "gh", return_value=json.dumps(releases[-1])) as gh:
            vpm.publish("v1.2.3", archive)
            gh.assert_called_once()


if __name__ == "__main__":
    unittest.main()
