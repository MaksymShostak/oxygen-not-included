"""Show repository status and optionally export committed source to a new ZIP."""

from contextlib import ExitStack
import errno
import hashlib
import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile

EXIT_FAILURE = 1
EXIT_INTERRUPTED = 130
ZIP_PATH = Path("artifacts", "release-source.zip")


def _write_archive(root, commit, stage):
    subprocess.run(["git", "archive", "--format=zip", commit], cwd=root, stdout=stage, check=True)
    stage.flush()


def _verify_archive_location(destination, directory_identity, file_identity):
    """Report success only if the public pathname still selects the directory and file we published."""
    if not os.path.samestat(directory_identity, destination.parent.stat(follow_symlinks=False)) or not os.path.samestat(
            file_identity, destination.stat(follow_symlinks=False)):
        raise OSError(errno.ESTALE, "The archive location changed during publication; replacement paths were preserved.")


def _export_posix(root, commit):
    """Keep the selected output directory and anonymous source open until publication."""
    flags = os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW
    with ExitStack() as handles:
        root_fd = os.open(root, flags)
        handles.callback(os.close, root_fd)
        try:
            os.mkdir(ZIP_PATH.parent, dir_fd=root_fd)
        except FileExistsError:
            pass
        output_fd = os.open(ZIP_PATH.parent, flags, dir_fd=root_fd)
        handles.callback(os.close, output_fd)
        try:
            os.stat(ZIP_PATH.name, dir_fd=output_fd, follow_symlinks=False)
        except FileNotFoundError:
            pass
        else:
            raise FileExistsError(f"Archive destination is already occupied: {root / ZIP_PATH}")

        if sys.platform == "linux" and hasattr(os, "O_TMPFILE"):
            fd = os.open(".", os.O_RDWR | os.O_TMPFILE, 0o600, dir_fd=output_fd)
            with os.fdopen(fd, "wb") as stage:
                _write_archive(root, commit, stage)
                # linkat via procfs publishes the open inode in the pinned directory.
                os.link(f"/proc/self/fd/{stage.fileno()}", ZIP_PATH.name,
                        dst_dir_fd=output_fd, follow_symlinks=True)
                _verify_archive_location(root / ZIP_PATH, os.fstat(output_fd), os.fstat(stage.fileno()))
        elif sys.platform == "darwin":
            import ctypes
            clone = getattr(ctypes.CDLL(None, use_errno=True), "fclonefileat", None)
            if clone is None:
                raise OSError(errno.ENOTSUP, "This macOS runtime cannot publish an open archive by descriptor.")
            clone.argtypes = [ctypes.c_int, ctypes.c_int, ctypes.c_char_p, ctypes.c_int]
            clone.restype = ctypes.c_int
            with tempfile.TemporaryFile() as stage:
                _write_archive(root, commit, stage)
                # APFS clones from an open descriptor and refuses a pre-existing name.
                if clone(stage.fileno(), output_fd, os.fsencode(ZIP_PATH.name), 0) != 0:
                    error = ctypes.get_errno()
                    raise OSError(error, os.strerror(error), str(root / ZIP_PATH))
                # The clone has a new inode. Bind its observed bytes and public name before reporting it.
                clone_fd = os.open(ZIP_PATH.name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=output_fd)
                with os.fdopen(clone_fd, "rb") as published:
                    identity = os.fstat(clone_fd)
                    stage.seek(0)
                    if not stat.S_ISREG(identity.st_mode) or identity.st_size != os.fstat(stage.fileno()).st_size:
                        raise OSError(errno.ESTALE, "The published archive changed.")
                    if hashlib.file_digest(stage, "sha256").digest() != hashlib.file_digest(published, "sha256").digest():
                        raise OSError(errno.ESTALE, "The published archive bytes changed.")
                    _verify_archive_location(root / ZIP_PATH, os.fstat(output_fd), identity)
        else:
            raise OSError(errno.ENOTSUP, "This filesystem needs descriptor-bound, create-new archive publication.")


