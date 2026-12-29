"""Rehearse CI against GitVersion in a local, temporary Git repository."""

import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

from code_version import version_for_checkout


class VersionTests(unittest.TestCase):
    def setUp(self):
        config = Path(__file__).resolve().parents[1] / "GitVersion.yml"
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.addCleanup(os.chdir, Path.cwd())
        os.chdir(temp.name)
        self.git("init", "-b", "main")
        self.git("config", "user.name", "Local build")
        self.git("config", "user.email", "build@example.invalid")
        self.git("config", "commit.gpgsign", "false")
        self.git("config", "tag.gpgsign", "false")
        shutil.copy(config, "GitVersion.yml")
        self.git("add", "GitVersion.yml")
        self.git("commit", "-m", "Start")

    def git(self, *args):
        return subprocess.check_output(["git", *args], text=True, stderr=subprocess.STDOUT).strip()

    def commit(self):
        self.git("commit", "--allow-empty", "-m", "Change")
        return self.git("rev-parse", "HEAD")

    def merge(self, base, source):
        self.git("switch", base)
        self.git("merge", "--no-ff", source, "-m", f"Merge pull request #24 from owner/{source}")

    def test_nested_feature_push(self):
        self.git("switch", "-c", "develop")
        self.commit()
        branch = "feature/review/browser"
        self.git("switch", "-c", branch)
        self.commit()

        plan = version_for_checkout(branch)
        self.assertEqual(plan["tag"], "")
        self.assertRegex(plan["version"], r"^\d+\.\d+\.\d+-review-browser\.\d+$")

    def test_pull_request(self):
        self.git("switch", "-c", "develop")
        self.commit()
        self.git("switch", "-c", "feature/example")
        self.commit()
        self.assertEqual(version_for_checkout("feature/example")["tag"], "")
        self.merge("develop", "feature/example")
        self.git("switch", "-c", "pull/24/merge")
        self.assertEqual(version_for_checkout("pull/24/merge")["tag"], "")

    def test_fork_with_only_feature_history_builds_a_preview(self):
        branch = "feature/review/browser"
        self.git("branch", "-m", branch)
        revision = self.commit()
        expected = {"version": f"0.1.0-fork.g{revision[:12]}", "product_version": "0.1.0", "tag": ""}
        self.assertEqual(version_for_checkout(branch, fork=True), expected)
        self.git("switch", "-c", "pull/24/merge")
        self.assertEqual(version_for_checkout("pull/24/merge", fork=True), expected)
        with self.assertRaisesRegex(ValueError, "named branch"):
            version_for_checkout(branch, fork=True)

    def test_fork_with_remote_develop_uses_gitversion(self):
        self.git("update-ref", "refs/remotes/origin/develop", "HEAD")
        branch = "feature/example"
        self.git("branch", "-m", branch)
        self.commit()
        plan = version_for_checkout(branch, fork=True)
        self.assertRegex(plan["version"], r"^\d+\.\d+\.\d+-example\.\d+$")
        self.assertEqual(plan["tag"], "")

    def test_release_and_hotfix(self):
        self.git("switch", "-c", "develop")
        self.commit()
        self.assertEqual(version_for_checkout("develop")["tag"], "")
        for source in ("release/0.1.0", "hotfix/0.1.1"):
            target = source.split("/")[1]
            self.git("switch", "-c", source)
            head = self.commit()
            plan = version_for_checkout(source)
            self.assertEqual(plan["product_version"], target)
            self.assertEqual(plan["tag"], "")
            self.merge("main", source)
            with self.assertRaisesRegex(ValueError, "fork"):
                version_for_checkout("main", source, head, fork=True)
            with self.assertRaisesRegex(ValueError, "second merge parent"):
                version_for_checkout("main", source, "wrong")
            with self.assertRaisesRegex(ValueError, "Unexpected version"):
                version_for_checkout("main", "release/9.9.9", head)
            plan = version_for_checkout("main", source, head)
            self.assertEqual(plan["tag"], "v" + target)
            self.assertEqual(version_for_checkout("main")["tag"], "")
            self.git("tag", plan["tag"])
            self.assertEqual(version_for_checkout("main", source, head), plan)


if __name__ == "__main__":
    unittest.main()
