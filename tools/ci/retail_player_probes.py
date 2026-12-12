"""Build and probe the retail companion on Windows without launching ONI."""

from __future__ import annotations

import argparse
import os
from pathlib import Path
import subprocess

from oni_references import ROOT, ReferenceError, read_catalog, verify_installed


COMPANION = "tools/oni-player-tests/OniPlayerTests.csproj"
PRODUCT = "mods/delivery-temperature-limit-supercooled/Source/DeliveryTemperatureLimit.csproj"


def run(managed: Path, output: Path, root: Path = ROOT) -> None:
    managed = managed.resolve(strict=True)
    output = output.resolve()
    catalog = read_catalog()
    verify_installed(managed, catalog)
    output.mkdir()

    artifacts = ["--artifacts-path", str(output / "artifacts")]
    companion = output / "companion"
    product = output / "merged" / "DeliveryTemperatureLimit.dll"
    dotnet_environment = {**os.environ, "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false",
                          "DOTNET_ADD_GLOBAL_TOOLS_TO_PATH": "0"}
    for project, build_output in (
        (COMPANION, ["--output", str(companion)]),
        (PRODUCT, [f"-p:OniMergedModOutputPath={product}"]),
    ):
        project_path = str(root / project)
        subprocess.run(["dotnet", "restore", project_path, "--locked-mode", *artifacts],
                       cwd=root, env=dotnet_environment, check=True)
        subprocess.run(
            ["dotnet", "build", project_path, "--no-restore", "--configuration", "Release", *artifacts,
             f"-p:OniManagedAssemblyDirectory={managed}", *build_output],
            cwd=root, env=dotnet_environment, check=True,
        )

    managed_args = ["-ManagedDirectory", str(managed)]
    companion_args = ["-CompanionAssembly", str(companion / "OniPlayerTests.dll")]
    for probe, arguments in (
        ("sampling", []),
        ("pipe", ["-EvidenceDirectory", str(output / "pipe")]),
        ("session", [*managed_args, "-EvidenceDirectory", str(output / "session")]),
        ("notice", managed_args),
        ("save_history", managed_args),
        ("delivery_setup", managed_args),
        ("support", [*managed_args, "-ProductAssembly", str(product)]),
    ):
        script = root / "tests" / f"test_retail_player_{probe}.ps1"
        subprocess.run(
            ["pwsh", "-NoProfile", "-NonInteractive", "-File", str(script), *companion_args, *arguments],
            cwd=root, check=True,
        )
    verify_installed(managed, catalog)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--managed-directory", type=Path, required=True)
    parser.add_argument("--output-directory", type=Path, required=True)
    args = parser.parse_args()
    if os.name != "nt":
        raise SystemExit("Retail player probes require Windows.")
    run(args.managed_directory, args.output_directory)


if __name__ == "__main__":
    try:
        main()
    except (ReferenceError, OSError, subprocess.CalledProcessError) as error:
        raise SystemExit(f"Retail player probes: {error}") from error
