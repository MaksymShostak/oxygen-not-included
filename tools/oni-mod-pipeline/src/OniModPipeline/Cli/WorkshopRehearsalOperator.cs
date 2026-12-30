using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Cli;

[SupportedOSPlatform("windows")]
internal static class WorkshopRehearsalOperator
{
    // WorkshopMediaRehearsal.Receive pins this exact Assembly-CSharp.dll, including its module ID.
    private const string SupportedGameSha256 = "cba727d58fbf6deb267bae45fa79f00f1138c24b594902308da1ee90794ef9e5";

    internal static async Task CaptureAsync(WorkshopRehearsalPlan plan, WorkshopMediaProfile profile,
        WorkshopRehearsalHost host, WorkshopMediaDisplay display, WorkshopSaveInventory saves,
        WorkshopMediaOutput output, TextWriter progress, Func<Task<WorkshopMediaInputs>> reread,
        Action<string> remedy, Action beginExecution, bool windowed1080p, CancellationToken token,
        bool proofOfConcept = false, bool coldRoom = false, bool haul = false, bool rocket = false, bool construction = false,
        bool film = false)
    {
        if (film && !haul) throw new InvalidDataException("A movie requires the Dirt haul.");
        if (haul && !coldRoom) throw new InvalidDataException("A Dirt haul requires the cold room.");
        if (coldRoom && !proofOfConcept) throw new InvalidDataException("The cold room requires a private proof.");
        if ((rocket || construction) && (!proofOfConcept || coldRoom || rocket && construction) ||
            plan.Inputs.Delivery.Id != (rocket ? WorkshopMediaPermit.RocketFixtureId : WorkshopMediaPermit.FixtureId))
            throw new InvalidDataException("Select one private proof scene and its matching fixture.");
        if (construction) RetailAttemptLease.MediaRecovery.RequireConstructionDirectory(profile.Paths, remedy);
        plan.Report(progress, capture: true, construction: construction);
        if (proofOfConcept)
            progress.WriteLine("Private proof of concept at the native client size. Ineligible for QA or publication.");
        if (windowed1080p)
            progress.WriteLine("Temporarily stage ResolutionWidth=1920 and ResolutionHeight=1080 in kplayerprefs.yaml and request 1920x1080 through Steam. Restore the original dimensions during reconciliation after ONI exits.");
        remedy("Recheck the candidate, fixture, game, companion and recorder after the save scan.");
        var inputs = await reread().ConfigureAwait(false);
        if (inputs.Candidate != plan.Inputs.Candidate || inputs.Sources.Fixture != plan.Inputs.Sources.Fixture ||
            inputs.Delivery != plan.Inputs.Delivery || inputs.CompanionSha256 != plan.Inputs.CompanionSha256 ||
            !inputs.CompanionFiles.SequenceEqual(plan.Inputs.CompanionFiles)) throw new InvalidDataException();
        if (inputs.Candidate.BuildReferenceSha256 != SupportedGameSha256)
        {
            remedy("Use a candidate and installed game build supported by the media companion.");
            throw new InvalidDataException();
        }
        host.RequireTools(plan.Selection.Recorder);
        RequireFreeProbes(profile.Paths, remedy);
        using var movie = film ? new WorkshopMotionRecorder.Pin() : null;
        if (film)
        {
            remedy(WorkshopMotionRecorder.SpaceRequirement);
            try { WorkshopMotionRecorder.RequireSpace(output.DirectoryPath); }
            catch (WorkshopMotionRecorder.SpaceException error)
            {
                remedy(error.Message);
                throw;
            }
            progress.WriteLine(WorkshopMotionRecorder.SpaceRequirement + " The movie may grow to 12 GiB if space permits. Recording stops on reserve pressure or excess output.");
            progress.WriteLine("Recording one silent 1920x1080 FFV1 movie from before the bin edit through hot Dirt delivery.");
        }
        remedy("Close ONI in every session and check the profile lease and private backup storage.");
        token.ThrowIfCancellationRequested();
        beginExecution();
        using var owner = RetailAttemptLease.MediaRecovery.BeginRehearsal(profile.Paths, RequireClosed, token);
        WorkshopStillResult result;
        try
        {
            progress.WriteLine($"Private rehearsal attempt {owner.AttemptId}");
            progress.WriteLine($"Temporary SaveFilenameKey/ target {Path.Combine(profile.Paths.LeaseRoot, "attempts", owner.AttemptId, "colony.sav")}");
            progress.Flush();
            remedy("Preparation stopped. Check the original Local pair, profile and private save copy.");
            token.ThrowIfCancellationRequested();
            owner.PrepareRehearsal(plan, profile, display, saves, windowed1080p, construction, remedy, token);
            remedy("Check the private results directory and available space.");
            output.Create(token);
            RequireFreeProbes(profile.Paths, remedy);
            remedy("Check the desktop and staged inputs before arming capture.");
            host.RequireDesktop();
            token.ThrowIfCancellationRequested();
            owner.ArmMedia(inputs.Delivery, inputs.Sources.Fixture, DateTime.UtcNow.AddMinutes(10), coldRoom, haul, rocket, construction);
            remedy(film ? "Player capture stopped. Inspect the private player log, partial movie and stills." :
                "Player capture stopped. Inspect the private player log and any partial stills.");
            result = await owner.RunPlayerAsync(inputs, profile, output, progress, token, proofOfConcept, movie).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                owner.RevokeMedia();
                owner.ReconcileRehearsal(profile, display, saves);
            }
            catch (Exception error)
            {
                remedy(RecoveryFailure(owner.AttemptId, error));
                throw;
            }
        }

