"""Exercise private reference integrity and the build-backed analysis boundary."""

import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools/ci"))
import oni_references as references
import codeql_build
import retail_player_probes


class GameReferenceIntegrityTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.managed = self.root / "game/Managed"
        self.managed.mkdir(parents=True)
        self.files = {"Assembly-CSharp.dll": b"fixture ONI bytes", "UnityEngine.CoreModule.dll": b"fixture Unity bytes"}
        for name, data in self.files.items():
            (self.managed / name).write_bytes(data)
        # These fixtures test byte identity, never replace production build references.
        declaration = patch.object(references, "declared_references", return_value=set(self.files))
        declaration.start()
        self.addCleanup(declaration.stop)
        self.catalog_path = self.root / "catalog.json"
        self.archive = references.snapshot(self.managed, "1.2.3", self.root / "packages", self.catalog_path)
        self.catalog = references.read_catalog(self.catalog_path)

    def repack(self, entries):
        target = self.root / "changed.nupkg"
        with zipfile.ZipFile(target, "w") as package:
            for name, data in entries.items():
                package.writestr(name, data)
        catalog = copy.deepcopy(self.catalog)
        catalog["package"].update(byteLength=target.stat().st_size, sha256=references.digest(target.read_bytes()))
        return target, catalog

    def entries(self):
        with zipfile.ZipFile(self.archive) as package:
            return {name: package.read(name) for name in package.namelist()}

    def test_snapshot_is_reproducible_and_contains_only_dlls_and_metadata(self):
        (self.managed / "player.log").write_text("private user data")
        second = references.snapshot(self.managed, "1.2.3", self.root / "second", self.root / "second.json")
        self.assertEqual(second.read_bytes(), self.archive.read_bytes())
        entries = self.entries()
        self.assertEqual(set(entries), {references.MANIFEST, references.PACKAGE_ID + ".nuspec",
                                       *("references/" + name for name in self.files)})
        metadata = ET.fromstring(entries[references.PACKAGE_ID + ".nuspec"])
        self.assertIsNone(metadata.find(".//repository"))

    def test_missing_production_dll_or_existing_package_is_rejected(self):
        with self.assertRaisesRegex(references.ReferenceError, "existing package"):
            references.snapshot(self.managed, "1.2.3", self.archive.parent, self.catalog_path)
        (self.managed / "Assembly-CSharp.dll").unlink()
        with self.assertRaisesRegex(references.ReferenceError, "lacks declared"):
            references.snapshot(self.managed, "1.2.3", self.root / "third", self.catalog_path)

    def test_acquisition_preserves_exact_original_bytes_and_refuses_overwrite(self):
        output = self.root / "acquired"
        managed = references.acquire(output, self.catalog, self.archive)
        self.assertEqual({p.name: p.read_bytes() for p in managed.iterdir()}, self.files)
        with self.assertRaisesRegex(references.ReferenceError, "new isolated"):
            references.acquire(output, self.catalog, self.archive)

    def test_corrupt_archive_fails_before_any_reference_is_written(self):
        self.archive.write_bytes(self.archive.read_bytes() + b"changed")
        output = self.root / "acquired"
        with self.assertRaisesRegex(references.ReferenceError, "pinned SHA-256"):
            references.acquire(output, self.catalog, self.archive)
        self.assertFalse(output.exists())

    def test_manifest_pin_cannot_be_bypassed_by_changing_archive_pin(self):
        entries = self.entries()
        entries[references.MANIFEST] += b" "
        archive, catalog = self.repack(entries)
        output = self.root / "acquired"
        with self.assertRaisesRegex(references.ReferenceError, "manifest.*pinned"):
            references.acquire(output, catalog, archive)
        self.assertFalse(output.exists())

    def test_unexpected_inventory_and_changed_dll_bytes_are_rejected(self):
        for extra in (False, True):
            with self.subTest(extra=extra):
                entries = self.entries()
                entries["unreviewed.targets" if extra else "references/Assembly-CSharp.dll"] = b"changed"
                archive, catalog = self.repack(entries)
                output = self.root / "acquired"
                with self.assertRaisesRegex(references.ReferenceError, "inventory|DLL.*manifest"):
                    references.acquire(output, catalog, archive)
                self.assertFalse(output.exists())

    def test_manifest_path_traversal_is_rejected_even_when_both_pins_match(self):
        entries = self.entries()
        manifest = json.loads(entries[references.MANIFEST])
        manifest["files"]["../outside.dll"] = manifest["files"].pop("Assembly-CSharp.dll")
        entries["references/../outside.dll"] = entries.pop("references/Assembly-CSharp.dll")
        entries[references.MANIFEST] = references.json_bytes(manifest)
        archive, catalog = self.repack(entries)
        catalog["manifestSha256"] = references.digest(entries[references.MANIFEST])
        with self.assertRaisesRegex(references.ReferenceError, "unsafe DLL path"):
            references.verified_contents(archive, catalog)

    def test_acquired_inventory_and_dll_changes_fail_validation(self):
        managed = references.acquire(self.root / "acquired", self.catalog, self.archive)
        manifest = json.loads((managed.parent / references.MANIFEST).read_bytes())
        (managed / "Assembly-CSharp.dll").write_bytes(b"changed")
        with self.assertRaisesRegex(references.ReferenceError, "reference has changed"):
            references.validate_directory(managed, manifest)
        (managed / "extra.dll").write_bytes(b"extra")
        with self.assertRaisesRegex(references.ReferenceError, "changed inventory"):
            references.validate_directory(managed, manifest)

    def test_floor_uses_a_complete_catalog_and_an_exact_changelist_version(self):
        self.catalog["package"]["version"] = "765432.0.0"
        self.assertEqual(references.selected_changelist(self.catalog), 765432)
        self.catalog["package"]["version"] = "765432.0.1"
        with self.assertRaises(references.ReferenceError):
            references.selected_changelist(self.catalog)
        self.catalog["schemaVersion"] = True
        self.catalog_path.write_bytes(references.json_bytes(self.catalog))
        with self.assertRaises(references.ReferenceError):
            references.read_catalog(self.catalog_path)
        self.catalog_path.write_text('{"package":{"version":"765432.0.0"}}')
        with self.assertRaises((KeyError, references.ReferenceError)):
            references.read_catalog(self.catalog_path)
        self.catalog_path.write_text('{"package":{"version":"1.0.0","version":"2.0.0"}}')
        with self.assertRaisesRegex(references.ReferenceError, "Duplicate"):
            references.read_catalog(self.catalog_path)

    def test_installed_identity_is_measured_independently_of_the_archive(self):
        references.verify_installed(self.managed, self.catalog)
        (self.managed / "Assembly-CSharp.dll").write_bytes(b"different installed game")
        with self.assertRaisesRegex(references.ReferenceError, "installed.*manifest"):
            references.verify_installed(self.managed, self.catalog)

    def test_duplicate_archive_member_is_rejected_even_with_a_matching_archive_pin(self):
        with self.assertWarns(UserWarning):
            with zipfile.ZipFile(self.archive, "a") as package:
                package.writestr("references/Assembly-CSharp.dll", self.files["Assembly-CSharp.dll"])
        self.catalog["package"].update(byteLength=self.archive.stat().st_size,
                                      sha256=references.digest(self.archive.read_bytes()))
        with self.assertRaisesRegex(references.ReferenceError, "duplicate"):
            references.verified_contents(self.archive, self.catalog)

    def test_native_download_uses_exact_data_only_package_and_transient_credentials(self):
        work = self.root / "download"
        work.mkdir()
        # The mock restore receives an explicit child environment. Keep fixture credentials
        # out of the process and preserve inherited empty Git configuration values on Windows.
        with patch.object(os, "environ", {**os.environ, "ONI_REFERENCES_TOKEN": "fixture-secret"}), \
                patch.object(references.subprocess, "run") as run:
            references.download(self.catalog, work)
        arguments = run.call_args.args[0]
        self.assertEqual(arguments[:2], ["dotnet", "restore"])
        self.assertNotIn("fixture-secret", " ".join(arguments))
        self.assertIn("Password=fixture-secret", run.call_args.kwargs["env"]["NuGetPackageSourceCredentials_OniReferences"])
        project = ET.parse(work / "References.csproj")
        self.assertEqual(project.findtext(".//TargetFramework"),
                         "net$(BundledNETCoreAppTargetFrameworkVersion)")
        self.assertEqual(project.find(".//PackageDownload").attrib,
                         {"Include": references.PACKAGE_ID, "Version": "[1.2.3]"})
        self.assertIsNone(project.find(".//PackageReference"))
        self.assertIsNotNone(ET.parse(work / "NuGet.Config").find(".//packageSources/clear"))
        for path in work.iterdir():
            self.assertNotIn("fixture-secret", path.read_text())

    def test_build_covers_every_authored_project_with_locked_fresh_compilation(self):
        tracked = subprocess.check_output(["git", "ls-files", "-z", "--", "*.csproj"], cwd=ROOT).decode().split("\0")
        expected = {str(ROOT / path) for path in tracked if path}
        commands = codeql_build.commands(ROOT, self.managed, self.root / "build")
        restores = [command for command in commands if command[1] == "restore"]
        builds = [command for command in commands if command[1] == "build"]
        self.assertEqual({command[2] for command in restores}, expected)
        self.assertEqual({command[2] for command in builds}, expected)
        self.assertTrue(any("/Source/" in path.replace("\\", "/") for path in expected))
        for command in restores:
            self.assertIn("--locked-mode", command)
        for command in builds:
            self.assertTrue({"--no-restore", "--no-incremental", "-p:UseSharedCompilation=false"} <= set(command))
            self.assertIn(f"-p:OniManagedAssemblyDirectory={self.managed}", command)


