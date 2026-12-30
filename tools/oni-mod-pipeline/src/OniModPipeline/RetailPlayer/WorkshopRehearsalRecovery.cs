using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaksymShostak.OniModPipeline.ContentIntegrity;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

internal sealed partial class RetailAttemptLease
{
    internal sealed partial class MediaRecovery
    {
        internal sealed record RehearsalBinding(FileDigest Source, MediaFileStamp Original, MediaFileStamp Copy,
            RetailFixtureManifest.Fixture Fixture, string Steam, int Session, string Player, string Log,
            RetailAcceptanceCandidate Candidate, string CandidateDirectory, string CompanionBundle, string CompanionSha256,
            string Recorder, string Destination, string? CloudStore, string SaveDigest, byte[] DisplayBytes,
            string DisplayDigest, string RegistryDigest, string PreferencesDigest,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Windowed1080p = false);

        internal string RehearsalLogPath => Path.Combine(root, "Player.log");
        private string CopyPath => Path.Combine(paths.LeaseRoot, "attempts", AttemptId, "colony.sav");
        internal RehearsalBinding? RehearsalContext => Load().Rehearsal;

        private bool canPrepare;
        private Action? requirePrepared;
        // These pins outlive permit revocation. Release only with the lease, including failed preparation.
        private FileStream? originalSave;
        private FileStream? workingSave;

        private void ReleaseSaves()
        {
            workingSave?.Dispose();
            originalSave?.Dispose();
        }

        private void RequireSavePins(RehearsalBinding binding)
        {
            if (originalSave == null || workingSave == null ||
                MediaFileStamp.RequireIdentity(originalSave, binding.Source.Path) != binding.Original.Identity ||
                MediaFileStamp.RequireIdentity(workingSave, CopyPath) != binding.Copy.Identity)
                throw new InvalidDataException("Rehearsal save custody changed.");
        }

        private void RequireSession(WorkshopMediaProfile profile, string player, string steam, int session)
        {
            requireClosed();
            using var host = Process.GetCurrentProcess();
            if (profile.Paths != paths || host.SessionId != session ||
                Path.Combine(RetailLaunch.RegisteredSteamRoot(player, profile.Installations), "steam.exe") != steam ||
                !profile.CheckSession(steam))
                throw new InvalidDataException("Rehearsal session changed.");
        }

