using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Retain private report files and raw handoffs locally; verify their IDs, limits, consent and URL semantics independently.</summary>
internal static class SupportDialogEvidence
{
    internal const string Scenario = "live-support-report";
    internal const int CurrentEvaluationVersion = 2;
    private const int MaximumReport = 12 * 1024 * 1024;
    private static readonly string[] OriginalStages = ["standard", "available", "missing", "shortened", "failed"];
    private static readonly string[] Stages = ["standard", "available", "missing", "shortened", "capped", "failed"];
    internal sealed record Results(SmokeVerdict Local, SmokeVerdict Extended, SmokeVerdict Handoff,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SmokeVerdict? RuntimeBuild = null)
    {
        internal SmokeVerdict Combined
        {
            get
            {
                SmokeVerdict[] checks = RuntimeBuild == null ? [Local, Extended, Handoff] : [RuntimeBuild, Local, Extended, Handoff];
                return checks.FirstOrDefault(v => v.Status == "failed") ?? checks.FirstOrDefault(v => v.Status != "passed") ??
                    new("passed", "The live Options dialog created the expected private reports and handed off only a fresh verified summary.");
            }
        }
    }
    internal sealed record FileFacts(string Stage, string Id, string Kind, long Bytes, string Sha256, string LogState, bool Truncated,
        bool Marker, bool Redacted, long OriginalLogBytes, int IncludedLogBytes, bool SummaryMatches, bool UrlMatches, int UrlCharacters,
        int? ReportBuild = null, int? SummaryBuild = null, bool? IssueSummaryWasShortened = null);