class BuildBackedWorkflowTests(unittest.TestCase):
    def setUp(self):
        self.workflow = json.loads((ROOT / ".github/workflows/codeql-csharp.yml").read_text())

    def assert_contract(self, workflow):
        self.assertEqual(workflow["permissions"], {})
        self.assertEqual(set(workflow["jobs"]), {"windows-probes", "analyze"})
        self.assertEqual(workflow["on"]["workflow_call"]["outputs"]["receipt"]["value"],
                         "${{ jobs.analyze.outputs.receipt }}")
        probes = workflow["jobs"]["windows-probes"]
        self.assertEqual(probes["runs-on"], "windows-latest")
        self.assertEqual(probes["permissions"], {"contents": "read", "packages": "read"})
        self.assertEqual(probes["env"], {"ONI_PLAN": "${{ inputs.plan }}", "ONI_LANGUAGE": "${{ inputs.language }}"})
        self.assertFalse({"if", "continue-on-error"} & probes.keys())
        probe_steps = probes["steps"]
        self.assertEqual(len(probe_steps), 6)
        self.assertFalse(probe_steps[0]["with"]["persist-credentials"])
        self.assertEqual(probe_steps[1]["uses"], "./.github/actions/setup-python")
        self.assertIn("checks.py validate", probe_steps[2]["run"])
        self.assertIn("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }", probe_steps[2]["run"])
        self.assertIn('language == "csharp" and language in plan["languages"]', probe_steps[2]["run"])
        self.assertIn('plan["checks"]["codeql"] and plan["eligibility"]["codeql"]', probe_steps[2]["run"])
        self.assertEqual(probe_steps[3]["with"], {"global-json-file": "global.json"})
        self.assertIn("oni_references.py acquire", probe_steps[4]["run"])
        self.assertEqual(probe_steps[4]["env"], {"ONI_REFERENCES_TOKEN": "${{ github.token }}"})
        self.assertIn("retail_player_probes.py", probe_steps[5]["run"])
        self.assertEqual(probe_steps[5]["env"], {
            "ONI_MANAGED_ASSEMBLY_DIRECTORY": "${{ steps.references.outputs.managed_directory }}",
        })
        for step in probe_steps:
            self.assertFalse({"if", "continue-on-error"} & step.keys())
        self.assertNotIn("upload-artifact", json.dumps(probes))

        job = workflow["jobs"]["analyze"]
        self.assertEqual(job.get("needs"), "windows-probes")
        self.assertEqual(job["permissions"], {"contents": "read", "packages": "read", "security-events": "write"})
        self.assertFalse({"if", "continue-on-error"} & job.keys())
        steps = job["steps"]
        self.assertEqual(len(steps), 9)
        self.assertIn("checks.py validate", steps[2]["run"])
        self.assertIn('language == "csharp"', steps[2]["run"])
        self.assertIn('plan["checks"]["codeql"] and plan["eligibility"]["codeql"]', steps[2]["run"])
        self.assertFalse(steps[0]["with"]["persist-credentials"])
        self.assertEqual(steps[3]["with"], {"global-json-file": "global.json"})
        self.assertRegex(steps[3]["uses"], r"^actions/setup-dotnet@[0-9a-f]{40}$")
        self.assertIn("oni_references.py acquire", steps[4]["run"])
        self.assertEqual(steps[4]["env"], {"ONI_REFERENCES_TOKEN": "${{ github.token }}"})
        self.assertEqual(steps[5]["with"], {"languages": "csharp", "build-mode": "manual", "tools": "linked"})
        self.assertRegex(steps[5]["uses"], r"^github/codeql-action/init@[0-9a-f]{40}$")
        self.assertEqual(steps[5]["uses"].split("@")[1], steps[7]["uses"].split("@")[1])
        self.assertIn("codeql_build.py", steps[6]["run"])
        self.assertEqual(steps[6]["env"]["ONI_MANAGED_ASSEMBLY_DIRECTORY"], "${{ steps.references.outputs.managed_directory }}")
        self.assertRegex(steps[7]["uses"], r"^github/codeql-action/analyze@[0-9a-f]{40}$")
        self.assertEqual(steps[7]["with"], {"category": "/language:csharp", "upload-database": False})
        self.assertEqual(steps[8]["env"], {"ONI_ANALYSIS_RESULT": "${{ steps.analysis.outcome }}"})
        self.assertEqual(steps[8]["run"], "python3 tools/ci/checks.py codeql-receipt")
        for step in steps:
            self.assertFalse({"if", "continue-on-error"} & step.keys())

    def test_workflow_builds_with_actual_references_before_analysis(self):
        self.assert_contract(self.workflow)
        root = (ROOT / ".github/workflows/oni-checks.yml").read_text()
        self.assertIn("packages: read", root.split("\n  codeql:")[1].split("\n  dependency:")[0])
        self.assertNotIn("packages:", root.split("\n  worker:")[1].split("\n  documentation:")[0])

    def test_windows_probe_failure_or_untrusted_execution_cannot_produce_a_receipt(self):
        for mutation in ("skip-dependency", "ignore-failure", "always-analyze", "omit-trust"):
            with self.subTest(mutation=mutation):
                changed = copy.deepcopy(self.workflow)
                jobs = changed["jobs"]
                if mutation == "skip-dependency":
                    jobs["analyze"].pop("needs")
                elif mutation == "ignore-failure":
                    jobs["windows-probes"]["steps"][5]["continue-on-error"] = True
                elif mutation == "always-analyze":
                    jobs["analyze"]["if"] = "always()"
                else:
                    jobs["windows-probes"]["steps"][2]["run"] = "python tools/ci/checks.py validate"
                with self.assertRaises(AssertionError):
                    self.assert_contract(changed)

    def test_buildless_skipped_or_ignored_builds_break_contract(self):
        for mutation in ("buildless", "skipped", "ignored", "missing"):
            with self.subTest(mutation=mutation):
                changed = copy.deepcopy(self.workflow)
                steps = changed["jobs"]["analyze"]["steps"]
                if mutation == "buildless":
                    steps[5]["with"]["build-mode"] = "none"
                elif mutation == "skipped":
                    steps[6]["if"] = "false"
                elif mutation == "ignored":
                    steps[6]["continue-on-error"] = True
                else:
                    steps.pop(6)
                with self.assertRaises(AssertionError):
                    self.assert_contract(changed)


