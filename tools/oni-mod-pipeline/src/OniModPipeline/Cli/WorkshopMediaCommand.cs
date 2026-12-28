using System.CommandLine;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Cli;

/// <summary>Report source identities for a Blueprints rehearsal without starting a player or issuing QA evidence.</summary>
internal static class WorkshopMediaCommand
{
    internal static Command Create()
    {
        var command = new Command("capture-workshop-media", "Prepare Workshop media for Delivery Temperature Limit.");
        var inspect = new Command("inspect-inputs", "Check the Blueprints delivery sources without launching the player.");
        var inputs = new RetailPlayerCommand.InputOptions(inspect);
        var manifest = new Option<string>("--release-fixture-manifest") { Required = true, Description = "Fixture policy pinned by the candidate." };
        var game = new Option<string>("--game-directory") { Required = true };
        var companion = new Option<string>("--companion-directory") { Required = true };
        var companionSha = new Option<string>("--companion-sha256") { Required = true, Description = "Independent SHA-256 of OniPlayerTests.dll." };
        inspect.Options.Add(manifest);
        inspect.Options.Add(game);
        inspect.Options.Add(companion);
        inspect.Options.Add(companionSha);
        inspect.SetAction(async (result, token) =>
        {
            try
            {
                var verified = await inputs.ReadAsync(result, token).ConfigureAwait(false);
                var candidate = RetailAcceptanceCandidate.From(verified.Candidate);
                var policy = await RetailFixtureManifest.ReadAsync(
                    result.GetValue(manifest)!, candidate.FixtureManifestSha256, token).ConfigureAwait(false);
                // Other approved saves serve different scenarios and cannot establish the delivery scene.
                var delivery = policy.Fixtures["blueprints-delivery"];
                if (verified.Fixture.Sha256 != delivery.Sha256 || verified.Fixture.ByteLength != delivery.Bytes)
                    throw new InvalidDataException("Select the blueprints-delivery save pinned by this candidate.");

                var sources = await SmokeWorkspace.ReadPlayerSourcesAsync(
                    SmokeWorkspace.PlayerPath(result.GetValue(game)!), candidate.BuildReferenceSha256,
                    Path.GetFullPath(result.GetValue(companion)!), result.GetValue(companionSha)!, token).ConfigureAwait(false);
                result.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(new
                {
                    schemaVersion = 1,
                    kind = "workshop-media-inputs",
                    candidateDigest = candidate.ContentDigest,
                    fixtureId = delivery.Id,
                    fixtureSha256 = delivery.Sha256,
                    retailFixtureManifestSha256 = candidate.FixtureManifestSha256,
                    gameAssemblySha256 = candidate.BuildReferenceSha256,
                    companionSha256 = sources.DllSha256
                }));
                return (int)PipelineExitCode.Success;
            }
            catch (Exception error) when (RetailPlayerCommand.IsInputError(error) ||
                error is BadImageFormatException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                result.InvocationConfiguration.Error.WriteLine(error is BadImageFormatException
                    ? "Select a valid managed companion DLL." : error.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        command.Subcommands.Add(inspect);
        return command;
    }
}
