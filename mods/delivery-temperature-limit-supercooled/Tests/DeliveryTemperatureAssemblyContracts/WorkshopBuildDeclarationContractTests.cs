using System.Text.Json;
using System.Text.RegularExpressions;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.DeliveryTemperatureAssemblyContracts;

public sealed class WorkshopBuildDeclarationContractTests
{
    private const string Current = "[b]Requires Oxygen Not Included build 766861 or later.[/b]\n";
    private const string Stale = "[b]Requires Oxygen Not Included build 764025 or later.[/b]\n";
    private const string PreviousListing = "[b]Requires the November Quality of Life update, build 764025 or later.[/b]\n";
    private const string History = "I checked this workaround on ONI build 764025 with Moono.\n";
    private const string HistoryAndDependency = "I tested on ONI build 764025 with an add-on that requires Moono 1.0 or later.\n";
    private static readonly Regex MinimumBuildDeclaration = new(
        @"^(?:\[b\])?Requires (?:Oxygen Not Included build|the November Quality of Life update, build) [0-9]+ or later\.(?:\[/b\])?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Test]
    [Arguments(Current, Current + History, 766861, "")]
    [Arguments(Current + HistoryAndDependency, Current + HistoryAndDependency, 766861, "")]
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

    [Test]
    [Arguments("about.bbcode")]
    [Arguments("./about.bbcode")]
    public async Task WorkshopInputs_RejectOnePhysicalSourceForBothRoles(string notes)
    {
        using var scratch = new PipelineTestTemporaryDirectory();
        File.WriteAllText(Path.Combine(scratch.Path, "about.bbcode"), Current);
        using var listing = JsonSerializer.SerializeToDocument(new Dictionary<string, string>
        {
            ["description"] = "about.bbcode",
            ["change-notes"] = notes
        });
        await Assert.That(() => FindInvalidDeclarations(scratch.Path, listing.RootElement, 766861))
            .ThrowsExactly<InvalidDataException>();
    }

    /// <summary>Report each authored input missing its sole exact declaration for the validated ONI floor.</summary>
    internal static string[] FindInvalidDeclarations(string modRoot, JsonElement listing, int minimumSupportedBuild)
    {
        string expected = FormattableString.Invariant($"[b]Requires Oxygen Not Included build {minimumSupportedBuild} or later.[/b]");
        var sources = new[] { "description", "change-notes" }.Select(key => listing.GetProperty(key).GetString()!).ToArray();
        var paths = sources.Select(source => PipelineProvenanceBoundAssemblyLocator.ResolveCheckoutFile(modRoot, source)).ToArray();
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (paths[0].Equals(paths[1], comparison))
            throw new InvalidDataException("The Workshop description and change notes must use different source files.");

        var invalid = new List<string>();
        for (int i = 0; i < paths.Length; i++)
        {
            // Count the two known requirement forms without interpreting historical prose.
            var declarations = File.ReadLines(paths[i]).Where(line => MinimumBuildDeclaration.IsMatch(line.Trim()));
            if (!declarations.SequenceEqual([expected]))
                invalid.Add(sources[i]);
        }
        return invalid.ToArray();
    }
}