        /// <summary>The caller keeps the save guard and output reservation through reconciliation.</summary>
        internal void PrepareRehearsal(WorkshopRehearsalPlan plan, WorkshopMediaProfile profile,
            WorkshopMediaDisplay display, WorkshopSaveInventory saves, bool windowed1080p = false)
        {
            var rows = Load();
            if (!canPrepare || rows.Preparing != true) throw new InvalidOperationException();
            canPrepare = false;
            var inputs = plan.Inputs;
            var selection = plan.Selection;
            var source = inputs.Sources.Fixture;
            using var host = Process.GetCurrentProcess();
            int session = host.SessionId;
            if (paths != plan.Paths || plan.Pair.Prior != selection.Prior ||
                rows.Files.Any(row => row.Original != plan.Files[row.Role]) ||
                SmokeWorkspace.Within(source.Path, Path.Combine(paths.LeaseRoot, "attempts")) ||
                inputs.Delivery.Id != "blueprints-delivery" || inputs.Delivery.Bytes <= 0 ||
                inputs.Delivery.Bytes != source.ByteLength || inputs.Delivery.Sha256 != source.Sha256 ||
                plan.OriginalSource.Sha256.ToLowerInvariant() != source.Sha256)
                throw new InvalidDataException("Rehearsal inputs changed.");

            if (MediaFileStamp.Inspect(selection.Manifest)?.Sha256.ToLowerInvariant() != inputs.Candidate.FixtureManifestSha256)
                throw new InvalidDataException("Rehearsal fixture policy changed.");
            RequireSession(profile, inputs.Player, plan.Steam, session);
            saves.RequireHeld(paths, selection.CloudStore, plan.SaveDigest);
            Verify(rows, staged: false);
            plan.Pair.RequireOriginal();
            var pair = WorkshopMediaLocalPair.ReadAsync(paths, selection.Prior, inputs, CancellationToken.None)
                .GetAwaiter().GetResult();
            if (pair.Receipt != plan.Pair.Receipt || !pair.Directories.SequenceEqual(plan.Pair.Directories) ||
                !pair.Leaves.Select(leaf => (leaf.Path, leaf.Original, leaf.Selected))
                    .SequenceEqual(plan.Pair.Leaves.Select(leaf => (leaf.Path, leaf.Original, leaf.Selected))))
                throw new InvalidDataException("Rehearsal Local pair changed.");
            RetailStartup.Verify(Path.GetDirectoryName(inputs.Player)!, paths.KleiRoot);
            var activation = WorkshopMediaActivation.Create(File.ReadAllBytes(BackupPath(MediaFile.Registry)));
            if (!activation.Before.AsSpan().SequenceEqual(plan.Activation.Before) ||
                !activation.After.AsSpan().SequenceEqual(plan.Activation.After))
                throw new InvalidDataException("Rehearsal activation changed.");
            var prefs = File.ReadAllBytes(BackupPath(MediaFile.Preferences));
            var selected = WorkshopProfileDeltas.PlanPrivateSave(prefs, paths, AttemptId);
            if (windowed1080p) selected = WorkshopProfileDeltas.PlanWindowed1080p(selected);
            display.RequireBaseline(plan.DisplaySampleId, plan.DisplayBytes, plan.DisplayDigest);
            var snapshot = display.Capture(AttemptId);
            using var prior = JsonDocument.Parse(plan.DisplayBytes);
            using var current = JsonDocument.Parse(snapshot.Bytes);
            if (!JsonElement.DeepEquals(prior.RootElement.GetProperty("Values"), current.RootElement.GetProperty("Values")))
                throw new InvalidDataException("Rehearsal display changed.");

            originalSave = OpenVerified(source.Path, plan.OriginalSource);
            if (originalSave.Length != source.ByteLength) throw new InvalidDataException("Unexpected QA save length.");
            originalSave.Position = 0;
            var copy = WritePrivate(CopyPath, originalSave, requireClosed);
            if (copy.Sha256 != plan.OriginalSource.Sha256 || copy.Identity == plan.OriginalSource.Identity)
                throw new InvalidDataException("Unexpected private save.");
            workingSave = OpenVerified(CopyPath, copy);
            var binding = new RehearsalBinding(source, plan.OriginalSource, copy, inputs.Delivery, plan.Steam,
                session, inputs.Player, RehearsalLogPath, inputs.Candidate, inputs.Sources.Candidate.Layout.CandidateDirectory,
                inputs.CompanionBundle, inputs.CompanionSha256, selection.Recorder, selection.Destination,
                selection.CloudStore, plan.SaveDigest, snapshot.Bytes, snapshot.Sha256,
                MediaFileStamp.Hash(activation.After), MediaFileStamp.Hash(selected), windowed1080p);
            Publish(rows with { Preparing = null, Rehearsal = binding });
            void RequireCurrent()
            {
                saves.RequireBinding(paths, binding.CloudStore, binding.SaveDigest);
                RequireSession(profile, binding.Player, binding.Steam, binding.Session);
                RequireSavePins(binding);
                display.RequireBaseline(AttemptId, binding.DisplayBytes, binding.DisplayDigest);
            }

            RequireCurrent();
            canStage = true;
            try
            {
                StageLocalPair(pair);
                RequireCurrent();
                if (activation.Changed) Stage(MediaFile.Registry, activation.Before, activation.After);
                RequireCurrent();
                Stage(MediaFile.Preferences, prefs, selected);
                pair.RequireSelected();
                RequireCurrent();
                requirePrepared = () =>
                {
                    RequireCurrent();
                    RetailStartup.Verify(Path.GetDirectoryName(inputs.Player)!, paths.KleiRoot);
                    RequireAbsent(RehearsalLogPath);
                    saves.RequireHeld(paths, binding.CloudStore, binding.SaveDigest);
                };
            }
            finally { canStage = false; }
        }

        private void RequireSelected(Inventory rows, RetailFixtureManifest.Fixture fixture, FileDigest source)
        {
            if (rows.Rehearsal is not { } binding) return;
            if (requirePrepared == null || binding.Fixture != fixture || binding.Source != source || rows.Local == null ||
                rows.Files.Any(row => row.Role switch
                {
                    MediaFile.Registry => (row.Temporary ?? row.Original)?.Sha256 != binding.RegistryDigest,
                    MediaFile.Preferences => row.Temporary?.Sha256 != binding.PreferencesDigest,
                    _ => row.State != Phase.Baseline
                }))
                throw new InvalidDataException("Rehearsal staging incomplete.");
            requirePrepared();
        }