def _export_windows(root, commit):
    """Create, rename or discard the same NT file object beneath a pinned, ordinary directory."""
    import ctypes as ct
    from ctypes import wintypes as win
    import msvcrt
    import uuid

    kernel = ct.WinDLL("kernel32", use_last_error=True)
    native = ct.WinDLL("ntdll")
    pointer = ct.c_void_p
    ulong = win.ULONG
    status = ct.c_int32
    read_attributes, traverse, add_file = 0x80, 0x20, 0x02
    write_data, delete_access, synchronize = 0x02, 0x10000, 0x100000
    share_read, share_write = 1, 2
    open_existing, open_if, create_new = 3, 3, 2  # Win32 disposition; NT dispositions.
    directory_file, regular_file, synchronous_io, open_reparse = 0x01, 0x40, 0x20, 0x00200000
    backup_semantics, case_insensitive = 0x02000000, 0x40
    rename_info, disposition_info, attribute_tag_info = 10, 13, 9

    class UnicodeName(ct.Structure):
        _fields_ = [("length", win.USHORT), ("capacity", win.USHORT), ("buffer", win.LPWSTR)]

    class ObjectAttributes(ct.Structure):
        _fields_ = [("length", ulong), ("root", win.HANDLE), ("name", ct.POINTER(UnicodeName)),
                    ("attributes", ulong), ("security", pointer), ("quality", pointer)]

    class IoStatus(ct.Structure):
        _fields_ = [("status", pointer), ("information", ct.c_size_t)]

    class RenameInfo(ct.Structure):
        _fields_ = [("replace", ct.c_ubyte), ("root", win.HANDLE), ("length", ulong), ("name", win.WCHAR * 1)]

    def api(library, name, result, *arguments):
        function = getattr(library, name)
        function.restype = result
        function.argtypes = arguments
        return function

    open_root = api(kernel, "CreateFileW", win.HANDLE, win.LPCWSTR, ulong, ulong, pointer, ulong, ulong, win.HANDLE)
    close = api(kernel, "CloseHandle", win.BOOL, win.HANDLE)
    get_info = api(kernel, "GetFileInformationByHandleEx", win.BOOL, win.HANDLE, ct.c_int, pointer, ulong)
    create = api(native, "NtCreateFile", status, ct.POINTER(win.HANDLE), ulong, ct.POINTER(ObjectAttributes),
                 ct.POINTER(IoStatus), pointer, ulong, ulong, ulong, ulong, pointer, ulong)
    set_info = api(native, "NtSetInformationFile", status, win.HANDLE, ct.POINTER(IoStatus), pointer, ulong, ct.c_int)
    dos_error = api(native, "RtlNtStatusToDosError", ulong, status)

    def checked(code):
        if code < 0:
            raise ct.WinError(dos_error(code))

    def open_at(parent, leaf, access, sharing, disposition, options):
        size = len(leaf.encode("utf-16-le"))
        name = UnicodeName(size, size, leaf)
        attrs = ObjectAttributes(ct.sizeof(ObjectAttributes), parent, ct.pointer(name), case_insensitive, None, None)
        result = win.HANDLE()
        # OBJ_CASE_INSENSITIVE, SYNCHRONIZE and synchronous non-alert I/O follow ordinary Windows filename semantics.
        checked(create(ct.byref(result), access | synchronize, ct.byref(attrs), ct.byref(IoStatus()),
                       None, 0, sharing, disposition, options | synchronous_io, None, 0))
        return result.value

    def require_directory(handle):
        info = (ulong * 2)()
        if not get_info(handle, attribute_tag_info, ct.byref(info), ct.sizeof(info)):
            raise ct.WinError(ct.get_last_error())
        if not info[0] & 0x10 or info[0] & 0x400:  # DIRECTORY, REPARSE_POINT
            raise OSError("Archive output requires an ordinary, non-reparse directory.")

    def discard(handle):
        checked(set_info(handle, ct.byref(IoStatus()), ct.byref(ct.c_ubyte(1)), 1, disposition_info))

    with ExitStack() as handles:
        # Open the Git-selected root once. Every subsequent name is relative to a held directory.
        root_handle = open_root(str(root), read_attributes | traverse, share_read | share_write, None,
                                open_existing, backup_semantics | open_reparse, None)
        if root_handle == pointer(-1).value:
            raise ct.WinError(ct.get_last_error())
        handles.callback(close, root_handle)
        require_directory(root_handle)
        # FILE_OPEN_IF, FILE_DIRECTORY_FILE and FILE_OPEN_REPARSE_POINT also check an already-existing artifacts entry.
        output = open_at(root_handle, str(ZIP_PATH.parent), read_attributes | traverse | add_file,
                         share_read | share_write, open_if, directory_file | open_reparse)
        handles.callback(close, output)
        require_directory(output)
        # Cheap refusal only. The handle-relative rename below enforces create-new under contention.
        if os.path.lexists(root / ZIP_PATH):
            raise FileExistsError(f"Archive destination is already occupied: {root / ZIP_PATH}")
        # The Git child inherits the handle. Other processes do not need access while it is staged.
        handle = open_at(output, ".release-source-" + uuid.uuid4().hex + ".tmp",
                         write_data | read_attributes | delete_access, 0, create_new, regular_file)
        try:
            fd = msvcrt.open_osfhandle(handle, os.O_BINARY | os.O_WRONLY)
        except BaseException:
            try:
                discard(handle)
            finally:
                close(handle)
            raise
        try:
            stage = os.fdopen(fd, "wb")
        except BaseException:
            try:
                discard(handle)
            finally:
                os.close(fd)
            raise
        with stage:
            try:
                _write_archive(root, commit, stage)
                encoded = ZIP_PATH.name.encode("utf-16-le")
                data = ct.create_string_buffer(RenameInfo.name.offset + len(encoded))
                rename = RenameInfo.from_buffer(data)
                rename.root = output
                rename.length = len(encoded)
                ct.memmove(ct.addressof(data) + RenameInfo.name.offset, encoded, len(encoded))
                # FILE_RENAME_INFORMATION with ReplaceIfExists false binds both endpoints.
                checked(set_info(handle, ct.byref(IoStatus()), data, len(data), rename_info))
            except BaseException:
                # FileDispositionInformation removes only this held staging object at close.
                discard(handle)
                raise


def export_commit(root, commit):
    """Publish a completed archive by file identity, keeping any pre-existing destination."""
    if os.name == "nt":
        _export_windows(root, commit)
    else:
        _export_posix(root, commit)
    return root / ZIP_PATH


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
