using System.Collections.Immutable;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;
using Candidate = MaksymShostak.OniModPipeline.ModInstallation.ModInstaller.CandidateInstallSource;
using RuntimeFile = MaksymShostak.OniModPipeline.ModInstallation.ModInstaller.RuntimeFileIdentity;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

internal sealed record MediaLocalSources(string CandidateDirectory, string CandidateDigest,
    string CompanionBundle, string CompanionSha256);

internal enum MediaLocalRole { Product, Companion, OwnershipMarker }

/// <summary>Read-only evidence for an existing pair. The owner must hold the attempt lease through restoration.</summary>
internal sealed class WorkshopMediaLocalPair
{
    internal sealed record DirectoryStamp(string Path, string Identity)
    {
        internal static DirectoryStamp Capture(string path)
        {
            SmokeWorkspace.CheckPath(path);
            using var handle = WorkshopDirectoryHandle.Open(path);
            WorkshopDirectoryHandle.RequireSame(handle, path);
            return new(path, MediaFileStamp.RequireObjectIdentity(handle, path));
        }
    }

    internal sealed record Leaf(MediaLocalRole Role, string RelativePath, string Path, MediaFileStamp Original,
        MediaFileStamp Selected, ImmutableArray<byte> Replacement)
    {
        internal byte[] ReadSelectedBytes() => Original != Selected && MediaFileStamp.Hash(Replacement.AsSpan()) == Selected.Sha256
            ? Replacement.ToArray() : throw new InvalidDataException("No verified replacement for this leaf.");
    }

    private readonly RetailProfilePaths paths;
    internal MediaLocalSources Prior { get; }
    internal string PriorReleaseRoot { get; }
    internal string ReceiptPath { get; }
    internal MediaFileStamp Receipt { get; }
    internal ImmutableArray<DirectoryStamp> Directories { get; }
    internal ImmutableArray<Leaf> Leaves { get; }
    internal ImmutableArray<Leaf> Changes { get; }

    private WorkshopMediaLocalPair(RetailProfilePaths paths, MediaLocalSources prior, string priorReleaseRoot, string receiptPath,
        MediaFileStamp receipt, ImmutableArray<DirectoryStamp> directories, ImmutableArray<Leaf> leaves, CancellationToken token)
    {
        this.paths = paths;
        Prior = prior;
        PriorReleaseRoot = priorReleaseRoot;
        ReceiptPath = receiptPath;
        Receipt = receipt;
        Directories = directories;
        Leaves = leaves;
        RequireOriginal(token);
        Changes = [.. leaves.Where(leaf => leaf.Original != leaf.Selected)];
    }

