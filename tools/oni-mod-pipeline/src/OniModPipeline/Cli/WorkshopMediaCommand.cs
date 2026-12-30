using System.CommandLine;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Cli;

/// <summary>Inspect, explicitly capture or reconcile a private Blueprints rehearsal.</summary>
internal static class WorkshopMediaCommand
{
    internal static Command Create(Func<WorkshopMediaProfile>? resolveProfile = null, WorkshopRehearsalHost? host = null)
    {
        var command = new Command("capture-workshop-media", "Prepare Workshop media for Delivery Temperature Limit.");
        var inspect = new Command("inspect-inputs", "Check the selected media sources without launching the player.");
        var rocket = AddRocket(inspect);
        var inputs = new InputOptions(inspect);
        inspect.SetAction(async (result, token) =>
        {
            try
            {
                var verified = await inputs.ReadAsync(result, token, result.GetValue(rocket)).ConfigureAwait(false);
                result.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(new
                {
                    schemaVersion = 1,
                    kind = "workshop-media-inputs",
                    candidateDigest = verified.Candidate.ContentDigest,
                    fixtureId = verified.Delivery.Id,
                    fixtureSha256 = verified.Delivery.Sha256,
                    retailFixtureManifestSha256 = verified.Candidate.FixtureManifestSha256,
                    gameAssemblySha256 = verified.Candidate.BuildReferenceSha256,
                    companionSha256 = verified.CompanionSha256
                }));
                return (int)PipelineExitCode.Success;
            }
            catch (Exception error) when (IsInputError(error))
            {
                result.InvocationConfiguration.Error.WriteLine(error is BadImageFormatException
                    ? "Select a valid managed companion DLL." : error.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        command.Subcommands.Add(inspect);

        var profile = new Command("inspect-profile", "Print a private, read-only Windows profile inventory for this rehearsal.");
        var sources = new InputOptions(profile);
        var consent = new Option<bool>("--shared-profile-workshop-media") { Required = true, Arity = ArgumentArity.Zero };
        profile.Options.Add(consent);
        profile.SetAction(async (result, token) =>
        {
            var console = result.InvocationConfiguration;
            if (!result.GetValue(consent) || (resolveProfile == null && !OperatingSystem.IsWindows()))
            {
                console.Error.WriteLine("Use --shared-profile-workshop-media on Windows.");
                return (int)PipelineExitCode.InvalidInput;
            }

            // Input and parser errors can contain private paths or arbitrary text from a profile.
            string remedy = "Verify the selected sources with inspect-inputs before inspecting the profile.";
            try
            {
                var verified = await sources.ReadAsync(result, token).ConfigureAwait(false);
                remedy = "Check access to the current Windows profile and Steam installation.";
                var account = (resolveProfile ?? WorkshopMediaProfile.Current)();
                return await account.InspectAsync(verified, console.Output, console.Error, token).ConfigureAwait(false)
                    ? (int)PipelineExitCode.Success : (int)PipelineExitCode.InvalidInput;
            }
            catch (Exception error) when (IsInputError(error) || error is System.Security.SecurityException)
            {
                console.Error.WriteLine(remedy);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        command.Subcommands.Add(profile);
        command.Subcommands.Add(Rehearse(resolveProfile, host));
        command.Subcommands.Add(Reconcile(resolveProfile, host));
        return command;
    }

    private static Option<bool> AddRocket(Command command)
    {
        var rocket = new Option<bool>("--rocket") { Arity = ArgumentArity.Zero,
            Description = "Select the proto-current fixture for the private rocket cabin proof." };
        command.Options.Add(rocket);
        return rocket;
    }

    private static Command Rehearse(Func<WorkshopMediaProfile>? resolveProfile, WorkshopRehearsalHost? host)
    {
        var command = new Command("rehearse-blueprints", "Read-only private preflight for Blueprints unless --capture is supplied.");
        var capture = new Option<bool>("--capture") { Arity = ArgumentArity.Zero,
            Description = "Temporarily stage the Local pair, activation and save pointer, launch ONI and capture private stills." };
        command.Options.Add(capture);
        var proofOfConcept = new Option<bool>("--proof-of-concept") { Arity = ArgumentArity.Zero,
            Description = "With --capture, accept any stable native client size for private proof only. Ineligible for QA or publication." };
        command.Options.Add(proofOfConcept);
        var coldRoom = new Option<bool>("--cold-room") { Arity = ArgumentArity.Zero,
            Description = "Stage the cold-room cover and 01 bin view for a private proof of concept." };
        command.Options.Add(coldRoom);
        var haul = new Option<bool>("--haul") { Arity = ArgumentArity.Zero,
            Description = "Capture the private 02 Dirt delivery and verify the hot haul after Clear." };
        command.Options.Add(haul);
        var film = new Option<bool>("--film") { Arity = ArgumentArity.Zero,
            Description = "Record the private haul as one silent 1920x1080 FFV1 movie alongside the stills. " +
                "Requires --windowed-1080p. " + WorkshopMotionRecorder.SpaceRequirement };
        command.Options.Add(film);
        var rocket = AddRocket(command);
        var construction = new Option<bool>("--construction") { Arity = ArgumentArity.Zero,
            Description = "Capture the private Insulated Tile material picker before placement." };
        command.Options.Add(construction);
        var windowed1080p = new Option<bool>("--windowed-1080p") { Arity = ArgumentArity.Zero,
            Description = "With --capture, temporarily request 1920x1080 in windowed ONI and restore the original dimensions after exit." };
        command.Options.Add(windowed1080p);
        command.Validators.Add(result =>
        {
            if (result.GetValue(proofOfConcept) && !result.GetValue(capture))
                result.AddError("--proof-of-concept requires --capture.");
            if (result.GetValue(rocket) || result.GetValue(construction))
            {
                if (!result.GetValue(capture) || !result.GetValue(proofOfConcept))
                    result.AddError("--rocket and --construction each require --capture and --proof-of-concept.");
                if (result.GetValue(coldRoom) || result.GetValue(haul) || result.GetValue(rocket) && result.GetValue(construction))
                    result.AddError("Choose only one of --rocket, --construction or the --cold-room scene with optional --haul.");
                if (result.GetValue(rocket) && !result.GetValue(windowed1080p))
                    result.AddError("--rocket requires --windowed-1080p for preference recovery.");
            }
            if (result.GetValue(coldRoom) && (!result.GetValue(capture) || !result.GetValue(proofOfConcept)))
                result.AddError("--cold-room requires --capture and --proof-of-concept.");
            if (result.GetValue(haul) && (!result.GetValue(coldRoom) || !result.GetValue(proofOfConcept) || !result.GetValue(capture)))
                result.AddError("--haul requires --cold-room, --proof-of-concept and --capture.");
            if (result.GetValue(film) && (!result.GetValue(haul) || !result.GetValue(coldRoom) ||
                !result.GetValue(proofOfConcept) || !result.GetValue(capture)))
                result.AddError("--film requires --haul, --cold-room, --proof-of-concept and --capture.");
            else if (result.GetValue(film) && !result.GetValue(windowed1080p))
                result.AddError("--film requires --windowed-1080p for recording and preference recovery.");
            if (result.GetValue(windowed1080p) && !result.GetValue(capture))
                result.AddError("--windowed-1080p requires --capture.");
        });
        var sources = new InputOptions(command);
        var consent = new Option<bool>("--shared-profile-workshop-media") { Required = true, Arity = ArgumentArity.Zero };
        command.Options.Add(consent);
        var prior = Add("--prior-candidate", "Original Local candidate with its verified installation receipt.");
        var digest = Add("--prior-candidate-digest", "Independently verified original release-content SHA-256.");
        var bundle = Add("--prior-companion-directory", "Independent original companion bundle.");
        var sha = Add("--prior-companion-sha256", "Independently verified original OniPlayerTests.dll SHA-256.");
        var recorder = Add("--recorder-directory", "Approved physical FFmpeg and FFprobe directory.");
        var destination = Add("--results-directory", "New directory in a private, unsynchronized local parent.");
        var cloud = Add("--cloud-save-store", "Only for an existing cloud symlink. Supply its independently verified physical directory.", false);
        command.SetAction(async (result, token) =>
        {
            var console = result.InvocationConfiguration;
            if (!result.GetValue(consent) || !OperatingSystem.IsWindows())
            {
                console.Error.WriteLine("Use --shared-profile-workshop-media on Windows.");
                return (int)PipelineExitCode.InvalidInput;
            }

            bool executing = false;
            string remedy = "Supply canonical absolute local paths for all rehearsal inputs and the destination.";
            try
            {
                var previous = new MediaLocalSources(result.GetValue(prior)!, result.GetValue(digest)!,
                    result.GetValue(bundle)!, result.GetValue(sha)!);
                var selection = new WorkshopRehearsalSelection(previous, result.GetValue(recorder)!,
                    result.GetValue(destination)!, result.GetValue(cloud), sources.ManifestPath(result));
                foreach (string path in sources.SourcePaths(result).Concat(selection.Paths()))
                {
                    WorkshopMediaOutput.RequireAbsolute(path);
                    if (path.Split('\\').Skip(1).Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')))
                        throw new InvalidDataException();
                    SmokeWorkspace.CheckPath(path);
                }
                bool cabin = result.GetValue(rocket);
                remedy = cabin ? "Verify the Proto sources with inspect-inputs --rocket." :
                    "Verify the selected Blueprints sources with inspect-inputs.";
                var inputs = await sources.ReadAsync(result, token, cabin).ConfigureAwait(false);
                remedy = "Verify the current Windows profile and Steam installation.";
                var account = (resolveProfile ?? WorkshopMediaProfile.Current)();
                bool live = result.GetValue(capture);
                var desktop = host ?? WorkshopRehearsalHost.Current();
                var plan = await WorkshopRehearsalPlan.InspectAsync(account, desktop,
                    inputs, selection, console.Output, message => remedy = message, token,
                    live ? (snapshot, display, saves, output) =>
                    {
                        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
                        return WorkshopRehearsalOperator.CaptureAsync(
                            snapshot, account, desktop, display, saves, output, console.Output,
                            () => sources.ReadAsync(result, token, cabin), message => remedy = message,
                            () => executing = true, result.GetValue(windowed1080p), token, result.GetValue(proofOfConcept),
                            result.GetValue(coldRoom), result.GetValue(haul), cabin, result.GetValue(construction), result.GetValue(film));
                    } : null).ConfigureAwait(false);
                if (!live) plan.Report(console.Output);
                return (int)PipelineExitCode.Success;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                console.Error.WriteLine(remedy);
                return !executing && (IsInputError(error) || error is System.Security.SecurityException)
                    ? (int)PipelineExitCode.InvalidInput : (int)PipelineExitCode.EnvironmentUnavailable;
            }
        });
        return command;

        Option<string> Add(string name, string description, bool required = true)
        {
            var option = new Option<string>(name) { Required = required, Description = description };
            command.Options.Add(option);
            return option;
        }
    }

    private static Command Reconcile(Func<WorkshopMediaProfile>? resolveProfile, WorkshopRehearsalHost? host)
    {
        var command = new Command("reconcile-blueprints", "Recover one registered rehearsal without launching ONI.");
        var consent = new Option<bool>("--shared-profile-workshop-media") { Required = true, Arity = ArgumentArity.Zero };
        var attempt = new Option<string>("--reconcile-attempt") { Required = true };
        var restored = new Option<string>("--restored-registry-sha256")
            { Description = "Verify an already restored mods.json against this SHA-256 and the original mod choices." };
        var counter = new Option<string>("--accept-current-next-unique-id")
            { Description = "Verify original 1080p rehearsal preferences with only this positive NextUniqueID value changed." };
        var settled = new Option<bool>("--confirm-no-pending-steam-launch-and-recorder-finished")
            { Required = true, Arity = ArgumentArity.Zero };
        var sessionChanges = new Option<bool>("--confirm-1080p-session-changes")
            { Arity = ArgumentArity.Zero, Description = "Confirm the exact display and session changes belong to this 1080p rehearsal and restore them." };
        var ended = new Option<bool>("--confirm-prior-logon-ended")
            { Arity = ArgumentArity.Zero, Description = "Recover under the same Windows account after signing out of the original session. Disconnecting is insufficient." };
        command.Options.Add(consent);
        command.Options.Add(attempt);
        command.Options.Add(restored);
        command.Options.Add(counter);
        command.Options.Add(settled);
        command.Options.Add(sessionChanges);
        command.Options.Add(ended);
        command.SetAction(result =>
        {
            var console = result.InvocationConfiguration;
            var id = result.GetValue(attempt);
            var sha = result.GetValue(restored);
            bool confirmed = result.GetValue(sessionChanges);
            int? accepted = null;
            if (result.GetValue(counter) is string value)
            {
                if (!confirmed || value.StartsWith('0') || !value.All(char.IsAsciiDigit) ||
                    !int.TryParse(value, out int number) || number <= 0)
                {
                    console.Error.WriteLine("Supply a positive integer for --accept-current-next-unique-id and pass --confirm-1080p-session-changes.");
                    return (int)PipelineExitCode.InvalidInput;
                }
                accepted = number;
            }
            if (sha != null && (sha.Length != 64 || !sha.All(char.IsAsciiHexDigit)))
            {
                console.Error.WriteLine("Supply 64 hexadecimal digits for --restored-registry-sha256.");
                return (int)PipelineExitCode.InvalidInput;
            }
            if (!OperatingSystem.IsWindows() || !result.GetValue(consent) || !result.GetValue(settled) ||
                !Guid.TryParseExact(id, "N", out var guid) || guid.ToString("N") != id)
            {
                console.Error.WriteLine("On Windows, use the exact registered attempt ID and pass both " +
                    "--shared-profile-workshop-media and --confirm-no-pending-steam-launch-and-recorder-finished.");
                return (int)PipelineExitCode.InvalidInput;
            }
            try
            {
                WorkshopRehearsalOperator.Resume((resolveProfile ?? WorkshopMediaProfile.Current)(),
                    host ?? WorkshopRehearsalHost.Current(), id, console.Output, sha, confirmed, accepted, result.GetValue(ended));
                return (int)PipelineExitCode.Success;
            }
            catch (Exception error)
            {
                console.Error.WriteLine(WorkshopRehearsalOperator.RecoveryFailure(id, error, preserveCounter: accepted != null,
                    confirmPriorLogonEnded: result.GetValue(ended)) +
                    (sha != null ? " --restored-registry-sha256 " + sha : "") +
                    (accepted != null ? " --accept-current-next-unique-id " + accepted : "") +
                    (confirmed ? " --confirm-1080p-session-changes" : ""));
                return (int)PipelineExitCode.EnvironmentUnavailable;
            }
        });
        return command;
    }

    private static bool IsInputError(Exception error) => RetailPlayerCommand.IsInputError(error) ||
        error is BadImageFormatException or InvalidOperationException or KeyNotFoundException or FormatException;

    /// <summary>Bind the same explicit source options for every rehearsal operation.</summary>
    internal sealed class InputOptions
    {
        private readonly RetailPlayerCommand.InputOptions inputs;
        private readonly Option<string> manifest = new("--release-fixture-manifest") { Required = true, Description = "Fixture policy pinned by the candidate." };
        private readonly Option<string> game = new("--game-directory") { Required = true };
        private readonly Option<string> companion = new("--companion-directory") { Required = true };
        private readonly Option<string> companionSha = new("--companion-sha256") { Required = true, Description = "Independent SHA-256 of OniPlayerTests.dll." };

        internal InputOptions(Command command)
        {
            inputs = new(command);
            command.Options.Add(manifest);
            command.Options.Add(game);
            command.Options.Add(companion);
            command.Options.Add(companionSha);
        }

        internal string ManifestPath(ParseResult result) => result.GetValue(manifest)!;

        internal IEnumerable<string> SourcePaths(ParseResult result)
        {
            var (candidate, fixture) = inputs.Paths(result);
            return [candidate, fixture, result.GetValue(game)!, result.GetValue(companion)!];
        }

        internal async Task<WorkshopMediaInputs> ReadAsync(ParseResult result, CancellationToken token, bool rocket = false)
        {
            var verified = await inputs.ReadAsync(result, token).ConfigureAwait(false);
            var candidate = RetailAcceptanceCandidate.From(verified.Candidate);
            var policy = await RetailFixtureManifest.ReadAsync(
                ManifestPath(result), candidate.FixtureManifestSha256, token).ConfigureAwait(false);
            var delivery = policy.Fixtures[rocket ? WorkshopMediaPermit.RocketFixtureId : WorkshopMediaPermit.FixtureId];
            if (verified.Fixture.Sha256 != delivery.Sha256 || verified.Fixture.ByteLength != delivery.Bytes)
                throw new InvalidDataException($"Select the {delivery.Id} save pinned by this candidate.");

            var player = SmokeWorkspace.PlayerPath(result.GetValue(game)!);
            var bundle = Path.GetFullPath(result.GetValue(companion)!);
            var sources = await SmokeWorkspace.ReadPlayerSourcesAsync(
                player, candidate.BuildReferenceSha256, bundle, result.GetValue(companionSha)!, token).ConfigureAwait(false);
            return new(verified, candidate, delivery, player, bundle, sources.DllSha256, sources.Inventory);
        }
    }
}