class RetailPlayerProbeTests(unittest.TestCase):
    def test_wrapper_builds_locked_projects_and_passes_all_probe_inputs(self):
        with tempfile.TemporaryDirectory() as temp:
            managed = Path(temp) / "managed"
            managed.mkdir()
            # Use a noncanonical output path on every runner.
            output = managed / ".." / "output"
            with patch.object(retail_player_probes, "verify_installed") as verify, patch.object(
                retail_player_probes.subprocess, "run",
            ) as process:
                retail_player_probes.run(managed, output)

            resolved_output = output.resolve(strict=True)
            commands = [call.args[0] for call in process.call_args_list]
            dotnet_commands, probe_commands = commands[:4], commands[4:]
            self.assertEqual([command[1] for command in dotnet_commands], ["restore", "build"] * 2)
            self.assertTrue(all("--locked-mode" in command for command in dotnet_commands[::2]))
            self.assertTrue(all("--no-restore" in command and "Release" in command for command in dotnet_commands[1::2]))
            self.assertEqual([Path(command[4]).stem.removeprefix("test_retail_player_") for command in probe_commands],
                             ["sampling", "pipe", "session", "notice", "save_history", "delivery_setup", "support"])
            self.assertTrue(all(command[:4] == ["pwsh", "-NoProfile", "-NonInteractive", "-File"]
                                for command in probe_commands))
            self.assertEqual(probe_commands[1][-2:], ["-EvidenceDirectory", str(resolved_output / "pipe")])
            self.assertEqual(probe_commands[2][-2:], ["-EvidenceDirectory", str(resolved_output / "session")])
            self.assertEqual(probe_commands[-2][5:], [
                "-CompanionAssembly", str(resolved_output / "companion" / "OniPlayerTests.dll"),
                "-ManagedDirectory", str(managed.resolve()),
            ])
            self.assertEqual(probe_commands[-1][-2:],
                             ["-ProductAssembly", str(resolved_output / "merged" / "DeliveryTemperatureLimit.dll")])
            self.assertTrue(all(call.kwargs["check"] for call in process.call_args_list))
            for call in process.call_args_list[:4]:
                self.assertEqual(call.kwargs["env"]["DOTNET_GENERATE_ASPNET_CERTIFICATE"], "false")
                self.assertEqual(call.kwargs["env"]["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"], "0")
            self.assertEqual(verify.call_count, 2)

    def test_wrapper_stops_after_the_first_failed_probe(self):
        for probe, count in (("pipe", 6), ("delivery_setup", 10)):
            with self.subTest(probe=probe):
                self.assert_probe_failure(probe, count)

    def assert_probe_failure(self, probe, count):
        def fail_probe(command, **_):
            if command[0] == "pwsh" and Path(command[4]).stem == f"test_retail_player_{probe}":
                raise subprocess.CalledProcessError(1, command)

        with tempfile.TemporaryDirectory() as temp:
            managed = Path(temp)
            with patch.object(retail_player_probes, "verify_installed"), patch.object(
                retail_player_probes.subprocess, "run", side_effect=fail_probe,
            ) as process, self.assertRaises(subprocess.CalledProcessError):
                retail_player_probes.run(managed, managed / "output")
            self.assertEqual(process.call_count, count)


if __name__ == "__main__":
    unittest.main()