        remedy("Profile reconciled. Check the private stills and result directory. No verified result was published.");
        token.ThrowIfCancellationRequested();
        if (result.AttemptId != owner.AttemptId) throw new InvalidDataException();
        output.RequirePair(result.Stills, proofOfConcept, haul, film, movie);
        token.ThrowIfCancellationRequested();
        string path = Path.Combine(output.DirectoryPath, "result.json");
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, new
            {
                schemaVersion = 1,
                kind = rocket ? "private-proto-rocket-proof-of-concept" :
                    construction ? "private-blueprints-construction-proof-of-concept" :
                    film ? "private-blueprints-haul-film-proof-of-concept" :
                    haul ? "private-blueprints-haul-proof-of-concept" :
                    coldRoom ? "private-blueprints-cold-proof-of-concept" :
                    proofOfConcept ? "private-blueprints-proof-of-concept" : "private-blueprints-rehearsal",
                profileReconciled = true,
                pixelAssessment = proofOfConcept ? "ineligible-for-qa-or-publication" : "pending", result
            }, JsonSerializerOptions.Web);
            file.Flush(true);
        }
        if (result.Stills.Movie is { } source)
            progress.WriteLine($"Inspect private {source.Name} ({source.Video.Frames} frames, maximum gap {source.Video.MaxGapMs} ms) for continuity and readability.");
        progress.WriteLine(rocket || construction
            ? $"Profile reconciled. Inspect scene.png (context), after.png ({(rocket ? "03" : "04")}) and before.png (intermediate). Result {path}"
            : haul
            ? $"Profile reconciled. Inspect scene.png (cover), after.png (01), 02-delivery.png and before.png (intermediate). Result {path}"
            : coldRoom
            ? $"Profile reconciled. Inspect scene.png (cover), after.png (01) and before.png (intermediate). Result {path}"
            : proofOfConcept
            ? $"Profile reconciled. Inspect the private colony, before and after PNGs. Result {path}"
            : $"Profile reconciled. Inspect both private PNGs for pixel quality. Result {path}");
    }

    internal static void Resume(WorkshopMediaProfile profile, WorkshopRehearsalHost host, string id, TextWriter progress,
        string? restoredRegistrySha256 = null, bool confirm1080pSessionChanges = false, int? acceptCurrentNextUniqueId = null,
        bool confirmPriorLogonEnded = false)
    {
        using var owner = RetailAttemptLease.MediaRecovery.Resume(profile.Paths, id, RequireClosed, restoredRegistrySha256,
            acceptCurrentNextUniqueId);
        progress.WriteLine($"Reconciling private rehearsal {id}. Save verification may take several minutes.");
        progress.Flush();
        owner.ReconcileRehearsal(profile, host.Display(RequireClosed), confirm1080pSessionChanges: confirm1080pSessionChanges,
            confirmPriorLogonEnded: confirmPriorLogonEnded);
        progress.WriteLine($"Reconciled {id}. No capture was started.");
    }

    private static void RequireClosed()
    {
        using var process = Process.GetCurrentProcess();
        WindowsPlayerInventory.RequireClosed(process);
    }

    private static void RequireFreeProbes(RetailProfilePaths paths, Action<string> remedy)
    {
        var saves = Path.Combine(paths.KleiRoot, "save_files");
        foreach (var path in new[] { Path.Combine(saves, "testfile"), Path.Combine(saves, "testsavefile"),
            Path.Combine(saves, "__SPCCHK"), Path.Combine(paths.KleiRoot, "test"), Path.Combine(paths.PersistentData, "test") })
        {
            remedy($"Native test path occupied or inaccessible. Preserve existing data at {path}.");
            try { _ = File.GetAttributes(path); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            throw new InvalidDataException();
        }
    }

    internal static string RecoveryFailure(string id, Exception error, bool preserveCounter = false,
        bool confirmPriorLogonEnded = false)
    {
        const string prefix = "Inspect protected files: ";
        string detail = "Check the registered attempt, original Steam session and protected files.";
        if (error is InvalidDataException { Message: RetailAttemptLease.MediaRecovery.LogonChanged })
        {
            detail = "The Windows logon changed. Only use the following command after confirming the original " +
                "Windows session signed out. Disconnecting is insufficient. Reopen the registered Steam client " +
                "under the same account.";
            confirmPriorLogonEnded = true;
        }
        else if (error is InvalidDataException && error.Message.StartsWith(prefix, StringComparison.Ordinal))
        {
            var surfaces = error.Message[prefix.Length..].Split(", ").Select(name => name switch
            {
                "Registry" or "Options" or "Preferences" or "PlayerLog" or "PreviousLog" or "QA source" or
                "private copy" or "save identities" or "saves and history" or "display" or "display restore" or "Steam session" => name,
                _ => "Local pair"
            }).Distinct().ToArray();
            detail = $"Inspect {string.Join(", ", surfaces)}.";
            if (surfaces.Contains("Steam session"))
                detail += " Check the registered Steam client under the same account in the current Windows session.";
            if (!preserveCounter && surfaces.Any(name => name is "Preferences" or "display" or "display restore"))
                detail += " For a windowed 1080p attempt, use --confirm-1080p-session-changes only for deferred " +
                    "Preferences still marked Applied or a display change you have confirmed belongs to this rehearsal. " +
                    "Preserve unfamiliar edits. Before any manual restore, confirm that every edit you would replace " +
                    "belongs to this rehearsal. If Preferences is already marked Restoring and ownership is confirmed, " +
                    "manually restore the original bytes to the original file from a verified backup and check them before retrying.";
        }
        if (preserveCounter)
            detail += " Do not write Preferences. Inspect any differences against the verified backup. " +
                "Retry only when the accepted ints.NextUniqueID is the sole difference and any display change belongs to this rehearsal.";
        return $"Reconciliation incomplete. {detail} Preserve backups and saves. Only after all ONI sessions close, " +
            $"Steam has no pending launch and recording has ended, run capture-workshop-media reconcile-blueprints --shared-profile-workshop-media " +
            $"--reconcile-attempt {id} --confirm-no-pending-steam-launch-and-recorder-finished" +
            (confirmPriorLogonEnded ? " --confirm-prior-logon-ended" : "");
    }
}
