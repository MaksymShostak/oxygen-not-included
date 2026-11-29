"""Show repository status and optionally export committed source to a new ZIP."""

import os
from pathlib import Path
import subprocess
import sys
import tempfile

EXIT_FAILURE = 1
EXIT_INTERRUPTED = 130
ZIP_PATH = Path("artifacts", "release-source.zip")


def export_commit(root, commit):
    """Publish a completed Git archive without replacing an existing destination."""
    destination = root / ZIP_PATH
    directory = destination.parent
    directory.mkdir(exist_ok=True)
    if directory.is_symlink() or directory.is_junction():
        raise OSError(f"Archive directory must be an ordinary directory: {directory}")
    if os.path.lexists(destination):
        raise FileExistsError(f"Archive destination is already occupied: {destination}")

    with tempfile.NamedTemporaryFile(dir=directory, prefix=".release-source-", suffix=".tmp",
                                     delete_on_close=False) as stage:
        subprocess.run(["git", "archive", "--format=zip", commit], cwd=root,
                       stdout=stage, check=True)
        stage.flush()
        stage.close()
        # Linking the fully written sibling is create-new, including when another
        # exporter wins after the initial check. The context removes only this stage.
        os.link(stage.name, destination)
    return destination


def main():
    """Display status and export HEAD only after an affirmative response."""
    try:
        root = Path(subprocess.check_output(
            ["git", "rev-parse", "--show-toplevel"], text=True).rstrip("\r\n"))
        print("Git status:", flush=True)
        subprocess.run(["git", "--no-optional-locks", "status", "--porcelain"], cwd=root, check=True)
        answer = input("Export committed HEAD to artifacts/release-source.zip? (y/N): ")
        if answer.strip().lower() in {"y", "yes"}:
            commit = subprocess.check_output(
                ["git", "rev-parse", "--verify", "HEAD^{commit}"], cwd=root, text=True).strip()
            destination = export_commit(root, commit)
            print(f"Exported {commit} to {destination}")
        return 0
    except KeyboardInterrupt:
        print("\nCancelled.", file=sys.stderr)
        return EXIT_INTERRUPTED
    except (EOFError, OSError, subprocess.CalledProcessError) as error:
        print(f"Source export stopped: {error}", file=sys.stderr)
        return EXIT_FAILURE


if __name__ == "__main__":
    sys.exit(main())
