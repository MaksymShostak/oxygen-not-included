"""Exercise the source exporter in isolated real Git repositories."""

import contextlib
from functools import partial
import io
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest import mock
import zipfile
if __package__:
    from .git_fixture_environment import git_fixture_environment
else:
    from git_fixture_environment import git_fixture_environment

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import clean


class CleanScriptTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.child = self.root / "sub"
        self.child.mkdir()
        # A hook or Git-aware caller may have selected an index or repository elsewhere.
        self.git_env = git_fixture_environment(os.environ, self.root / "unused-hooks")
        self.tracked = self.root / "tracked"
        self.git("init", "--quiet")
        self.tracked.write_bytes(b"committed")
        (self.root / ".gitignore").write_bytes(b"ignored\nartifacts/\n")
        (self.root / ".gitattributes").write_bytes(b"exclude-me export-ignore\n")
        (self.root / "exclude-me").write_bytes(b"export rule")
        self.git("add", ".")
        self.git("-c", "user.name=Export Test", "-c", "user.email=test@example.invalid",
                 "commit", "--no-gpg-sign", "--quiet", "-m", "Fixture basis")
        self.tracked.write_bytes(b"staged")
        self.git("add", "tracked")
        self.tracked.write_bytes(b"working")
        (self.root / "ignored").write_bytes(b"ignored work")
        (self.root / "untracked").write_bytes(b"new work")
        self.index = self.git("ls-files", "--stage", "-z")

    def git(self, *args):
        return subprocess.check_output(["git", *args], cwd=self.root, env=self.git_env)

    def invoke(self, answer):
        with contextlib.chdir(self.child), mock.patch("builtins.input", side_effect=[answer]), \
                mock.patch.object(clean.subprocess, "run", partial(subprocess.run, env=self.git_env)), \
                contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            return clean.main()

    def assert_work_preserved(self):
        self.assertEqual(self.git("ls-files", "--stage", "-z"), self.index)
        self.assertEqual(self.tracked.read_bytes(), b"working")
        self.assertEqual((self.root / "ignored").read_bytes(), b"ignored work")
        self.assertEqual((self.root / "untracked").read_bytes(), b"new work")

    def test_declining_export_never_requests_a_worktree_or_index_change(self):
        for answer, expected in [("", 0), ("no", 0), ("anything", 0),
                                 (KeyboardInterrupt(), 130), (EOFError(), 1)]:
            with self.subTest(answer=answer):
                self.assertEqual(self.invoke(answer), expected)
                self.assertFalse((self.root / "artifacts").exists())
                self.assert_work_preserved()

    def test_export_from_subdirectory_uses_committed_bytes_and_export_rules(self):
        self.assertEqual(self.invoke("YES"), 0)
        destination = self.root / clean.ZIP_PATH
        with zipfile.ZipFile(destination) as archive:
            self.assertEqual(set(archive.namelist()), {".gitignore", ".gitattributes", "tracked"})
            self.assertEqual(archive.read("tracked"), b"committed")
        self.assertEqual(list(destination.parent.iterdir()), [destination])
        self.assert_work_preserved()

    def test_existing_archive_is_preserved(self):
        destination = self.root / clean.ZIP_PATH
        destination.parent.mkdir()
        destination.write_bytes(b"earlier archive")
        self.assertEqual(self.invoke("yes"), 1)
        self.assertEqual(destination.read_bytes(), b"earlier archive")
        self.assert_work_preserved()

    def test_linked_artifacts_directory_is_rejected_before_export(self):
        neighbor = self.root / "neighbor"
        neighbor.mkdir()
        destination = self.root / clean.ZIP_PATH.parent
        if os.name == "nt":
            subprocess.run(["cmd.exe", "/d", "/c", "mklink", "/j", "artifacts", "neighbor"],
                           cwd=self.root, env=self.git_env, check=True, capture_output=True)
        else:
            destination.symlink_to(neighbor, target_is_directory=True)
        try:
            self.assertEqual(self.invoke("yes"), 1)
            self.assertEqual(list(neighbor.iterdir()), [])
            self.assert_work_preserved()
        finally:
            if os.name == "nt":
                destination.rmdir()
            else:
                destination.unlink()

    def test_concurrent_destination_survives_publication_collision(self):
        run = subprocess.run
        destination = self.root / clean.ZIP_PATH

        def complete_git_then_publish_competitor(args, **kwargs):
            result = run(args, **kwargs)
            if args[:2] == ["git", "archive"]:
                destination.write_bytes(b"concurrent archive")
            return result

        with mock.patch.object(clean.subprocess, "run", side_effect=complete_git_then_publish_competitor):
            self.assertEqual(self.invoke("yes"), 1)
        self.assertEqual(destination.read_bytes(), b"concurrent archive")
        self.assertEqual(list(destination.parent.iterdir()), [destination])
        self.assert_work_preserved()

    def test_failed_archive_and_interruption_clean_only_owned_stage(self):
        for failure in [subprocess.CalledProcessError(1, "git archive"), KeyboardInterrupt()]:
            with self.subTest(failure=failure), mock.patch.object(clean.subprocess, "run", side_effect=failure):
                with self.assertRaises(type(failure)):
                    clean.export_commit(self.root, "HEAD")
            self.assertEqual(list((self.root / "artifacts").iterdir()), [])
            self.assert_work_preserved()

    def test_location_check_rejects_another_directory_or_file_without_changing_them(self):
        original = self.root / "original"
        alternate = self.root / "alternate"
        for directory in (original, alternate):
            directory.mkdir()
            (directory / "archive").write_bytes(b"fixture")
        one, two = original / "archive", alternate / "archive"
        clean._verify_archive_location(one, original.stat(), one.stat())
        for directory_identity, file_identity in [(original.stat(), two.stat()), (alternate.stat(), one.stat())]:
            with self.assertRaises(OSError):
                clean._verify_archive_location(two, directory_identity, file_identity)
        self.assertEqual(one.read_bytes(), two.read_bytes())

    @unittest.skipUnless(os.name == "posix", "Open POSIX directories can be renamed during export")
    def test_relocated_output_is_not_reported_as_an_archive_at_the_old_path(self):
        run = subprocess.run
        output = self.root / clean.ZIP_PATH.parent
        relocated = self.root / "relocated"

        def relocate_after_git(args, **kwargs):
            result = run(args, **kwargs)
            if args[:2] == ["git", "archive"]:
                output.rename(relocated)
                output.mkdir()
                (output / clean.ZIP_PATH.name).write_bytes(b"replacement")
            return result

        with mock.patch.object(clean.subprocess, "run", side_effect=relocate_after_git):
            self.assertEqual(self.invoke("yes"), 1)
        self.assertEqual((output / clean.ZIP_PATH.name).read_bytes(), b"replacement")
        self.assert_work_preserved()

    def test_publication_never_reopens_a_visible_staging_filename(self):
        native_link = os.link
        native_run = subprocess.run
        emitted = []

        def observe_git_output(args, **kwargs):
            result = native_run(args, **kwargs)
            if args[:2] == ["git", "archive"]:
                emitted.append(os.fstat(kwargs["stdout"].fileno()))
            return result

        def checked_link(source, destination, *args, **kwargs):
            # Linux can link an open anonymous file via procfs. A visible source
            # pathname here would lose the identity of the file Git actually wrote.
            self.assertRegex(os.fsdecode(source), r"^/proc/self/fd/[0-9]+$")
            self.assertIsInstance(kwargs.get("dst_dir_fd"), int)
            return native_link(source, destination, *args, **kwargs)

        with mock.patch.object(clean.os, "link", side_effect=checked_link), \
                mock.patch.object(clean.subprocess, "run", side_effect=observe_git_output):
            self.assertEqual(self.invoke("yes"), 0)
        self.assertEqual(len(emitted), 1)
        if sys.platform != "darwin":  # Darwin's atomic clone has its own file identity.
            self.assertTrue(os.path.samestat(emitted[0], (self.root / clean.ZIP_PATH).stat()))
        with zipfile.ZipFile(self.root / clean.ZIP_PATH) as archive:
            self.assertEqual(archive.read("tracked"), b"committed")

    def test_missing_git_is_an_error(self):
        with mock.patch.object(clean.subprocess, "check_output", side_effect=FileNotFoundError("git")):
            self.assertEqual(self.invoke("yes"), 1)


class CallerEnvironmentTests(unittest.TestCase):
    def test_fixture_leaves_a_callers_index_alone(self):
        with tempfile.TemporaryDirectory() as directory:
            index = Path(directory, "caller-index")
            index.write_bytes(b"sentinel owned by the caller")
            environment = {key: value for key, value in os.environ.items() if not key.upper().startswith("GIT_")}
            environment["GIT_INDEX_FILE"] = str(index)
            result = subprocess.run(
                [sys.executable, "-B", __file__, "CleanScriptTests.test_export_from_subdirectory_uses_committed_bytes_and_export_rules"],
                env=environment, capture_output=True, text=True, timeout=30)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(index.read_bytes(), b"sentinel owned by the caller")


if __name__ == "__main__":
    unittest.main()
