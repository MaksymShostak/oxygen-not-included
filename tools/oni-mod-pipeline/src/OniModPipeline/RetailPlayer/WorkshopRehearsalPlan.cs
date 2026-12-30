using System.Diagnostics;
using System.Runtime.Versioning;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Operator selections independent of the current values in the shared account.</summary>
internal sealed record WorkshopRehearsalSelection(MediaLocalSources Prior, string Recorder, string Destination,
    string? CloudStore, string Manifest)
{
    internal IEnumerable<string> Paths()
    {
        yield return Prior.CandidateDirectory;
        yield return Prior.CompanionBundle;
        yield return Recorder;
        yield return Destination;
        yield return Manifest;
        if (CloudStore != null) yield return CloudStore;
    }
}

/// <summary>Desktop, native display reader and pinned tool checks for a Windows host.</summary>
internal sealed record WorkshopRehearsalHost(Action RequireDesktop, Func<Action, WorkshopMediaDisplay> Display,
    Action<string> RequireTools)
{
    [SupportedOSPlatform("windows")]
    internal static WorkshopRehearsalHost Current() => new(() =>
    {
        using var process = Process.GetCurrentProcess();
        WorkshopDesktop.RequireVisible(process.SessionId);
    }, WorkshopMediaDisplay.Current, WorkshopStillRecorder.RequireTools);
}

