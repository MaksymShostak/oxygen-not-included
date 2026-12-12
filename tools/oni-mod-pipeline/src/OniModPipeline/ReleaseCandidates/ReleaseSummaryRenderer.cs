using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.ModTest;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.WorkshopListing;
using System.Globalization;
using System.Text;

namespace MaksymShostak.OniModPipeline.ReleaseCandidates;

/// <summary>Both documents use the candidate state and current run's layout for every handoff path.</summary>
internal sealed record ReleaseDocumentContext(
    OniMetadata Metadata,
    CandidateLayout Layout,
    ReleaseContentManifest ContentManifest,
    BuildProvenance Provenance,
    WorkshopListingAssembly Listing,
    IReadOnlyList<AutomatedTestResult> AutomatedTests,
    ReleaseCandidateState State,
    IReadOnlyList<string> Warnings,
    AcceptanceTestPlan? AcceptancePlan = null,
    AcceptanceTestResults? AcceptanceResults = null,
    IReadOnlyDictionary<string, bool>? AutomatedTestRequirements = null)
{
    private bool Ready => State == ReleaseCandidateState.ReadyForUpload;

    internal string PathGuidance => Ready
        ? $"Candidate: `{Layout.CandidateDirectory}`. Use these paths only after successful verification here. Verify again after any move."
        : $"Paths are relative to the run directory `{Layout.RunId}`. Publication remains blocked until candidate state is ready-for-upload.";

    internal string ContentDirectory => DisplayPath(Layout.WorkshopContentDirectory);
    internal string ListingDirectory => DisplayPath(Layout.WorkshopListingDirectory);
    internal string DescriptionPath => DisplayPath(Layout.DescriptionPath);
    internal string ChangeNotesPath => DisplayPath(Layout.ChangeNotesPath);
    internal string SummaryPath => DisplayPath(Layout.ReleaseSummaryPath);

    // Preparation supplies staged files. Only their filenames survive promotion to these layout directories.
    internal string PreviewPath => DisplayPath(Path.Combine(Layout.WorkshopListingDirectory, Path.GetFileName(Listing.PreviewPath)));

    internal string TestReportPath(AutomatedTestResult test) =>
        DisplayPath(Path.Combine(Layout.AutomatedTestResultsDirectory, Path.GetFileName(test.TrxPath)));

    private string DisplayPath(string finalPath) => Ready ? finalPath : Layout.GetPortablePath(finalPath);
}

