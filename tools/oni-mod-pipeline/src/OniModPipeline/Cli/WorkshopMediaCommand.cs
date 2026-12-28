using System.CommandLine;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Cli;

/// <summary>Inspect a Blueprints rehearsal without starting a player or issuing QA evidence.</summary>
internal static class WorkshopMediaCommand
{
    internal static Command Create(Func<WorkshopMediaProfile>? resolveProfile = null)
    {
        var command = new Command("capture-workshop-media", "Prepare Workshop media for Delivery Temperature Limit.");
        var inspect = new Command("inspect-inputs", "Check the Blueprints delivery sources without launching the player.");
        var inputs = new InputOptions(inspect);
        inspect.SetAction(async (result, token) =>
        {
            try
            {
                var verified = await inputs.ReadAsync(result, token).ConfigureAwait(false);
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

        internal async Task<WorkshopMediaInputs> ReadAsync(ParseResult result, CancellationToken token)
        {
            var verified = await inputs.ReadAsync(result, token).ConfigureAwait(false);
            var candidate = RetailAcceptanceCandidate.From(verified.Candidate);
            var policy = await RetailFixtureManifest.ReadAsync(
                result.GetValue(manifest)!, candidate.FixtureManifestSha256, token).ConfigureAwait(false);
            // Other approved saves serve different scenarios and cannot establish the delivery scene.
            var delivery = policy.Fixtures["blueprints-delivery"];
            if (verified.Fixture.Sha256 != delivery.Sha256 || verified.Fixture.ByteLength != delivery.Bytes)
                throw new InvalidDataException("Select the blueprints-delivery save pinned by this candidate.");

            var player = SmokeWorkspace.PlayerPath(result.GetValue(game)!);
            var bundle = Path.GetFullPath(result.GetValue(companion)!);
            var sources = await SmokeWorkspace.ReadPlayerSourcesAsync(
                player, candidate.BuildReferenceSha256, bundle, result.GetValue(companionSha)!, token).ConfigureAwait(false);
            return new(verified, candidate, delivery, player, bundle, sources.DllSha256, sources.Inventory);
        }
    }
}
