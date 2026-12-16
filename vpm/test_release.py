import os
import subprocess
import sys
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

from package import ROOT


class ReleaseSourceTests(unittest.TestCase):
    def setUp(self):
        (ROOT / ".tmp_verify").mkdir(exist_ok=True)
        temp = TemporaryDirectory(dir=ROOT / ".tmp_verify")
        self.addCleanup(temp.cleanup)
        self.repo = Path(temp.name) / "checkout"
        self.repo.mkdir()
        self.env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
        self.git("init", "-q")
        self.git("config", "commit.gpgSign", "false")
        self.git("config", "tag.gpgSign", "false")
        self.git("config", "user.name", "Release Test")
        self.git("config", "user.email", "test@example.invalid")
        self.git("init", "-q", "--bare", "../origin.git")
        self.git("remote", "add", "origin", "../origin.git")
        self.git("commit", "-qm", "first", "--allow-empty")

    def git(self, *args):
        return subprocess.check_output(["git", *args], cwd=self.repo, env=self.env, text=True).strip()

    def check_tag(self, tag, *args):
        return subprocess.run(
            [sys.executable, "-B", ROOT / "vpm/release_version.py", "--check-tag", tag, *args],
            cwd=self.repo, env=self.env, capture_output=True, text=True,
        )

    def test_annotated_tag_must_match_locally_and_on_origin(self):
        self.git("tag", "-a", "v1.0.0", "-m", "release")
        self.git("push", "-q", "origin", "refs/tags/v1.0.0")
        result = self.check_tag("v1.0.0")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout.strip(), self.git("rev-parse", "HEAD"))
        self.assertNotEqual(self.check_tag("v1.0.0", "--create").returncode, 0)
        self.git("commit", "-qm", "second", "--allow-empty")
        self.git("tag", "-f", "v1.0.0")
        self.assertNotEqual(self.check_tag("v1.0.0").returncode, 0)

    def test_local_tag_and_uncommitted_sources(self):
        self.git("tag", "v1.0.0")
        self.git("commit", "-qm", "second", "--allow-empty")
        self.assertNotEqual(self.check_tag("v1.0.0").returncode, 0)
        self.assertNotEqual(self.check_tag("v1.02.0", "--create").returncode, 0)
        result = self.check_tag("v1.1.0-rc.1", "--create")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(self.git("tag", "--list"), "v1.0.0")
        (self.repo / "Untracked.cs").write_text("class NewType {}")
        self.assertNotEqual(self.check_tag("v1.1.0-rc.1", "--create").returncode, 0)
        self.git("add", "Untracked.cs")
        self.assertNotEqual(self.check_tag("v1.1.0-rc.1", "--create").returncode, 0)


if __name__ == "__main__":
    unittest.main()