        // An uncertain launch or recorder requires explicit recovery with a new lease owner.
        private void RequireSettledForRestore()
        {
            if (armed != null) throw new InvalidOperationException("Revoke the media permit before recovery.");
            if (launchPending || recorderPending)
                throw new InvalidOperationException($"Workshop process exit unconfirmed. Recovery pending for {AttemptId}.");
            requireClosed();
        }

        private void RequireWindowExit(string path, FileStream backup, MediaFileStamp current, string stagedDigest)
        {
            backup.Position = 0;
            byte[] baseline = new byte[backup.Length];
            backup.ReadExactly(baseline);
            var selected = WorkshopProfileDeltas.PlanPrivateSave(baseline, paths, AttemptId);
            var staged = WorkshopProfileDeltas.PlanWindowed1080p(selected);
            if (MediaFileStamp.Hash(staged) != stagedDigest) throw new InvalidDataException();

            using var file = OpenVerified(path, current);
            // Session rollover adds at most one digit. The exact fractional refresh pair adds 7 + 6.
            if (file.Length - staged.LongLength is not (0 or 1 or 13 or 14)) throw new InvalidDataException();
            file.Position = 0;
            byte[] observed = new byte[file.Length];
            file.ReadExactly(observed);
            if (!WorkshopWindowPreferences.MatchesExit(staged, observed)) throw new InvalidDataException();
        }

        internal void ReconcileRehearsal(WorkshopMediaProfile profile, WorkshopMediaDisplay display,
            WorkshopSaveInventory? saves = null, bool confirm1080pSessionChanges = false)
        {
            var rows = Load();
            if (profile.Paths != paths || (rows.Preparing != true && rows.Rehearsal == null))
                throw new InvalidOperationException("No matching rehearsal obligation.");
            RequireSettledForRestore();
            canPrepare = false;
            requirePrepared = null;
            bool allowWindowExit = rows.Rehearsal is { Windowed1080p: true } &&
                (resumedAttempt ? confirm1080pSessionChanges : authenticatedPeerExited);
            var conflicts = RestoreRows(allowWindowExit);
            if (rows.Rehearsal is not { } binding)
            {
                // This revision can never be staged or armed. Even a partial private copy stays in place.
                RequireNoConflicts(conflicts);
                PublishIdle(Load(), RequireSettledForRestore);
                return;
            }

            WorkshopSaveInventory? resumed = null;
            try
            {
                Check("QA source", () => originalSave ??= OpenVerified(binding.Source.Path, binding.Original));
                Check("private copy", () => workingSave ??= OpenVerified(CopyPath, binding.Copy));
                Check("save identities", () =>
                {
                    RequireSavePins(binding);
                    if (MediaFileStamp.Read(originalSave!, binding.Source.Path) != binding.Original ||
                        MediaFileStamp.Read(workingSave!, CopyPath) != binding.Copy)
                        throw new InvalidDataException();
                });
                Check("saves and history", () =>
                {
                    if (saves == null) resumed = WorkshopSaveInventory.Resume(paths, binding.CloudStore, binding.SaveDigest, default);
                    else
                    {
                        saves.RequireBinding(paths, binding.CloudStore, binding.SaveDigest);
                        saves.Verify(default);
                    }
                });
                if (allowWindowExit)
                    Check("display restore", () => display.RestoreWindowed1080p(AttemptId, binding.DisplayBytes, binding.DisplayDigest));
                Check("display", CheckDisplay);
                Check("Steam session", CheckSession);
                RequireNoConflicts(conflicts);
                PublishIdle(Load(), () =>
                {
                    CheckSession();
                    CheckDisplay();
                    RequireSavePins(binding);
                    (saves ?? resumed!).RequireHeld(paths, binding.CloudStore, binding.SaveDigest);
                });
            }
            finally { resumed?.Dispose(); }

            void CheckDisplay() => display.RequireBaseline(AttemptId, binding.DisplayBytes, binding.DisplayDigest);
            void CheckSession() => RequireSession(profile, binding.Player, binding.Steam, binding.Session);
            void Check(string surface, Action verify)
            {
                try { verify(); }
                catch (Exception problem) when (IsConflict(problem) || problem is InvalidOperationException or ArgumentException)
                {
                    conflicts.Add(surface);
                }
            }
        }
    }
}
