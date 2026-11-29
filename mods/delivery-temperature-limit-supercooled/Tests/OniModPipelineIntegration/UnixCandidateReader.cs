using System.Text.Json;

namespace DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

/// <summary>Use the selected Python standard library's portable openat, O_NONBLOCK and fstat contracts on Unix.</summary>
internal static class UnixCandidateReader
{
    internal sealed record Identity(long Length, string Sha256, string Blob);

    internal const string PublicIdentityCheck = """
        import os
        def require_public_identity(held_fd, named_stat, label):
            if not os.path.samestat(os.fstat(held_fd), named_stat):
                raise ValueError('Public candidate path changed: ' + label)
        """;

    private const string Program = PublicIdentityCheck + "\n" + """
        import contextlib, hashlib, json, os, stat, sys
        flags = os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK
        def ordinary(parent, name):
            named = os.stat(name, dir_fd=parent, follow_symlinks=False)
            if not stat.S_ISREG(named.st_mode):
                raise ValueError('Candidate entry is not a regular file: ' + name)
            # The nonblocking open handles replacement by a FIFO between stat and open.
            f = os.fdopen(os.open(name, flags, dir_fd=parent), 'rb', buffering=0)
            actual = os.fstat(f.fileno())
            if not stat.S_ISREG(actual.st_mode) or not os.path.samestat(named, actual):
                f.close()
                raise ValueError('Candidate entry is not a regular file: ' + name)
            return f
        def chunks(f, size):
            while size:
                block = f.read(min(size, 65536))
                if not block:
                    raise ValueError('Candidate file became shorter')
                size -= len(block)
                yield block
            if f.read(1):
                raise ValueError('Candidate file became longer')
        def stable(f, identity, parent, name):
            current = os.fstat(f.fileno())
            named = os.stat(name, dir_fd=parent, follow_symlinks=False)
            if (not os.path.samestat(identity, named) or identity.st_size != current.st_size
                    or identity.st_mtime_ns != current.st_mtime_ns or identity.st_ctime_ns != current.st_ctime_ns):
                raise ValueError('Candidate file changed during observation: ' + name)
        with contextlib.ExitStack() as owned:
            bindings = []
            def directory(parent, name):
                fd = os.open(name, flags | os.O_DIRECTORY, dir_fd=parent)
                owned.callback(os.close, fd)
                bindings.append((parent, name, fd))
                return fd
            def verify_public_file(f, relative):
                # An open directory follows its inode across a rename. The caller receives a pathname.
                for parent, name, fd in bindings:
                    require_public_identity(fd, os.stat(name, dir_fd=parent, follow_symlinks=False), name)
                public = os.path.join(sys.argv[1], relative)
                require_public_identity(f.fileno(), os.stat(public, follow_symlinks=False), relative)
            root = directory(None, '/')
            for part in os.path.abspath(sys.argv[1]).split('/'):
                if part:
                    root = directory(root, part)
            if sys.argv[2] == 'evidence':
                parent = directory(root, 'release-evidence')
                name = sys.argv[3]
                if name not in ('release-content-manifest.json', 'build-provenance.json'):
                    raise ValueError('Unknown evidence name')
                with ordinary(parent, name) as f:
                    identity = os.fstat(f.fileno())
                    for block in chunks(f, identity.st_size):
                        sys.stdout.buffer.write(block)
                    stable(f, identity, parent, name)
                    verify_public_file(f, 'release-evidence/' + name)
            else:
                expected = json.load(sys.stdin)
                observed = {}
                seen = set()
                primary = 'workshop-content/DeliveryTemperatureLimit.dll'
                def measure(fd, name, key):
                    with ordinary(fd, name) as f:
                        identity = os.fstat(f.fileno())
                        size = identity.st_size
                        if size != expected[key]:
                            raise ValueError('Wrong candidate file length: ' + key)
                        sha = hashlib.sha256()
                        blob = hashlib.sha1(b'blob ' + str(size).encode('ascii') + b'\0', usedforsecurity=False)
                        for block in chunks(f, size):
                            sha.update(block)
                            blob.update(block)
                        stable(f, identity, fd, name)
                        if key == primary:
                            verify_public_file(f, key)
                        observed[key] = dict(Length=size, Sha256=sha.hexdigest(), Blob=blob.hexdigest())
                for area in ('workshop-content', 'workshop-listing'):
                    area_fd = directory(root, area)
                    if area == 'workshop-content':
                        content_fd = area_fd
                    def fail(error):
                        raise error
                    for folder, dirs, files, fd in os.fwalk('.', dir_fd=area_fd, follow_symlinks=False, onerror=fail):
                        for child in dirs:
                            if not stat.S_ISDIR(os.stat(child, dir_fd=fd, follow_symlinks=False).st_mode):
                                raise ValueError('Linked candidate directory: ' + child)
                        for name in files:
                            key = area + '/' + os.path.normpath(os.path.join(folder, name))
                            if key not in expected or key in seen:
                                raise ValueError('Unexpected candidate path: ' + key)
                            seen.add(key)
                            if key != primary:
                                measure(fd, name, key)
                if seen != expected.keys():
                    raise ValueError('Missing candidate files')
                measure(content_fd, 'DeliveryTemperatureLimit.dll', primary)
                print(json.dumps(observed))
        """;

    internal static byte[] ReadEvidence(string candidate, string name) =>
        CommittedWorkshopInventory.RunPython(PipelineProvenanceBoundAssemblyLocator.ResolveRepositoryRoot(),
            [Program, candidate, "evidence", name], null);

    internal static Dictionary<string, Identity> Measure(string candidate, Dictionary<string, long> entries)
    {
        byte[] output = CommittedWorkshopInventory.RunPython(PipelineProvenanceBoundAssemblyLocator.ResolveRepositoryRoot(),
            [Program, candidate, "inventory"],
            JsonSerializer.SerializeToUtf8Bytes(entries));
        return JsonSerializer.Deserialize<Dictionary<string, Identity>>(output)
            ?? throw new InvalidDataException("Missing regular-file measurements.");
    }
}
