using MaksymShostak.OniModPipeline.SourceControl;
using Microsoft.Win32.SafeHandles;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>
/// One explicitly selected, initially absent CHECK-01 directory. Keep this lease through final inventory.
/// The caller supplies checkout, game, recorder, installation, candidate, release, QA, custom
/// synchronization roots and individual inputs. Include both the ordinary Klei root and the independently
/// approved physical cloud storage root, never the symlink. Choose a private parent with appropriate
/// inherited permissions. Keep paths and platform exceptions in private diagnostics only.
/// </summary>
internal sealed class WorkshopMediaOutput : IDisposable
{
    private readonly SafeFileHandle parent;
    private readonly string parentPath;
    private SafeFileHandle? attempt;
    internal string DirectoryPath { get; }

    private WorkshopMediaOutput(string destination, string existingParent)
    {
        DirectoryPath = destination;
        parentPath = existingParent;
        parent = WorkshopDirectoryHandle.Open(existingParent);
    }

    /// <summary>Pin an existing ordinary parent before staging. Selection never creates output.</summary>
    internal static WorkshopMediaOutput Select(string destination, IEnumerable<string> protectedRoots)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        RequireAbsolute(destination);
        RequireOutputNames(destination);
        string? existingParent = Path.GetDirectoryName(destination);
        if (existingParent == null || destination.EndsWith('\\'))
            throw new InvalidDataException("Select a new workshop directory by name.");
        SmokeWorkspace.CheckPath(existingParent);
        if (!Directory.Exists(existingParent))
            throw new InvalidDataException("The selected workshop parent must exist.");
        string[] roots = protectedRoots.ToArray();
        if (roots.Length == 0) throw new InvalidDataException("Missing protected workshop paths.");
        foreach (string root in roots)
        {
            RequireAbsolute(root);
            SmokeWorkspace.CheckPath(root);
            RequireSeparate(root);
        }
        foreach (string variable in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } sync)
            {
                RequireAbsolute(sync);
                RequireSeparate(sync);
            }

        var output = new WorkshopMediaOutput(destination, existingParent);
        try
        {
            output.RequireFresh();
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }

        void RequireSeparate(string root)
        {
            if (SmokeWorkspace.Within(destination, root) || SmokeWorkspace.Within(root, destination))
                throw new InvalidDataException("Workshop output overlaps a protected location.");
        }
    }

    /// <summary>Repeat at the last preflight boundary and immediately before exclusive creation.</summary>
    internal void RequireFresh()
    {
        RequireParent();
        if (attempt != null || Present(DirectoryPath))
            throw new InvalidDataException("The workshop destination is occupied.");
    }

    /// <summary>Consume the name exactly once. Failure never removes another attempt or any partial work.</summary>
    internal void Create(CancellationToken token = default)
    {
        RequireFresh();
        token.ThrowIfCancellationRequested();
        attempt = WorkshopDirectoryHandle.Create(parent, Path.GetFileName(DirectoryPath));
        RequireCurrent();
        if (Directory.EnumerateFileSystemEntries(DirectoryPath).Any())
            throw new InvalidDataException("Unexpected files in the new workshop directory.");
    }

    /// <summary>Check throughout capture and again before publishing the private inventory.</summary>
    internal void RequireCurrent()
    {
        RequireParent();
        if (attempt == null) throw new InvalidOperationException("Workshop output has not been created.");
        WorkshopDirectoryHandle.RequireSame(attempt, DirectoryPath);
    }

    /// <summary>Before adding an inventory, bind all closed outputs to the recorder's fixed roles and bytes.</summary>
    internal void RequirePair(WorkshopStillRecorder.Pair pair, bool proofOfConcept = false, bool haul = false,
        bool film = false, WorkshopMotionRecorder.Pin? pin = null)
    {
        RequireCurrent();
        if (proofOfConcept != (pair.Scene != null) || haul != (pair.Delivery != null) || haul && !proofOfConcept ||
            film != (pair.Movie != null) || film != (pin != null) || film && !haul)
            throw new InvalidDataException("Unexpected workshop scene role.");
        using var before = Reopen("before.png", pair.Before);
        using var after = Reopen("after.png", pair.After);
        using var scene = pair.Scene == null ? null : Reopen("scene.png", pair.Scene);
        using var delivery = pair.Delivery == null ? null : Reopen("02-delivery.png", pair.Delivery);
        using var movie = pair.Movie == null ? null : Reopen(WorkshopMotionRecorder.FileName, pair.Movie);
        string[] expected = film ? ["02-delivery.png", "after.png", "before.png", WorkshopMotionRecorder.FileName, "scene.png"] :
            haul ? ["02-delivery.png", "after.png", "before.png", "scene.png"] :
            proofOfConcept ? ["after.png", "before.png", "scene.png"] : ["after.png", "before.png"];
        if (!Directory.EnumerateFileSystemEntries(DirectoryPath).Take(expected.Length + 1).Select(Path.GetFileName)
            .Order(StringComparer.Ordinal).SequenceEqual(expected, StringComparer.Ordinal))
            throw new InvalidDataException("Unexpected workshop capture contents.");
        RequireCurrent();

        FileStream Reopen(string name, WorkshopStillRecorder.IStill frame)
        {
            if (frame.Name != name || frame.Size <= 0) throw new InvalidDataException("Invalid workshop frame.");
            string path = Path.Combine(DirectoryPath, name);
            SmokeWorkspace.CheckPath(path);
            var file = File.OpenRead(path);
            try
            {
                if (frame.Size != file.Length) throw new InvalidDataException("Unexpected workshop frame length.");
                if (frame is WorkshopMotionRecorder.Evidence evidence)
                {
                    // The verified handle denies writes and deletion through recovery and inventory.
                    pin!.RequireCurrent(evidence);
                    if (MediaFileStamp.RequireIdentity(file, path) != evidence.Stamp.Identity)
                        throw new InvalidDataException("Unexpected workshop movie identity.");
                }
                else WorkshopStillRecorder.RequireUnchanged(file, frame.Stamp);
                return file;
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }
    }

    private void RequireParent()
    {
        ObjectDisposedException.ThrowIf(parent.IsClosed, this);
        WorkshopDirectoryHandle.RequireSame(parent, parentPath);
        var checkout = GitWorktreeLocator.FindRoot(parentPath);
        if (!checkout.IsSuccess || checkout.Value != null)
            throw new InvalidDataException("Workshop output requires a location outside source control.");
        for (string? path = parentPath; path != null; path = Path.GetDirectoryName(path))
            if (Present(Path.Combine(path, "release-evidence")) && (Present(Path.Combine(path, "workshop-content")) ||
                Present(Path.Combine(path, "release-evidence", "release-content-manifest.json"))))
                throw new InvalidDataException("Workshop output cannot be inside a release candidate.");
    }

    private static bool Present(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    internal static void RequireAbsolute(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith('\\') ||
            path.Contains('/') || path.AsSpan(2).Contains(':') || Path.GetFullPath(path) != path ||
            new DriveInfo(Path.GetPathRoot(path)!).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new InvalidDataException("Select a canonical local drive path.");
    }

    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "release-candidates", "release-evidence", "OneDrive", "Dropbox", "Google Drive",
        "GoogleDrive", "iCloudDrive", "iCloud Drive", "Box", "Box Sync"
    };

    private static void RequireOutputNames(string path)
    {
        foreach (string name in path[3..].Split('\\'))
        {
            string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (name.Length is 0 or > 255 || name.EndsWith('.') || name.EndsWith(' ') ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                (stem.Length == 4 && (stem[..3] is "COM" or "LPT") && "123456789¹²³".Contains(stem[3])) ||
                Excluded.Contains(name) || name.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsafe workshop destination component.");
        }
    }

    public void Dispose()
    {
        attempt?.Dispose();
        parent.Dispose();
    }
}
