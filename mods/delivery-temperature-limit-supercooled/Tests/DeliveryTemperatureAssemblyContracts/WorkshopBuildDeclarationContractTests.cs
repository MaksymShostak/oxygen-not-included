using System.Text.Json;
using System.Text.RegularExpressions;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.DeliveryTemperatureAssemblyContracts;

public sealed class WorkshopBuildDeclarationContractTests
{
    private const string Current = "[b]Requires Oxygen Not Included build 766861 or later.[/b]\n";
    private const string Stale = "[b]Requires Oxygen Not Included build 764025 or later.[/b]\n";
    private const string PreviousDescription = "[b]Requires the November Quality of Life update, build 764025 or later.[/b] Automated checks exercise the released game's delivery and storage code.\n";
    private const string PreviousNotes = "[b]Before Updating:[/b] Requires the November Quality of Life update, build [b]764025[/b] or later. Update older game installations before installing this release.\n";
    private const string History = "I checked this workaround on ONI build 764025 with Moono.\n";
    private const string HistoryAndDependency = "I tested on ONI build 764025 with an add-on that requires Moono 1.0 or later.\n";
    private const string ListedStale = "[list]\n[*] [b]Requires Oxygen Not Included build 764025 or later.[/b]\n[/list]\n";
    private const string ListedCurrent = "[list]\n[*] [b]Requires Oxygen Not Included build 766861 or later.[/b]\n[/list]\n";
    private const string ConsecutiveItems = "[list][*] Restart ONI.[*] [b]Requires Oxygen Not Included build 764025 or later.[/b][/list]\n";
    private const string ParenthesizedStale = "[list][*] Update first. ([b]Requires Oxygen Not Included build 764025 or later.[/b])[/list]\n";
    private static readonly Regex PresentationTags = new(
        @"\[(?:(?<boundary>\*|/?(?:h[123]|list|quote|hr))|/?(?:b|i|u|strike|spoiler|url)|url=[^\]\r\n]*)\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MinimumBuildDeclaration = new(
        @"\bRequires (?:Oxygen Not Included build|the November Quality of Life update, build) [0-9]+ or later\.",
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
    [Arguments(Current + PreviousDescription, Current, 766861, "about.bbcode")]
    [Arguments(Current, Current + PreviousNotes, 766861, "update.bbcode")]
    [Arguments(PreviousDescription, PreviousNotes, 766861, "about.bbcode,update.bbcode")]
    [Arguments(Current, Current + ListedStale, 766861, "update.bbcode")]
    [Arguments(Current, ListedCurrent, 766861, "update.bbcode")]
    [Arguments(Current, Current + ConsecutiveItems, 766861, "update.bbcode")]
    [Arguments(Current, Current + "[hr][/hr]" + Stale, 766861, "update.bbcode")]
    [Arguments(Current, Current + "Compatibility: " + Stale, 766861, "update.bbcode")]
    [Arguments(Current, Current + ParenthesizedStale, 766861, "update.bbcode")]
    public async Task WorkshopInputs_RequireOneCurrentDeclarationPerFile(
        string description, string notes, int minimumSupportedBuild, string invalidFiles)
    {
        using var scratch = new PipelineTestTemporaryDirectory();
        using var listing = JsonDocument.Parse("""{"description":"about.bbcode","change-notes":"update.bbcode"}""");
        File.WriteAllText(Path.Combine(scratch.Path, "about.bbcode"), description);
        File.WriteAllText(Path.Combine(scratch.Path, "update.bbcode"), notes);
        // A synchronized README can repeat the stale description from 7acdf0a.
        if (description == PreviousDescription)
            File.WriteAllText(Path.Combine(scratch.Path, "README.md"), "**Requires the November Quality of Life update, build 764025 or later.**\n");

        var violations = FindInvalidDeclarations(scratch.Path, listing.RootElement, minimumSupportedBuild);
        await Assert.That(violations).IsEquivalentTo(
            invalidFiles.Split(',', StringSplitOptions.RemoveEmptyEntries), TUnit.Assertions.Enums.CollectionOrdering.Any);
    }

    [Test]
    [Arguments("about.bbcode")]
    [Arguments("./about.bbcode")]
    [Arguments("hard-linked.bbcode")]
    public async Task WorkshopInputs_RejectOnePhysicalSourceForBothRoles(string notes)
    {
        using var scratch = new PipelineTestTemporaryDirectory();
        string description = Path.Combine(scratch.Path, "about.bbcode");
        File.WriteAllText(description, Current);
        if (notes == "hard-linked.bbcode")
            CommittedWorkshopInventory.RunPython(scratch.Path,
                ["import os,sys; os.link(sys.argv[1], sys.argv[2])", description, Path.Combine(scratch.Path, notes)], null);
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
        var sameFile = CommittedWorkshopInventory.RunPython(modRoot,
            ["import json,os,sys; print(json.dumps(os.path.samefile(sys.argv[1], sys.argv[2])))", .. paths], null);
        if (JsonSerializer.Deserialize<bool>(sameFile))
            throw new InvalidDataException("The Workshop description and change notes must use different source files.");

        var invalid = new List<string>();
        for (int i = 0; i < paths.Length; i++)
        {
            var declarations = File.ReadLines(paths[i]).Where(HasBuildDeclaration);
            if (!declarations.SequenceEqual([expected]))
                invalid.Add(sources[i]);
        }
        return invalid.ToArray();
    }

    private static bool HasBuildDeclaration(string line)
    {
        // Formatting can wrap a claim. A new list item or section starts a new claim even on the same line.
        string text = PresentationTags.Replace(line, tag => tag.Groups["boundary"].Success ? " " : "");
        return MinimumBuildDeclaration.IsMatch(text);
    }
}
