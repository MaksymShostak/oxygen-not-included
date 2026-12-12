using System.Text.Json;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.DeliveryTemperatureAssemblyContracts;

public sealed class WorkshopBuildDeclarationContractTests
{
    private const string Current = "[b]Requires Oxygen Not Included build 766861 or later.[/b]\n";
    private const string Stale = "[b]Requires Oxygen Not Included build 764025 or later.[/b]\n";
    private const string PreviousListing = "[b]Requires the November Quality of Life update, build 764025 or later.[/b]\n";
    private const string History = "I checked this workaround on ONI build 764025 with Moono.\n";

    [Test]
    [Arguments(Current, Current + History, 766861, "")]
    [Arguments(Stale, Stale, 764025, "")]
    [Arguments(Current, Current + History, 766862, "about.bbcode,update.bbcode")]
    [Arguments(Stale, Current, 766861, "about.bbcode")]
    [Arguments(Current, Stale, 766861, "update.bbcode")]
    [Arguments(History, Current, 766861, "about.bbcode")]
    [Arguments(Current, History, 766861, "update.bbcode")]
    [Arguments(Current + Current, Current, 766861, "about.bbcode")]
    [Arguments(Current, Current + Stale, 766861, "update.bbcode")]
    [Arguments(Current + PreviousListing, Current, 766861, "about.bbcode")]
    [Arguments(PreviousListing, Current, 766861, "about.bbcode")]
    public async Task WorkshopInputs_RequireOneCurrentDeclarationPerFile(
        string description, string notes, int minimumSupportedBuild, string invalidFiles)
    {
        using var scratch = new PipelineTestTemporaryDirectory();
        using var listing = JsonDocument.Parse("""{"description":"about.bbcode","change-notes":"update.bbcode"}""");
        File.WriteAllText(Path.Combine(scratch.Path, "about.bbcode"), description);
        File.WriteAllText(Path.Combine(scratch.Path, "update.bbcode"), notes);
        // A synchronized README can repeat the stale description from 7acdf0a.
        if (description == PreviousListing)
            File.WriteAllText(Path.Combine(scratch.Path, "README.md"), "**Requires the November Quality of Life update, build 764025 or later.**\n");

        var violations = FindInvalidDeclarations(scratch.Path, listing.RootElement, minimumSupportedBuild);
        await Assert.That(violations).IsEquivalentTo(
            invalidFiles.Split(',', StringSplitOptions.RemoveEmptyEntries), TUnit.Assertions.Enums.CollectionOrdering.Any);
    }

    /// <summary>Report each authored input missing its sole exact declaration for the validated ONI floor.</summary>
    internal static string[] FindInvalidDeclarations(string modRoot, JsonElement listing, int minimumSupportedBuild)
    {
        string expected = FormattableString.Invariant($"[b]Requires Oxygen Not Included build {minimumSupportedBuild} or later.[/b]");
        var invalid = new List<string>();
        foreach (string key in new[] { "description", "change-notes" })
        {
            string source = listing.GetProperty(key).GetString()!;
            // Count requirement lines, including the old update-specific wording, but leave playtest history alone.
            var declarations = File.ReadLines(Path.Combine(modRoot, source))
                .Where(line => line.Contains("Requires Oxygen Not Included build ", StringComparison.OrdinalIgnoreCase) ||
                    (line.Contains("Requires ", StringComparison.OrdinalIgnoreCase) &&
                     line.Contains("build ", StringComparison.OrdinalIgnoreCase) &&
                     line.Contains(" or later", StringComparison.OrdinalIgnoreCase)));
            if (!declarations.SequenceEqual([expected]))
                invalid.Add(source);
        }
        return invalid.ToArray();
    }
}
