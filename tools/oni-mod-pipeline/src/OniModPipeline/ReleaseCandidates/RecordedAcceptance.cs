using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.ReleaseCandidates;

/// <summary>Publish the mixed receipt and its exact recorder digest together. Keep the verified file handles through readiness publication.</summary>
internal sealed class RecordedAcceptance : IDisposable
{
    private readonly FileStream resultFile;
    private readonly FileStream sealFile;
    internal AcceptanceTestResults Results { get; }
    internal IReadOnlyList<EvidenceIndexEntry> Index { get; }

    private RecordedAcceptance(FileStream resultFile, FileStream sealFile, AcceptanceTestResults results, EvidenceIndexEntry[] index)
    {
        this.resultFile = resultFile;
        this.sealFile = sealFile;
        Results = results;
        Index = index;
    }

    internal static async Task PublishAsync(CandidateLayout layout, byte[] resultBytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string stage = Path.Combine(layout.VersionDirectory, $".recorded-acceptance-{Guid.NewGuid():N}.tmp");
        string resultPath = Path.Combine(stage, Path.GetFileName(layout.RecordedAcceptanceResultsPath));
        string sealPath = Path.Combine(stage, Path.GetFileName(layout.RecordedAcceptanceSealPath));
        if (Directory.Exists(stage) || File.Exists(stage)) throw new IOException("The acceptance staging path is already occupied.");
        Directory.CreateDirectory(stage);
        bool published = false;
        try
        {
            await WriteNewAsync(resultPath, resultBytes, token).ConfigureAwait(false);
            await WriteNewAsync(sealPath, Encoding.ASCII.GetBytes(Sha256(resultBytes) + "\n"), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, layout.RecordedAcceptanceDirectory);
            published = true;
        }
        finally
        {
            if (!published)
            {
                File.Delete(resultPath);
                File.Delete(sealPath);
                Directory.Delete(stage);
            }
        }
    }

    internal static async Task<RecordedAcceptance?> OpenIfPresentAsync(CandidateLayout layout, int maximumBytes,
        JsonSerializerOptions options, CancellationToken token)
    {
        var directory = new DirectoryInfo(layout.RecordedAcceptanceDirectory);
        FileAttributes attributes;
        try { attributes = File.GetAttributes(directory.FullName); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        if (!attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint) || directory.LinkTarget != null)
            throw new InvalidDataException("The recorded acceptance must be a regular directory.");
        var members = directory.EnumerateFileSystemInfos().Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        if (!members.SetEquals([Path.GetFileName(layout.RecordedAcceptanceResultsPath), Path.GetFileName(layout.RecordedAcceptanceSealPath)]))
            throw new InvalidDataException("The recorded acceptance must contain exactly the result and its recorder seal.");

        FileStream? result = null, seal = null;
        try
        {
            result = OpenRegularFile(layout.RecordedAcceptanceResultsPath);
            seal = OpenRegularFile(layout.RecordedAcceptanceSealPath);
            if (result.Length <= 0 || result.Length > maximumBytes || seal.Length != 65)
                throw new InvalidDataException("The recorded acceptance result or seal has an invalid length.");
            var bytes = new byte[checked((int)result.Length)];
            byte[] sealBytes = new byte[65];
            await result.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            await seal.ReadExactlyAsync(sealBytes, token).ConfigureAwait(false);
            string digest = Sha256(bytes);
            if (result.ReadByte() != -1 || seal.ReadByte() != -1 || !sealBytes.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(digest + "\n")))
                throw new InvalidDataException("The recorded acceptance bytes differ from the digest sealed by the recorder.");
            var results = JsonSerializer.Deserialize<AcceptanceTestResults>(bytes, options) ?? throw new InvalidDataException("Missing recorded acceptance results.");
            EvidenceIndexEntry Entry(string path, byte[] data, string sha256) =>
                new(Path.GetRelativePath(layout.CandidateDirectory, path).Replace(Path.DirectorySeparatorChar, '/'), data.LongLength, sha256);
            return new(result, seal, results,
                [Entry(layout.RecordedAcceptanceResultsPath, bytes, digest), Entry(layout.RecordedAcceptanceSealPath, sealBytes, Sha256(sealBytes))]);
        }
        catch
        {
            result?.Dispose();
            seal?.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        resultFile.Dispose();
        sealFile.Dispose();
    }

    private static FileStream OpenRegularFile(string path)
    {
        var info = new FileInfo(path);
        if ((info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 || info.LinkTarget != null)
            throw new InvalidDataException("Recorded acceptance members must be regular files.");
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static async Task WriteNewAsync(string path, byte[] bytes, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