    internal static async Task<WorkshopMediaLocalPair> ReadAsync(RetailProfilePaths paths, MediaLocalSources prior,
        WorkshopMediaInputs inputs, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        token.ThrowIfCancellationRequested();
        RequireRoot(paths.ProductDirectory);
        RequireRoot(paths.CompanionDirectory);
        var productRoot = DirectoryStamp.Capture(paths.ProductDirectory);
        var companionRoot = DirectoryStamp.Capture(paths.CompanionDirectory);
        foreach (var source in new[] { prior.CandidateDirectory, prior.CompanionBundle,
            inputs.Sources.Candidate.Layout.CandidateDirectory, inputs.CompanionBundle })
        {
            RequireRoot(source);
            foreach (var target in new[] { paths.ProductDirectory, paths.CompanionDirectory })
                if (Contains(source, target) || Contains(target, source))
                    throw new InvalidDataException("Local trees cannot supply their own independent evidence.");
        }
        // Historical provenance may predate retail policy and may refer to a different game build.
        var old = await ReadProductAsync(prior.CandidateDirectory, prior.CandidateDigest, token).ConfigureAwait(false);
        var current = await ReadProductAsync(inputs.Sources.Candidate.Layout.CandidateDirectory,
            inputs.Candidate.ContentDigest, token).ConfigureAwait(false);
        if (RetailAcceptanceCandidate.From(current) != inputs.Candidate ||
            !current.RuntimeFiles.SequenceEqual(inputs.Sources.Candidate.RuntimeFiles))
            throw new InvalidDataException("The selected candidate changed.");

        string receiptPath = old.Layout.InstallationReceiptPath;
        var receiptStamp = Inspect(receiptPath);
        var receipt = ModInstaller.ReadJsonFile<InstallationReceipt>(receiptPath);
        if (receipt.SchemaVersion != 1 || receipt.StaticId != SmokeWorkspace.ProductId ||
            receipt.Version != old.Layout.Version || receipt.ContentDigest != old.ContentDigest ||
            receipt.Target != InstallTarget.Local || !receipt.InstalledFilesVerified ||
            receipt.InstalledAtUtc == default || receipt.InstalledAtUtc.Offset != TimeSpan.Zero ||
            !string.Equals(receipt.AbsoluteTargetPath, paths.ProductDirectory, StringComparison.OrdinalIgnoreCase) ||
            receiptStamp.Sha256 != MediaFileStamp.Hash(ModInstallationOperations.SerializeJson(receipt)))
            throw new InvalidDataException("A verified receipt for this exact Local installation is required.");

        var before = await SmokeWorkspace.ReadPlayerSourcesAsync(inputs.Player, inputs.Candidate.BuildReferenceSha256,
            prior.CompanionBundle, prior.CompanionSha256, token).ConfigureAwait(false);
        var after = await SmokeWorkspace.ReadPlayerSourcesAsync(inputs.Player, inputs.Candidate.BuildReferenceSha256,
            inputs.CompanionBundle, inputs.CompanionSha256, token).ConfigureAwait(false);
        if (!after.Inventory.SequenceEqual(inputs.CompanionFiles))
            throw new InvalidDataException("The selected companion inventory changed.");

        var oldMarker = SmokeWorkspace.ProductMarker(old);
        var directories = ImmutableArray.CreateBuilder<DirectoryStamp>();
        directories.Add(productRoot);
        directories.Add(companionRoot);
        CaptureParents(paths.ProductDirectory, old.RuntimeFiles);
        CaptureParents(paths.CompanionDirectory, before.Inventory);
        RequireDirectories(directories);
        await SmokeWorkspace.VerifyTreeAsync(paths.ProductDirectory, old.RuntimeFiles, oldMarker, token).ConfigureAwait(false);
        await SmokeWorkspace.VerifyTreeAsync(paths.CompanionDirectory, before.Inventory, null, token).ConfigureAwait(false);
        var leaves = ImmutableArray.CreateBuilder<Leaf>();
        AddRuntime(MediaLocalRole.Product, paths.ProductDirectory, old.RuntimeFiles, current.RuntimeFiles);
        AddRuntime(MediaLocalRole.Companion, paths.CompanionDirectory, before.Inventory, after.Inventory);
        string markerPath = Path.Combine(paths.ProductDirectory, ModInstaller.OwnershipMarkerFileName);
        var marker = Inspect(markerPath);
        if (marker.Sha256 != MediaFileStamp.Hash(ModInstallationOperations.SerializeJson(oldMarker)))
            throw new InvalidDataException("Unexpected original ownership marker bytes.");
        var replacement = ModInstallationOperations.SerializeJson(SmokeWorkspace.ProductMarker(current));
        var selectedMarker = marker with { Sha256 = MediaFileStamp.Hash(replacement) };
        leaves.Add(new(MediaLocalRole.OwnershipMarker, ModInstaller.OwnershipMarkerFileName, markerPath,
            marker, selectedMarker, marker == selectedMarker ? [] : [.. replacement]));
        token.ThrowIfCancellationRequested();
        return new(paths, prior, old.Layout.ReleaseCandidatesDirectory, receiptPath, receiptStamp,
            directories.ToImmutable(), leaves.ToImmutable(), token);

        void CaptureParents(string root, IReadOnlyList<RuntimeFile> originals)
        {
            var parents = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var file in originals)
            {
                string destination = Path.GetFullPath(file.RelativePath, root);
                for (string? parent = Path.GetDirectoryName(destination); parent != root; parent = Path.GetDirectoryName(parent))
                {
                    if (parent == null) throw new InvalidDataException("Unexpected Local path.");
                    parents.Add(parent);
                }
            }
            foreach (string parent in parents) directories.Add(DirectoryStamp.Capture(parent));
        }

        void AddRuntime(MediaLocalRole role, string root, IReadOnlyList<RuntimeFile> originals, IReadOnlyList<RuntimeFile> selected)
        {
            var next = selected.ToDictionary(file => file.RelativePath, StringComparer.Ordinal);
            foreach (var file in originals.OrderBy(file => file.RelativePath, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                string name = file.RelativePath;
                if (!next.Remove(name, out var updated))
                    throw new InvalidDataException("Only identical, safe Local runtime path sets are eligible.");
                string destination = Resolve(paths, role, name);
                if (Path.GetFullPath(name, root) != destination) throw new InvalidDataException("Unexpected Local root.");
                var stamp = Inspect(destination);
                if (stamp.Sha256 != file.Sha256.ToUpperInvariant() || Inspect(file.SourcePath!).Sha256 != stamp.Sha256)
                    throw new InvalidDataException("The original runtime bytes changed.");
                var result = stamp with { Sha256 = updated.Sha256.ToUpperInvariant() };
                string source = updated.SourcePath!;
                SmokeWorkspace.CheckPath(source);
                using var stream = File.OpenRead(source);
                if (MediaFileStamp.Read(stream, source).Sha256 != result.Sha256 || stream.Length != updated.ByteLength)
                    throw new InvalidDataException("The selected runtime bytes changed.");
                ImmutableArray<byte> bytes = [];
                if (result != stamp)
                {
                    stream.Position = 0;
                    var buffer = new byte[checked((int)stream.Length)];
                    stream.ReadExactly(buffer);
                    bytes = [.. buffer];
                }
                leaves.Add(new(role, name, destination, stamp, result, bytes));
            }
            if (next.Count != 0) throw new InvalidDataException("Local runtime additions are not allowed.");
        }
    }

