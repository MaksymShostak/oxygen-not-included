using System.CommandLine;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Cli;

/// <summary>Opt-in commands for qualification in a licensed retail player.</summary>
internal static class RetailPlayerCommand
{
    internal static Command Create()
    {
        var command = new Command("test-in-game", "Qualify a specific mod candidate in the retail player.");
        var inspect = new Command("inspect-inputs", "Verify the candidate inventory and QA save without starting the game.");
        var inputs = new InputOptions(inspect);
        inspect.SetAction(async (result, token) =>
        {
            try
            {
                var verified = await inputs.ReadAsync(result, token).ConfigureAwait(false);
                var layout = verified.Candidate.Layout;
                result.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(new
                {
                    schemaVersion = 1,
                    staticId = layout.StaticId,
                    version = layout.Version,
                    candidateRunId = layout.RunId,
                    candidateDigest = verified.Candidate.ContentDigest,
                    fixtureSha256 = verified.Fixture.Sha256,
                    fixtureBytes = verified.Fixture.ByteLength
                }));
                return (int)PipelineExitCode.Success;
            }
            catch (Exception error) when (IsInputError(error))
            {
                result.InvocationConfiguration.Error.WriteLine(error.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        command.Subcommands.Add(inspect);
        return command;
    }

    private static bool IsInputError(Exception error) => error is IOException or InvalidDataException
        or ArgumentException or UnauthorizedAccessException or NotSupportedException or JsonException;

    private sealed class InputOptions
    {
        private readonly Option<string> candidate = new("--candidate") { Required = true, Description = "Exact release candidate directory." };
        private readonly Option<string> candidateDigest = new("--candidate-digest") { Required = true, Description = "Expected release-content SHA-256." };
        private readonly Option<string> fixture = new("--fixture") { Required = true, Description = "Named disposable QA colony save." };
        private readonly Option<string> fixtureHash = new("--fixture-sha256") { Required = true, Description = "SHA-256 from the fixture's producer." };

        internal InputOptions(Command command)
        {
            command.Options.Add(candidate);
            command.Options.Add(candidateDigest);
            command.Options.Add(fixture);
            command.Options.Add(fixtureHash);
        }

        internal Task<RetailPlayerInputs> ReadAsync(ParseResult result, CancellationToken token) =>
            RetailPlayerInputs.ReadAsync(result.GetValue(candidate)!, result.GetValue(candidateDigest)!,
                result.GetValue(fixture)!, result.GetValue(fixtureHash)!, token);
    }
}
