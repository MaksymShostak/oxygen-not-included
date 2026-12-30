using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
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
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Windowed1080p = false,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConstructionOptionsDigest = null,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefreshIntermediateDigest = null,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? LogonTime = null);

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

        internal static void RequireConstructionDirectory(RetailProfilePaths profile, Action<string>? remedy)
        {
            string parent = Path.GetDirectoryName(profile.ProtectedFile(MediaFile.Options))!;
            if (Directory.Exists(parent)) return;
            string message = $"Construction options directory missing or inaccessible. Provide this directory before retrying: {parent}";
            remedy?.Invoke(message);
            throw new DirectoryNotFoundException(message);
        }

        /// <summary>The caller keeps the save guard and output reservation through reconciliation.</summary>
        internal void PrepareRehearsal(WorkshopRehearsalPlan plan, WorkshopMediaProfile profile,
            WorkshopMediaDisplay display, WorkshopSaveInventory saves, bool windowed1080p = false, bool construction = false,
            Action<string>? remedy = null, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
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
                inputs.Delivery.Id is not (WorkshopMediaPermit.FixtureId or WorkshopMediaPermit.RocketFixtureId) || inputs.Delivery.Bytes <= 0 ||
                inputs.Delivery.Bytes != source.ByteLength || inputs.Delivery.Sha256 != source.Sha256 ||
                plan.OriginalSource.Sha256.ToLowerInvariant() != source.Sha256)
                throw new InvalidDataException("Rehearsal inputs changed.");

            if (MediaFileStamp.Inspect(selection.Manifest)?.Sha256.ToLowerInvariant() != inputs.Candidate.FixtureManifestSha256)
                throw new InvalidDataException("Rehearsal fixture policy changed.");
            RequireSession(profile, inputs.Player, plan.Steam, session);
            long logonTime = WorkshopDesktop.RequireLogonTime(profile.LogonTime(session));
            saves.RequireHeld(paths, selection.CloudStore, plan.SaveDigest, token);
            Verify(rows, staged: false);
            plan.Pair.RequireOriginal(token);
            var pair = WorkshopMediaLocalPair.ReadAsync(paths, selection.Prior, inputs, token)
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
            var originalOptions = construction && plan.Files[MediaFile.Options] != null
                ? File.ReadAllBytes(BackupPath(MediaFile.Options)) : null;
            var options = construction ? ConstructionOptions(originalOptions) : null;
            display.RequireBaseline(plan.DisplaySampleId, plan.DisplayBytes, plan.DisplayDigest);
            var snapshot = display.Capture(AttemptId);
            using var prior = JsonDocument.Parse(plan.DisplayBytes);
            using var current = JsonDocument.Parse(snapshot.Bytes);
            if (!JsonElement.DeepEquals(prior.RootElement.GetProperty("Values"), current.RootElement.GetProperty("Values")))
                throw new InvalidDataException("Rehearsal display changed.");

            token.ThrowIfCancellationRequested();
            if (construction) RequireConstructionDirectory(paths, remedy);
            originalSave = OpenVerified(source.Path, plan.OriginalSource);
            if (originalSave.Length != source.ByteLength) throw new InvalidDataException("Unexpected QA save length.");
            originalSave.Position = 0;
            var copy = WritePrivate(CopyPath, originalSave, requireClosed, token);
            if (copy.Sha256 != plan.OriginalSource.Sha256 || copy.Identity == plan.OriginalSource.Identity)
                throw new InvalidDataException("Unexpected private save.");
            workingSave = OpenVerified(CopyPath, copy);
            var binding = new RehearsalBinding(source, plan.OriginalSource, copy, inputs.Delivery, plan.Steam,
                session, inputs.Player, RehearsalLogPath, inputs.Candidate, inputs.Sources.Candidate.Layout.CandidateDirectory,
                inputs.CompanionBundle, inputs.CompanionSha256, selection.Recorder, selection.Destination,
                selection.CloudStore, plan.SaveDigest, snapshot.Bytes, snapshot.Sha256,
                MediaFileStamp.Hash(activation.After), MediaFileStamp.Hash(selected), windowed1080p,
                options == null ? null : MediaFileStamp.Hash(options), LogonTime: logonTime);
            Publish(rows with { Preparing = null, Rehearsal = binding });
            void RequireCurrent()
            {
                token.ThrowIfCancellationRequested();
                saves.RequireBinding(paths, binding.CloudStore, binding.SaveDigest);
                RequireSession(profile, binding.Player, binding.Steam, binding.Session);
                RequireSavePins(binding);
                display.RequireBaseline(AttemptId, binding.DisplayBytes, binding.DisplayDigest);
                token.ThrowIfCancellationRequested();
            }

            RequireCurrent();
            canStage = true;
            try
            {
                StageLocalPair(pair, token);
                RequireCurrent();
                if (activation.Changed) Stage(MediaFile.Registry, activation.Before, activation.After, token);
                RequireCurrent();
                Stage(MediaFile.Preferences, prefs, selected, token);
                if (options != null)
                {
                    RequireCurrent();
                    Stage(MediaFile.Options, originalOptions, options, token);
                }
                pair.RequireSelected(token);
                RequireCurrent();
                requirePrepared = () =>
                {
                    RequireCurrent();
                    RetailStartup.Verify(Path.GetDirectoryName(inputs.Player)!, paths.KleiRoot);
                    RequireAbsent(RehearsalLogPath);
                    saves.RequireHeld(paths, binding.CloudStore, binding.SaveDigest, token);
                    token.ThrowIfCancellationRequested();
                };
            }
            finally { canStage = false; }
        }

        private static byte[] ConstructionOptions(byte[]? original)
        {
            // Match DeliveryTemperatureOptionsStore's limits and reject ambiguous legacy units.
            const int maximumBytes = 65536;
            if (original is { Length: > maximumBytes }) throw new InvalidDataException("Options exceed 64 KiB.");
            var options = original == null
                ? new JsonObject { ["SchemaVersion"] = 1, ["TemperatureUnit"] = "kelvin" }
                : JsonNode.Parse(original, documentOptions: new() { AllowDuplicateProperties = false, MaxDepth = 8 }) as JsonObject;
            if (options?["SchemaVersion"] is not JsonValue version || !version.TryGetValue<int>(out var schema) || schema != 1 ||
                options["TemperatureUnit"] is not JsonValue unit || !unit.TryGetValue<string>(out var name) || name != "kelvin" ||
                options.TryGetPropertyValue("CheckTemperatureForStatusItems", out var check) &&
                check?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Construction requires schema 1 Kelvin options or an absent file.");
            options["UnderConstructionLimit"] = true;
            options["MinConstructionTemperature"] = 223;
            options["MaxConstructionTemperature"] = 318;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(options);
            return bytes.Length <= maximumBytes ? bytes : throw new InvalidDataException("Staged options exceed 64 KiB.");
        }

        private void RequireSelected(Inventory rows, RetailFixtureManifest.Fixture fixture, FileDigest source, int protocol)
        {
            if ((protocol == 7) != (rows.Rehearsal?.ConstructionOptionsDigest != null))
                throw new InvalidDataException("Construction options must match the selected scene.");
            if (rows.Rehearsal is not { } binding) return;
            if (requirePrepared == null || binding.Fixture != fixture || binding.Source != source || rows.Local == null ||
                rows.Files.Any(row => row.Role switch
                {
                    MediaFile.Registry => (row.Temporary ?? row.Original)?.Sha256 != binding.RegistryDigest,
                    MediaFile.Preferences => row.Temporary?.Sha256 != binding.PreferencesDigest,
                    MediaFile.Options => row.Temporary?.Sha256 != binding.ConstructionOptionsDigest,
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

        private void RequireWindowExit(string path, FileStream backup, MediaFileStamp current, RehearsalBinding binding)
        {
            backup.Position = 0;
            byte[] baseline = new byte[backup.Length];
            backup.ReadExactly(baseline);
            var selected = WorkshopProfileDeltas.PlanPrivateSave(baseline, paths, AttemptId);
            var staged = WorkshopProfileDeltas.PlanWindowed1080p(selected);
            if (MediaFileStamp.Hash(staged) != binding.PreferencesDigest) throw new InvalidDataException();

            using var file = OpenVerified(path, current);
            // Session rollover adds at most one digit. The exact fractional refresh pair adds 7 + 6.
            if (file.Length - staged.LongLength is not (0 or 1 or 13 or 14)) throw new InvalidDataException();
            file.Position = 0;
            byte[] observed = new byte[file.Length];
            file.ReadExactly(observed);
            if (!WorkshopWindowPreferences.MatchesExit(staged, observed, binding.Fixture)) throw new InvalidDataException();
        }

        internal const string LogonChanged = "The original Windows logon is no longer current.";

        internal static int RecoverySession(int prior, int current, bool resumed, bool confirmed, Func<int[]> sessionIds,
            long? priorLogon = null, long? currentLogon = null)
        {
            bool changed = prior != current;
            if (priorLogon is long saved)
                changed |= WorkshopDesktop.RequireLogonTime(saved) != WorkshopDesktop.RequireLogonTime(currentLogon ?? 0);
            if (!confirmed)
            {
                if (changed) throw new InvalidDataException(LogonChanged);
                return current;
            }
            if (!resumed || prior <= 0 || current <= 0 || !changed)
                throw new InvalidOperationException("Expected a resumed rehearsal from another Windows logon.");
            var sessions = sessionIds();
            if (!sessions.Contains(current) || (prior != current && sessions.Contains(prior)))
                throw new InvalidDataException(LogonChanged);
            return current;
        }

        internal void ReconcileRehearsal(WorkshopMediaProfile profile, WorkshopMediaDisplay display,
            WorkshopSaveInventory? saves = null, bool confirm1080pSessionChanges = false, bool confirmPriorLogonEnded = false)
        {
            var rows = Load();
            if (profile.Paths != paths || (rows.Preparing != true && rows.Rehearsal == null))
                throw new InvalidOperationException("No matching rehearsal obligation.");
            RequireSettledForRestore();
            using var host = Process.GetCurrentProcess();
            long? recoveryLogon = null;
            // Same-session Steam conflicts still allow independent restoration of verified rows.
            if (rows.Rehearsal is { } prior) CheckRecoverySession(prior, entering: true);
            else if (confirmPriorLogonEnded) throw new InvalidOperationException("Missing rehearsal session.");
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
                    Check("display restore", () => display.RestoreWindowed1080p(AttemptId, binding.DisplayBytes, binding.DisplayDigest,
                        resumedAttempt ? binding.RefreshIntermediateDigest : null, intermediate =>
                        {
                            RequireSettledForRestore();
                            Publish(Load() with { Rehearsal = binding with { RefreshIntermediateDigest = intermediate } });
                        }));
                Check("display", CheckDisplay);
                Check("Steam session", () => CheckRecoverySession(binding));
                RequireNoConflicts(conflicts);
                PublishIdle(Load(), () =>
                {
                    CheckRecoverySession(binding);
                    CheckDisplay();
                    RequireSavePins(binding);
                    (saves ?? resumed!).RequireHeld(paths, binding.CloudStore, binding.SaveDigest);
                });
            }
            finally { resumed?.Dispose(); }

            void CheckDisplay() => display.RequireBaseline(AttemptId, binding.DisplayBytes, binding.DisplayDigest);
            void CheckRecoverySession(RehearsalBinding context, bool entering = false)
            {
                if (context.LogonTime.HasValue || confirmPriorLogonEnded)
                {
                    long current = WorkshopDesktop.RequireLogonTime(profile.LogonTime(host.SessionId));
                    if (entering) recoveryLogon = current;
                    else if (current != recoveryLogon) throw new InvalidDataException(LogonChanged);
                }
                int session = RecoverySession(context.Session, host.SessionId, resumedAttempt,
                    confirmPriorLogonEnded, WorkshopDesktop.SessionIds, context.LogonTime, recoveryLogon);
                if (!entering || confirmPriorLogonEnded)
                    RequireSession(profile, context.Player, context.Steam, session);
            }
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