    internal static FileFacts[] Inspect(string directory, string attempt, JsonElement observations)
    {
        if (!observations.TryGetProperty("cases", out var rows)) return [];
        var reports = new List<FileFacts>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            string stage = row.GetProperty("stage").GetString() ?? "";
            if (!Stages.Contains(stage) || !seen.Add(stage)) throw new InvalidDataException("Unknown or duplicate private report case.");
            string folder = Path.Combine(directory, "support-qa", stage);
            SmokeWorkspace.CheckPath(folder);
            if (!row.TryGetProperty("file", out var filename))
            {
                if (stage == "failed" && row.TryGetProperty("endFrame", out _) && (!File.Exists(folder) || new FileInfo(folder).Length != 0))
                    throw new InvalidDataException("The private failed-write control does not match the observed writer failure.");
                continue;
            }
            string name = filename.GetString() ?? "";
            if (stage == "failed" || name.Length > 90 || !name.StartsWith("temperature-limit-support-", StringComparison.Ordinal) ||
                !name.EndsWith(".json", StringComparison.Ordinal) || name.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '.')))
                throw new InvalidDataException("Invalid private report name.");
            string reportDirectory = Path.Combine(folder, "DeliveryTemperatureLimit", "support-reports");
            string path = Path.Combine(reportDirectory, name);
            SmokeWorkspace.CheckPath(path);
            if (!Directory.EnumerateFileSystemEntries(reportDirectory).Take(2).SequenceEqual(new[] { path }, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("A single private action must publish exactly one new report file.");
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (source.Length is <= 0 or >= MaximumReport) throw new InvalidDataException("The private report reached the product file limit.");
            string hash = Convert.ToHexStringLower(SHA256.HashData(source));
            if (hash != SmokeEvidence.Text(row, "fileSha256")) throw new InvalidDataException("Private report bytes changed after the visible result.");
            source.Position = 0; using var doc = JsonDocument.Parse(source);
            var report = doc.RootElement; string id = report.GetProperty("reportId").GetString() ?? "";
            if (report.GetProperty("schemaVersion").GetInt32() != 2 || !Guid.TryParse(id, out var guid) || guid == Guid.Empty ||
                !name.EndsWith("-" + guid.ToString("N")[..8] + ".json", StringComparison.Ordinal))
                throw new InvalidDataException("The native report and its filename have inconsistent identities.");
            string receipt = Path.Combine(folder, "handoff.json"); SmokeWorkspace.CheckPath(receipt);
            using var raw = new FileStream(receipt, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (raw.Length is <= 0 or > 65536) throw new InvalidDataException("Invalid private handoff receipt length.");
            using var intent = JsonDocument.Parse(raw); string summary = intent.RootElement.GetProperty("summary").GetString() ?? "";
            string? url = SmokeEvidence.Text(intent.RootElement, "url");
            string logState = "not-included"; bool truncated = false, marker = false, redacted = false; long originalBytes = 0; int included = 0;
            bool hasLog = report.TryGetProperty("playerLog", out var log);
            if (hasLog == (stage == "standard") || (hasLog && log.ValueKind != JsonValueKind.Object))
                throw new InvalidDataException("The private JSON log field contradicts the selected consent or file shape.");
            if (hasLog)
            {
                logState = SmokeEvidence.Text(log, "state") ?? ""; truncated = log.GetProperty("truncated").GetBoolean();
                originalBytes = log.GetProperty("originalByteCount").GetInt64(); included = log.GetProperty("includedRawByteCount").GetInt32();
                string content = SmokeEvidence.Text(log, "content") ?? "";
                if (stage == "missing" && (log.TryGetProperty("content", out _) || truncated || originalBytes != 0 || included != 0 ||
                    log.GetProperty("redactedPlaceholders").GetArrayLength() != 0))
                    throw new InvalidDataException("An unavailable synthetic log includes unexpected content or byte counts.");
                marker = content.Contains("oni-qa-" + attempt + "-" + stage, StringComparison.Ordinal);
                redacted = content.Contains("<USER_PROFILE>", StringComparison.Ordinal) && !content.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase) &&
                    log.GetProperty("redactedPlaceholders").EnumerateArray().Any(v => v.GetString() == "<USER_PROFILE>");
            }
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            bool summaryMatches = summary == SmokeEvidence.Text(intent.RootElement, "writerSummary") &&
                summary.Contains("- Report ID: `" + id + "`", StringComparison.Ordinal) &&
                summary.Contains("- Local report file: `" + name + "`", StringComparison.Ordinal) &&
                !summary.Contains("oni-qa-" + attempt, StringComparison.Ordinal) && !summary.Contains("<USER_PROFILE>", StringComparison.Ordinal) &&
                (profile.Length == 0 || !summary.Contains(profile, StringComparison.OrdinalIgnoreCase));
            bool? shortened = report.TryGetProperty("generation", out var generation) && generation.ValueKind == JsonValueKind.Object &&
                generation.TryGetProperty("issueSummaryWasShortened", out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? flag.GetBoolean() : null;
            bool urlMatches = url == null ? !row.GetProperty("requestedLink").GetBoolean() :
                ValidUrl(url, summary, id) && shortened == (Uri.UnescapeDataString(url[IssuePrefix.Length..]) != summary);
            if (stage == "capped" && url != null)
                urlMatches &= IssuePrefix.Length + summary.Length <= 1800 && IssuePrefix.Length + Uri.EscapeDataString(summary).Length > 1800;
            int? reportBuild = report.TryGetProperty("game", out var game) && game.ValueKind == JsonValueKind.Object &&
                game.TryGetProperty("build", out var build) && build.ValueKind == JsonValueKind.Object &&
                SmokeEvidence.Text(build, "state") == "available" ? ParseBuild(SmokeEvidence.Text(build, "value")) : null;
            reports.Add(new(stage, id, SmokeEvidence.Text(report, "reportKind") ?? "", source.Length, hash, logState, truncated, marker, redacted, originalBytes, included,
                summaryMatches, urlMatches, url?.Length ?? 0, reportBuild, SummaryBuild(summary), shortened));
        }
        return reports.ToArray();
    }

    private static int? ParseBuild(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int build) && build > 0 &&
        value == build.ToString(CultureInfo.InvariantCulture) ? build : null;

    private static int? SummaryBuild(string summary)
    {
        const string prefix = "- ONI build / branch: `";
        string[] fields = summary.Split('\n').Where(line => line.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (fields.Length != 1) return null;
        int end = fields[0].IndexOf("` / `", prefix.Length, StringComparison.Ordinal);
        return end < 0 ? null : ParseBuild(fields[0][prefix.Length..end]);
    }

    private const string IssuePrefix = "https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-bug.yml&diagnostics=";

    internal static bool ValidUrl(string url, string summary, string id)
    {
        const string shortened = "… [summary shortened; full details are in the local report file]";
        if (url.Length > 1800 || !url.StartsWith(IssuePrefix, StringComparison.Ordinal) || url[IssuePrefix.Length..].IndexOfAny(['&','#']) >= 0) return false;
        string decoded = Uri.UnescapeDataString(url[IssuePrefix.Length..]);
        if (!decoded.Contains(id, StringComparison.Ordinal) || url != IssuePrefix + Uri.EscapeDataString(decoded)) return false;
        if (decoded == summary) return true;
        if (!decoded.EndsWith(shortened, StringComparison.Ordinal) || IssuePrefix.Length + Uri.EscapeDataString(summary).Length <= 1800) return false;
        string kept = decoded[..^shortened.Length];
        return kept.Length > 0 && kept.Length < summary.Length && summary.StartsWith(kept, StringComparison.Ordinal) &&
            Rune.TryGetRuneAt(summary, kept.Length, out var next) && url.Length + Uri.EscapeDataString(next.ToString()).Length > 1800;
    }

    internal static SmokeVerdict AssessRuntimeBuild(IReadOnlyList<FileFacts> reports, int runtimeBuild)
    {
        if (reports.Count == 0) return new("inconclusive", "No published support file has a measured build.");
        if (reports.Any(file => file.ReportBuild != runtimeBuild || file.SummaryBuild != runtimeBuild))
            return new("failed", "A saved report or its rendered summary omits or disagrees with the authenticated player build.");
        return new("passed", "The saved reports and rendered summaries identify the authenticated player build.");
    }

    internal static Results Reassess(JsonElement record, string? privateAttemptDirectory)
    {
        int version = record.TryGetProperty("supportEvaluationVersion", out var recordedVersion) ? recordedVersion.GetInt32() : 1;
        int runtimeBuild = record.GetProperty("gameBuild").GetInt32();
        var observations = record.GetProperty("supportReport");
        FileFacts[] files;
        if (privateAttemptDirectory == null)
        {
            files = record.GetProperty("supportFiles").Deserialize<FileFacts[]>(RetailPlayerJson.Options)
                ?? throw new InvalidDataException("Missing support file inventory.");
        }
        else
        {
            string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(privateAttemptDirectory));
            string? attempt = SmokeEvidence.Text(record, "attemptId");
            if (!Guid.TryParseExact(attempt, "N", out _) || Path.GetFileName(directory) != attempt)
                throw new InvalidDataException("Private support files must belong to this exact player attempt.");
            files = Inspect(directory, attempt, observations);
        }

        var observed = Evaluate(observations, files, runtimeBuild, version);
        if (version == CurrentEvaluationVersion) return observed;
        bool observedMismatch = files.Any(f => (f.ReportBuild.HasValue && f.ReportBuild != runtimeBuild) ||
            (f.SummaryBuild.HasValue && f.SummaryBuild != runtimeBuild));
        bool missing = files.Length == 0 || files.Any(f => f.ReportBuild == null || f.SummaryBuild == null);
        var build = privateAttemptDirectory == null && missing && !observedMismatch
            ? new SmokeVerdict("inconclusive", "This historical run did not retain complete report and summary build measurements.")
            : AssessRuntimeBuild(files, runtimeBuild);
        var handoff = observed.Handoff.Status == "passed"
            ? new SmokeVerdict("inconclusive", "The historical handoff passed its original controls. Separate capped and uncapped handoffs were not measured.")
            : observed.Handoff;
        return observed with { RuntimeBuild = build, Handoff = handoff };
    }

    internal static Results Evaluate(JsonElement observations, IReadOnlyList<FileFacts> reports) =>
        Evaluate(observations, reports, 0, 1);

    internal static Results Evaluate(JsonElement observations, IReadOnlyList<FileFacts> reports, int runtimeBuild, int version)
    {
        string[] stages = version switch { 1 => OriginalStages, CurrentEvaluationVersion => Stages, _ => throw new InvalidDataException("Unknown support evidence version.") };
        if (version == CurrentEvaluationVersion && runtimeBuild <= 0) throw new InvalidDataException("Missing authenticated player build.");
        SmokeVerdict? build = version == 1 ? null : AssessRuntimeBuild(reports, runtimeBuild);
        SmokeVerdict Missing() => new("inconclusive", "The live support case was incomplete. " + SmokeEvidence.Text(observations, "issue"));
        var local = Missing(); var extended = Missing(); var handoff = Missing();
        if (!observations.TryGetProperty("cases", out var raw)) return new(local, extended, handoff, build);
        var rows = raw.EnumerateArray().ToArray(); bool full = rows.Length == stages.Length && observations.TryGetProperty("complete", out var c) && c.GetBoolean();
        if (rows.Length > stages.Length || reports.Any(f => !stages.Contains(f.Stage) || f.Stage == "failed") ||
            reports.Select(r => r.Stage).Distinct().Count() != reports.Count || reports.Select(r => r.Id).Distinct().Count() != reports.Count ||
            (observations.TryGetProperty("defaultInclude", out var include) ? include.GetBoolean() : rows.Length > 0))
            return new(new("failed", "Default consent or report identities contradict the fixture."), extended, handoff, build);
        bool handoffReady = observations.TryGetProperty("handoffVerified", out var verified) && verified.GetBoolean();
        var passed = new HashSet<string>();
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i]; string stage = stages[i]; var file = reports.SingleOrDefault(r => r.Stage == stage);
            if (!row.TryGetProperty("endFrame", out var end)) break;
            bool link = handoffReady && (stage is "available" or "capped" or "failed");
            int expectedCallbacks = link && stage != "failed" ? 1 : 0;
            bool ok = SmokeEvidence.Text(row, "stage") == stage && end.GetInt32() > row.GetProperty("startFrame").GetInt32() &&
                row.GetProperty("include").GetBoolean() == (stage != "standard") && row.GetProperty("requestedLink").GetBoolean() == link &&
                row.GetProperty("logOpens").GetInt32() == (stage == "standard" ? 0 : 1) && row.GetProperty("writerCalls").GetInt32() == 1 &&
                row.GetProperty("handoffRequests").GetInt32() == expectedCallbacks &&
                row.GetProperty("browserCallbacks").GetInt32() == expectedCallbacks && row.GetProperty("captureVerified").GetBoolean() &&
                row.GetProperty("statusActive").GetBoolean() && row.GetProperty("statusMatches").GetBoolean() && row.GetProperty("priorReportRetained").GetBoolean() == (stage == "failed");
            if (stage != "failed") ok &= file != null && Guid.TryParse(file.Id, out var reportId) && reportId != Guid.Empty &&
                file.Sha256.Length == 64 && file.Sha256.All(char.IsAsciiHexDigit) && file.Sha256 == SmokeEvidence.Text(row, "fileSha256") &&
                file.SummaryMatches && file.UrlMatches && file.Bytes is > 0 and < MaximumReport &&
                (version == 1 || file.IssueSummaryWasShortened == (link && stage == "capped")) &&
                (link ? file.UrlCharacters is > 0 and <= 1800 : file.UrlCharacters == 0) && row.GetProperty("detailsActive").GetBoolean() && row.GetProperty("detailsMatch").GetBoolean() &&
                file.Kind == (stage == "standard" ? "standard" : "extended-player-log") &&
                (stage is "standard" or "missing" ? file.LogState == (stage == "standard" ? "not-included" : "unavailable") &&
                    file.IncludedLogBytes == 0 && file.OriginalLogBytes == 0 && !file.Truncated && !file.Marker && !file.Redacted :
                    file.LogState == "available" && file.Marker && file.Redacted && file.Truncated == (stage == "shortened") &&
                    file.IncludedLogBytes is > 0 and <= 6 * 1024 * 1024 && (file.OriginalLogBytes > file.IncludedLogBytes) == (stage == "shortened"));
            else ok &= file == null && !row.TryGetProperty("file", out _) && !row.TryGetProperty("fileSha256", out _);
            if (!ok)
            {
                var failure = new SmokeVerdict("failed", "The private file, status, consent, log-opener or handoff evidence differs in case " + stage + ".");
                if (stage == "standard") local = failure;
                else if (stage is "failed" or "capped") handoff = failure;
                else extended = failure;
                continue;
            }
            passed.Add(stage);
            if (stage == "standard") local = new("passed", "Default local creation published a fresh report with zero product log opens and zero browser callbacks.");
        }
        if (passed.IsSupersetOf(new[] { "available", "missing", "shortened" })) extended = new("passed", "Opt-in synthetic content, missing log and bounded shortening matched the actual files and visible status.");
        if (full && handoffReady && passed.Contains("available") && passed.Contains("failed") && (version == 1 || passed.Contains("capped")))
            handoff = new("passed", version == 1 ? "The captured fixed-form handoff matched the fresh summary, and failed creation did not reuse it." :
                "The full and capped fixed-form handoffs matched the saved reports, and failed creation did not reuse them.");
        if (!handoffReady && handoff.Status != "failed" && observations.TryGetProperty("handoffIssue", out _)) handoff = new("unavailable", "The final browser boundary could not be verified for this player.");
        return new(local, extended, handoff, build);
    }
}