/// <summary>
/// A private observation. Only the optional operation runs with the output and save guards held.
/// </summary>
internal sealed record WorkshopRehearsalPlan(RetailProfilePaths Paths, WorkshopMediaInputs Inputs,
    WorkshopRehearsalSelection Selection, string Steam, WorkshopMediaLocalPair Pair, WorkshopMediaActivation Activation,
    IReadOnlyDictionary<MediaFile, MediaFileStamp?> Files, string DisplaySampleId, byte[] DisplayBytes,
    string DisplayDigest, string SaveDigest, MediaFileStamp OriginalSource)
{
    internal static async Task<WorkshopRehearsalPlan> InspectAsync(WorkshopMediaProfile profile, WorkshopRehearsalHost host,
        WorkshopMediaInputs inputs, WorkshopRehearsalSelection selection, TextWriter output, Action<string> remedy,
        CancellationToken token,
        Func<WorkshopRehearsalPlan, WorkshopMediaDisplay, WorkshopSaveInventory, WorkshopMediaOutput, Task>? operation = null)
    {
        var paths = profile.Paths;
        var game = Path.GetDirectoryName(inputs.Player)!;
        output.WriteLine("Read-only Blueprints preflight. Keep this report private.");
        var fixture = inputs.Sources.Fixture;
        var attempts = Path.Combine(paths.LeaseRoot, "attempts");
        RequireAttemptRoot();
        remedy("Select the original single-link QA source outside private attempt storage.");
        if (SmokeWorkspace.Within(fixture.Path, attempts))
            throw new InvalidDataException();
        var original = MediaFileStamp.Inspect(fixture.Path);
        if (original == null || !original.Sha256.Equals(fixture.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        remedy("Verify the selected game's unique Steam registration.");
        var steam = Path.Combine(RetailLaunch.RegisteredSteamRoot(inputs.Player, profile.Installations), "steam.exe");
        RequireQuietProfile();
        remedy("Verify the approved FFmpeg and FFprobe installation and both pinned hashes.");
        host.RequireTools(selection.Recorder);
        remedy("Verify the prior Local pair, original installation receipt, ownership marker and both independent sources.");
        var pair = await WorkshopMediaLocalPair.ReadAsync(paths, selection.Prior, inputs, token).ConfigureAwait(false);

        remedy("Choose a new private destination in an existing local parent outside protected paths.");
        var protectedRoots = new List<string>
        {
            paths.KleiRoot, paths.PersistentData, paths.LeaseRoot, game, Path.GetDirectoryName(steam)!,
            selection.Recorder, inputs.Sources.Candidate.Layout.ReleaseCandidatesDirectory, pair.PriorReleaseRoot,
            inputs.CompanionBundle, selection.Prior.CompanionBundle, selection.Manifest, inputs.Sources.Fixture.Path,
            Path.GetDirectoryName(inputs.Sources.Fixture.Path)!
        };
        if (selection.CloudStore != null) protectedRoots.Add(selection.CloudStore);
        using var destination = WorkshopMediaOutput.Select(selection.Destination, protectedRoots);

        remedy("Check protected profile files, options and rotating logs for readable ordinary files.");
        var files = Enum.GetValues<MediaFile>().ToDictionary(role => role, role => MediaFileStamp.Inspect(paths.ProtectedFile(role)));
        remedy("Verify mods.json registrations for both Local mods and all Spaced Out choices.");
        var activation = WorkshopMediaActivation.Create(ReadOriginal(MediaFile.Registry));
        RequireAttemptRoot();
        remedy("Verify the original active save selection in kplayerprefs.yaml is outside private attempt storage.");
        WorkshopProfileDeltas.RequireActiveSave(ReadOriginal(MediaFile.Preferences), attempts);
        remedy("Close the player and verify stable Unity display preferences.");
        var display = host.Display(RequireClosed);
        string sample = Guid.NewGuid().ToString("N");
        var snapshot = display.Capture(sample);

        output.WriteLine($"Scanning original saves and history under {paths.KleiRoot}. This may take several minutes.");
        output.Flush();
        remedy("Verify access to saves and history and the independently approved cloud store. Preserve every original.");
        using var inventory = WorkshopSaveInventory.Capture(paths, selection.CloudStore, token);
        remedy("Recheck the original Local trees, receipt and profile files. Preserve any concurrent changes.");
        pair.RequireOriginal(token);
        foreach (var (role, baseline) in files)
            if (MediaFileStamp.Inspect(paths.ProtectedFile(role)) != baseline) throw new InvalidDataException();
        remedy("Check for Unity display changes during the scan.");
        display.RequireBaseline(sample, snapshot.Bytes, snapshot.Sha256);
        remedy("Verify that the destination is still free.");
        destination.RequireFresh();
        RequireQuietProfile();
        remedy("Verify that the original QA source stayed unchanged throughout preflight.");
        if (MediaFileStamp.Inspect(fixture.Path) != original) throw new InvalidDataException();
        token.ThrowIfCancellationRequested();
        var plan = new WorkshopRehearsalPlan(paths, inputs, selection, steam, pair, activation, files, sample, snapshot.Bytes,
            snapshot.Sha256, inventory.BaselineSha256, original);
        if (operation != null) await operation(plan, display, inventory, destination).ConfigureAwait(false);
        return plan;

        byte[] ReadOriginal(MediaFile role)
        {
            var bytes = File.ReadAllBytes(paths.ProtectedFile(role));
            return MediaFileStamp.Hash(bytes) == files[role]?.Sha256 ? bytes : throw new InvalidDataException();
        }

        void RequireClosed()
        {
            if (!profile.CheckSession(steam)) throw new InvalidOperationException();
        }

        // A junction's physical target could otherwise pass both lexical comparisons.
        // Inspect only the known root, never a path taken from the save preference.
        void RequireAttemptRoot()
        {
            remedy("Verify that private attempt storage is absent or an ordinary, unlinked directory.");
            SmokeWorkspace.CheckPath(attempts);
            try
            {
                const FileAttributes mask = FileAttributes.Directory | FileAttributes.ReparsePoint;
                if ((File.GetAttributes(attempts) & mask) != FileAttributes.Directory) throw new InvalidDataException();
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        void RequireQuietProfile()
        {
            remedy("Use an active, unlocked Windows x64 desktop.");
            host.RequireDesktop();
            remedy("Close all ONI players for this account and run the registered Steam client in this session.");
            RequireClosed();
            remedy("Recover any previous attempt and verify the profile lease is idle.");
            RetailAttemptLease.RequireIdle(Path.Combine(paths.LeaseRoot, "profile.lock"));
            remedy("Resolve pending startup actions in kplayerprefs.yaml or settings.yml.");
            RetailStartup.Verify(game, paths.KleiRoot);
            RequireAttemptRoot();
        }
    }

    internal void Report(TextWriter output, bool capture = false, bool construction = false)
    {
        output.WriteLine($"Active desktop, player closed, Steam running at {Steam}. Keep Steam and Cloud settings unchanged.");
        output.WriteLine($"Game {Inputs.Player}. No pending startup. Idle lease location {Paths.LeaseRoot}.");
        output.WriteLine("Before staging, acquire the exclusive lease, recheck all inputs and retain verified private backups through recovery.");
        output.WriteLine($"Read-only QA source {Inputs.Sources.Fixture.Path} ({Inputs.Delivery.Sha256}). Load only a verified private copy.");
        output.WriteLine($"Fixture policy {Selection.Manifest} ({Inputs.Candidate.FixtureManifestSha256}). Pinned FFmpeg and FFprobe at {Selection.Recorder}.");
        output.WriteLine($"Prior product {Pair.Prior.CandidateDirectory} ({Pair.Prior.CandidateDigest}). Preserve receipt {Pair.ReceiptPath}.");
        output.WriteLine($"Selected product {Inputs.Sources.Candidate.Layout.CandidateDirectory} ({Inputs.Candidate.ContentDigest}).");
        output.WriteLine($"Prior companion {Pair.Prior.CompanionBundle} ({Pair.Prior.CompanionSha256}).");
        output.WriteLine($"Selected companion {Inputs.CompanionBundle} ({Inputs.CompanionSha256}).");
        output.WriteLine($"Verified Local pair at {Paths.ProductDirectory} and {Paths.CompanionDirectory}. Proposed in-place updates affect {Pair.Changes.Length} files.");
        foreach (var leaf in Pair.Changes)
            output.WriteLine($"{leaf.Role} {leaf.Path} from {leaf.Original.Sha256} to {leaf.Selected.Sha256}. Restore original bytes in place.");
        foreach (var (role, stamp) in Files)
            output.WriteLine($"{role} {Paths.ProtectedFile(role)} ({stamp?.Sha256 ?? "absent"}).");
        using var before = new MemoryStream(Activation.Before);
        var counts = WorkshopMediaActivation.Inspect(before);
        output.WriteLine($"EXPANSION1_ID enabled now (Local product {counts.Product}, Local companion {counts.Companion}, other {counts.Other}).");
        output.WriteLine(Activation.Changed ? "Propose only those two Local mods for Spaced Out. Preserve all other DLC choices."
            : "Only the Local pair is enabled for Spaced Out. Keep these registrations.");
        output.WriteLine($"Unity display snapshot {WorkshopMediaDisplay.Location} ({DisplayDigest}). Preserve exact names, types and data.");
        output.WriteLine(construction
            ? "Temporarily enable UnderConstructionLimit at 223–318 K in schema 1 Kelvin options. Restore the original options bytes or absence after verified exit."
            : capture ? "Preserve options."
            : "This dry run covers common changes only. A capture with --construction temporarily sets UnderConstructionLimit=true, " +
              "MinConstructionTemperature=223 and MaxConstructionTemperature=318 in Kelvin. Restore the original options bytes or absence after verified exit.");
        output.WriteLine("After verified exit restore registry, active save preference and rotating logs to original bytes or absence. Stop on conflicts.");
        output.WriteLine($"Save and history SHA-256 {SaveDigest}. Never overwrite or delete saves. Verify originals again after exit.");
        if (Selection.CloudStore != null) output.WriteLine($"Protected physical cloud store {Selection.CloudStore}.");
        output.WriteLine($"Proposed private stills directory {Selection.Destination}. Verify parent privacy and synchronization exclusions.");
        output.WriteLine("During capture kplayerprefs.yaml temporarily points SaveFilenameKey/ to the private colony.sav copy. Restore the original preference after exit.");
        if (!capture) output.WriteLine("Snapshot only. No lease acquired, backup made, staging authorized, game launched, capture performed or release evidence issued.");
    }
}