    internal void RequireOriginal(CancellationToken token = default) => RequirePair(selected: false, token);
    internal void RequireSelected(CancellationToken token = default) => RequirePair(selected: true, token);

    internal static string Resolve(RetailProfilePaths paths, MediaLocalRole role, string name)
    {
        if (role == MediaLocalRole.OwnershipMarker && name == ModInstaller.OwnershipMarkerFileName)
            return Path.Combine(paths.ProductDirectory, ModInstaller.OwnershipMarkerFileName);
        if (role is not (MediaLocalRole.Product or MediaLocalRole.Companion) ||
            (role == MediaLocalRole.Companion && name is not ("OniPlayerTests.dll" or "mod.yaml" or "mod_info.yaml")) ||
            Path.IsPathRooted(name) || name.Split('/').Any(part =>
                part is "" or "." or ".." || part.EndsWith(' ') || part.EndsWith('.') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                part.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) ||
                part.Equals(ModInstaller.OwnershipMarkerFileName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Unexpected Local runtime path.");
        string root = role == MediaLocalRole.Product ? paths.ProductDirectory : paths.CompanionDirectory;
        string path = Path.GetFullPath(name, root);
        if (Path.GetRelativePath(root, path).Replace('\\', '/') != name)
            throw new InvalidDataException("Noncanonical Local runtime path.");
        return path;
    }

    private static bool Contains(string root, string path) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void RequireRoot(string directory)
    {
        if (!Path.IsPathFullyQualified(directory) || Path.GetFullPath(directory) != directory ||
            directory.Split(Path.DirectorySeparatorChar).Skip(1).Any(part =>
                part.Length == 0 || part.EndsWith(' ') || part.EndsWith('.') || part.EndsWith(".sav", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Expected a canonical Local or source directory.");
        SmokeWorkspace.CheckPath(directory);
    }

    private static void RequireDirectories(IEnumerable<DirectoryStamp> directories)
    {
        foreach (var directory in directories)
            if (DirectoryStamp.Capture(directory.Path) != directory)
                throw new InvalidDataException("A Local directory changed identity.");
    }

    private void RequirePair(bool selected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Inspect(ReceiptPath) != Receipt) throw new InvalidDataException("Formal installation receipt changed.");
        RequireTree(paths, Directories, Leaves.Select(leaf => leaf.Path));
        foreach (var leaf in Leaves)
        {
            token.ThrowIfCancellationRequested();
            if (Inspect(leaf.Path) != (selected ? leaf.Selected : leaf.Original))
                throw new InvalidDataException("A Local file changed identity or contents.");
        }
        RequireDirectories(Directories);
        token.ThrowIfCancellationRequested();
    }

    internal static void RequireTree(RetailProfilePaths paths, IEnumerable<DirectoryStamp> stamps, IEnumerable<string> leaves)
    {
        RequireDirectories(stamps);
        var files = new HashSet<string>(StringComparer.Ordinal);
        var directories = stamps.Select(directory => directory.Path).ToHashSet(StringComparer.Ordinal);
        foreach (string path in leaves)
            if (!files.Add(path)) throw new InvalidDataException("Duplicate Local path.");
        Visit(paths.ProductDirectory);
        Visit(paths.CompanionDirectory);
        if (files.Count != 0 || directories.Count != 0)
            throw new InvalidDataException("Local pair inventory is incomplete.");

        void Visit(string directory)
        {
            if (!directories.Remove(directory)) throw new InvalidDataException("Unexpected Local directory.");
            SmokeWorkspace.CheckPath(directory);
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(entry);
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Linked Local entry.");
                if (attributes.HasFlag(FileAttributes.Directory))
                    Visit(entry);
                else if (!files.Remove(entry)) throw new InvalidDataException("Unexpected Local file.");
            }
        }
    }

    private static async Task<Candidate> ReadProductAsync(string directory, string digest, CancellationToken token)
    {
        var product = await ModInstaller.ReadCandidateSourceAsync(directory, new ContentHasher(), token,
            requireIndexedProvenance: true).ConfigureAwait(false);
        if (product.Layout.StaticId != SmokeWorkspace.ProductId ||
            product.Provenance.ManagedDirectoryName != RetailAcceptanceCandidate.ProductDirectoryName ||
            !product.ContentDigest.Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected Local product source.");
        return product;
    }

    private static MediaFileStamp Inspect(string path) =>
        MediaFileStamp.Inspect(path) ?? throw new InvalidDataException("Required Local evidence is missing.");
}
