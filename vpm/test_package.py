import json
import subprocess
import sys
import unittest
from pathlib import Path
from struct import pack, pack_into
from tempfile import TemporaryDirectory
from unittest.mock import patch
from zipfile import ZipFile
import package as vpm
from release_version import git_tags, release_plan


def versioned_executable(version):
    """Build a PE32+ test file with a Windows version resource."""
    def block(name, value=b"", children=(), binary=False):
        data = b"\0" * 6 + (name + "\0").encode("utf-16-le")
        data = data.ljust((len(data) + 3) & ~3, b"\0") + value
        for child in children:
            data = data.ljust((len(data) + 3) & ~3, b"\0") + child
        return pack("<HHH", len(data), len(value) // (1 if binary else 2), int(not binary)) + data[6:]

    text = [block("FileVersion", "1.2.3\0".encode("utf-16-le"))]
    if version is not None:
        text.append(block("ProductVersion", (version + "\0").encode("utf-16-le")))
    table = block("040904B0", children=text)
    strings = block("StringFileInfo", children=(table,))
    translation = block("Translation", pack("<HH", 0x409, 0x4B0), binary=True)
    variables = block("VarFileInfo", children=(translation,))
    fixed = pack("<13I", 0xFEEF04BD, 0x10000, *([0] * 11))
    info = block("VS_VERSION_INFO", fixed, (strings, variables), binary=True)

    rva, raw = 0x1000, 0x200
    resource = b"".join(pack("<12xHHII", 0, 1, identifier, target)
                        for identifier, target in ((16, 0x80000018), (1, 0x80000030), (0x409, 72)))
    resource += pack("<IIII", rva + 88, len(info), 0, 0) + info
    headers = bytearray(raw)
    pack_into("<2s58xI", headers, 0, b"MZ", 0x80)
    pack_into("<4sHH12xHH", headers, 0x80, b"PE\0\0", 0x8664, 1, 0xF0, 2)
    optional = 0x98
    pack_into("<H", headers, optional, 0x20B)
    pack_into("<II", headers, optional + 32, 0x1000, 0x200)
    pack_into("<II", headers, optional + 56, 0x2000, raw)
    pack_into("<I", headers, optional + 108, 16)
    pack_into("<II", headers, optional + 112 + 16, rva, len(resource))
    raw_size = (len(resource) + 0x1FF) & ~0x1FF
    pack_into("<8sIIII12xI", headers, optional + 0xF0,
              b".rsrc", len(resource), rva, raw_size, raw, 0x40000040)
    return bytes(headers) + resource.ljust(raw_size, b"\0")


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

    def test_requires_published_executable(self):
        for missing in (True, False):
            if not missing:
                self.exe.touch()
            with self.assertRaisesRegex(ValueError, "Publish ResoPon.exe"):
                vpm.build("v1.2.3", self.output)
            self.assertFalse(list(self.output.glob("*.zip")))

    def test_rejects_wrong_product_version(self):
        self.exe.write_bytes(versioned_executable("1.2.3-rc.1"))
        with self.assertRaisesRegex(ValueError, r"1\.2\.3-rc\.1.*1\.2\.3-rc\.2"):
            vpm.build("v1.2.3-rc.2", self.output)
        self.assertFalse(list(self.output.glob("*.zip")))

    def test_requires_readable_product_version(self):
        valid = versioned_executable("1.2.3")
        cases = {
            "file version only": versioned_executable(None),
            "empty product version": versioned_executable(""),
            "truncated version resource": valid[:0x240],
            "PE bytes outside an executable": b"test executable" + valid,
        }
        for label, binary in cases.items():
            with self.subTest(label=label):
                self.exe.write_bytes(binary)
                with self.assertRaisesRegex(ValueError, "ProductVersion"):
                    vpm.build("v1.2.3", self.output)
                self.assertFalse(list(self.output.glob("*.zip")))

    def test_cli_rejects_wrong_product_version(self):
        self.exe.write_bytes(versioned_executable("1.2.3"))
        result = subprocess.run(
            [sys.executable, vpm.__file__, "v1.2.3-rc.1", "--output", self.output],
            capture_output=True, text=True,
        )
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("ProductVersion", result.stderr)
        self.assertFalse(list(self.output.glob("*.zip")))

    def test_package(self):
        for tag in ("v2026.12.11.0151", "v1.02.3", "v1.2.3-01", "1.2.3", "v1.2"):
            with self.assertRaisesRegex(ValueError, "Expected vMAJOR"):
                vpm.build(tag, self.output)
        self.exe.write_bytes(versioned_executable("1.2.3"))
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
        self.exe.write_bytes(versioned_executable("1.3.0-rc.1"))
        with ZipFile(vpm.build("v1.3.0-rc.1", self.output)) as package:
            self.assertEqual(guid, package.read("Editor/ResoPonLogo.png.meta"))

    def test_local_release_output(self):
        output = self.output / "release assets"
        output.mkdir()
        for version in ("1.0.0", "1.1.0-alpha.1"):
            executable = versioned_executable(version)
            (output / "ResoPon.exe").write_bytes(executable)
            subprocess.run([sys.executable, vpm.__file__, f"v{version}", "--output", output], check=True)
            archive = output / f"ResoPon.Unity-{version}.zip"
            with ZipFile(archive) as package:
                self.assertEqual(json.loads(package.read("package.json"))["version"], version)
                self.assertEqual(package.read("Tools~/ResoPon.exe"), executable)


if __name__ == "__main__":
    unittest.main()