internal static class ReleaseSummaryRenderer
{
    internal static string Render(ReleaseDocumentContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var builder = new StringBuilder();
        builder.AppendLine("# ONI Mod Pipeline release summary");
        builder.AppendLine();
        builder.AppendLine($"- Candidate state: `{context.State.ToCanonicalName()}`");
        builder.AppendLine($"- Static ID: `{context.Metadata.StaticId}`");
        builder.AppendLine($"- Title: {context.Metadata.Title}");
        builder.AppendLine($"- Version: `{context.Metadata.Version}`");
        builder.AppendLine($"- Repository commit: `{context.Provenance.RepositoryCommit}`");
        builder.AppendLine($"- Release-content digest: `{context.ContentManifest.ContentDigest}`");
        builder.AppendLine($"- {context.PathGuidance}");
        builder.AppendLine(
            $"- Prepared at (UTC): `{context.Provenance.PreparedAtUtc.ToString("O", CultureInfo.InvariantCulture)}`");
        builder.AppendLine($"- Build status: `{(context.Provenance.SourceBytesUnchanged ? "passed" : "failed")}`");
        builder.AppendLine($"- Build configuration: `{context.Provenance.Configuration}`");
        builder.AppendLine($"- Target framework: `{context.Provenance.TargetFramework}`");
        builder.AppendLine($"- .NET SDK: `{context.Provenance.DotnetSdkVersion}`");
        builder.AppendLine(
            $"- ONI game build metadata: `{context.Provenance.GameBuildMetadata ?? "unavailable"}`");
        builder.AppendLine();
        builder.AppendLine("## Automated tests");
        builder.AppendLine();
        if (context.AutomatedTests.Count == 0)
        {
            builder.AppendLine("No automated test projects were declared.");
        }
        else
        {
            builder.AppendLine("| Automated test | Required | Result | TRX |");
            builder.AppendLine("| --- | --- | --- | --- |");
            foreach (var test in context.AutomatedTests)
            {
                var required = context.AutomatedTestRequirements is null ||
                    !context.AutomatedTestRequirements.TryGetValue(
                        test.TestProjectId,
                        out var configuredRequired) ||
                    configuredRequired;
                builder.AppendLine(
                    $"| {EscapeTable(test.TestProjectId)} | {(required ? "yes" : "no")} | " +
                    $"{(test.Passed ? "passed" : "failed")} | " +
                    $"`{context.TestReportPath(test)}` |");
            }
        }

        builder.AppendLine();
        bool hasRetailChecks = context.AcceptancePlan?.UsesRetailEvidence == true;
        builder.AppendLine(hasRetailChecks ? "## Release acceptance" : "## Human acceptance");
        builder.AppendLine();
        if (context.AcceptancePlan is null || context.AcceptanceResults is null)
        {
            builder.AppendLine(
                $"- Acceptance checks declared: `{context.Provenance.AcceptanceCheckCount}`");
            if (hasRetailChecks && context.AcceptancePlan is { } plan)
            {
                var human = plan.Checks.Where(check => check.EvidenceSource == AcceptanceEvidenceSource.Human).ToArray();
                builder.AppendLine($"- Retail gameplay checks: `{plan.Checks.Count - human.Length}`");
                if (human.Length != 0)
                    builder.AppendLine($"- Human observations: `{human.Length}` ({string.Join(", ", human.Select(check => EscapeTable(check.Title)))})");
            }
            builder.AppendLine("- Result: `not recorded`");
            builder.AppendLine("- Candidate remains `awaiting-acceptance` until exact installed bytes pass the immutable acceptance plan and verification.");
        }
        else
        {
            if (context.AcceptancePlan.IsRetailOnly)
                builder.AppendLine("- ONI Mod Pipeline recorded the verified retail-player evidence.");
            else
                builder.AppendLine(hasRetailChecks ? $"- Human observer: {context.AcceptanceResults.Tester}" : $"- Tester: {context.AcceptanceResults.Tester}");
            builder.AppendLine(
                $"- Recorded at (UTC): `{context.AcceptanceResults.RecordedAtUtc.ToString("O", CultureInfo.InvariantCulture)}`");
            builder.AppendLine();
            if (context.AcceptanceResults.RetailEvidence is { } proof)
            {
                foreach (var run in proof.Runs)
                    if (run.ShutdownFault is { } fault)
                        builder.AppendLine($"- {run.Role} passed gameplay. The player failed on exit with 0xC0000005. Windows event {fault.EventRecordId} matched the approved Unity shutdown exception ({UnityShutdownFault.Issue}).");
                if (proof.Runs.Any(r => r.ShutdownFault != null)) builder.AppendLine();
            }
            builder.AppendLine(hasRetailChecks ? "| Acceptance check | Required | Source | Outcome | Note |" : "| Acceptance check | Required | Outcome | Note |");
            builder.AppendLine(hasRetailChecks ? "| --- | --- | --- | --- | --- |" : "| --- | --- | --- | --- |");
            foreach (var result in context.AcceptanceResults.Checks)
            {
                var planCheck = context.AcceptancePlan.Checks.Single(check =>
                    string.Equals(check.Id, result.Id, StringComparison.Ordinal));
                builder.AppendLine(
                    $"| {EscapeTable(result.Title)} | " +
                    $"{(planCheck.Required ? "yes" : "no")} | " +
                    (hasRetailChecks ? (planCheck.EvidenceSource == AcceptanceEvidenceSource.RetailPlayer ? "Retail player | " : "Human | ") : string.Empty) +
                    $"{(result.Outcome == AcceptanceOutcome.Passed ? "passed" : "failed")} | " +
                    $"{EscapeTable(result.Note ?? string.Empty)} |");
            }
        }
        builder.AppendLine();
        builder.AppendLine("## ONI Uploader handoff");
        builder.AppendLine();
        builder.AppendLine($"- Update Data directory: `{context.ContentDirectory}`");
        builder.AppendLine($"- Listing directory: `{context.ListingDirectory}`");
        builder.AppendLine($"- Description: `{context.DescriptionPath}`");
        builder.AppendLine($"- Change notes: `{context.ChangeNotesPath}`");
        builder.AppendLine($"- Preview: `{context.PreviewPath}`");
        builder.AppendLine(
            $"- Preview format and size: `{context.Listing.Preview.Format}`, `{context.Listing.Preview.ByteLength.ToString(CultureInfo.InvariantCulture)} bytes`");
        builder.AppendLine(
            $"- Mod types / tags: {RenderSelection(context.Listing.ModTypeLabels)}");
        builder.AppendLine(
            $"- DLC compatibility: {RenderSelection(context.Listing.DlcLabels)}");

        if (context.Warnings.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("## Warnings");
            builder.AppendLine();
            foreach (var warning in context.Warnings)
            {
                builder.AppendLine($"- {warning}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("Steam publication has not occurred. Publication is an external authenticated human action.");
        return builder.ToString();
    }

    private static string RenderSelection(IReadOnlyList<string> values) =>
        values.Count == 0
            ? "`none`"
            : string.Join(", ", values.Select(value => $"`{value}`"));

    private static string EscapeTable(string value) =>
        value.Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
}
