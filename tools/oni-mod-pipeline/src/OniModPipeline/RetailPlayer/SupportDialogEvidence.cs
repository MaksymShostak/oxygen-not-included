using System.Security.Cryptography;

using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Retain private report files and raw handoffs locally; verify their IDs, limits, consent and URL semantics independently.</summary>
internal static class SupportDialogEvidence
{
    internal const string Scenario = "live-support-report";
    private const int MaximumReport = 12 * 1024 * 1024;
    private static readonly string[] Stages = ["standard", "available", "missing", "shortened", "failed"];
    internal sealed record Results(SmokeVerdict Local, SmokeVerdict Extended, SmokeVerdict Handoff)
    {
        internal SmokeVerdict Combined => new[] { Local, Extended, Handoff }.FirstOrDefault(v => v.Status == "failed") ??
            new[] { Local, Extended, Handoff }.FirstOrDefault(v => v.Status != "passed") ??
            new("passed", "The live Options dialog created the expected private reports and handed off only a fresh verified summary.");
    }
    internal sealed record FileFacts(string Stage, string Id, string Kind, long Bytes, string Sha256, string LogState, bool Truncated,
        bool Marker, bool Redacted, long OriginalLogBytes, int IncludedLogBytes, bool SummaryMatches, bool UrlMatches, int UrlCharacters);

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
            reports.Add(new(stage, id, SmokeEvidence.Text(report, "reportKind") ?? "", source.Length, hash, logState, truncated, marker, redacted, originalBytes, included,
                summaryMatches, url == null ? !row.GetProperty("requestedLink").GetBoolean() :
                    ValidUrl(url, summary, id) && report.GetProperty("generation").GetProperty("issueSummaryWasShortened").GetBoolean() ==
                        (Uri.UnescapeDataString(url[(url.IndexOf("&diagnostics=", StringComparison.Ordinal) + "&diagnostics=".Length)..]) != summary),
                url?.Length ?? 0));
        }
        return reports.ToArray();
    }

    internal static bool ValidUrl(string url, string summary, string id)
    {
        const string prefix = "https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-bug.yml&diagnostics=";
        const string shortened = "… [summary shortened; full details are in the local report file]";
        if (url.Length > 1800 || !url.StartsWith(prefix, StringComparison.Ordinal) || url[prefix.Length..].IndexOfAny(['&','#']) >= 0) return false;
        string decoded = Uri.UnescapeDataString(url[prefix.Length..]);
        if (!decoded.Contains(id, StringComparison.Ordinal) || url != prefix + Uri.EscapeDataString(decoded)) return false;
        if (decoded == summary) return true;
        if (!decoded.EndsWith(shortened, StringComparison.Ordinal) || prefix.Length + Uri.EscapeDataString(summary).Length <= 1800) return false;
        string kept = decoded[..^shortened.Length].TrimEnd();
        return kept.Length > 0 && summary.StartsWith(kept, StringComparison.Ordinal);
    }

    internal static Results Evaluate(JsonElement observations, IReadOnlyList<FileFacts> reports)
    {
        SmokeVerdict Missing() => new("inconclusive", "The live support case was incomplete. " + SmokeEvidence.Text(observations, "issue"));
        var local = Missing(); var extended = Missing(); var handoff = Missing();
        if (!observations.TryGetProperty("cases", out var raw)) return new(local, extended, handoff);
        var rows = raw.EnumerateArray().ToArray(); bool full = rows.Length == Stages.Length && observations.TryGetProperty("complete", out var c) && c.GetBoolean();
        if (rows.Length > Stages.Length || reports.Any(f => !Stages.Contains(f.Stage) || f.Stage == "failed") ||
            reports.Select(r => r.Stage).Distinct().Count() != reports.Count || reports.Select(r => r.Id).Distinct().Count() != reports.Count ||
            (observations.TryGetProperty("defaultInclude", out var include) ? include.GetBoolean() : rows.Length > 0))
            return new(new("failed", "Default consent or report identities contradict the fixture."), extended, handoff);
        bool handoffReady = observations.TryGetProperty("handoffVerified", out var verified) && verified.GetBoolean();
        var passed = new HashSet<string>();
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i]; string stage = Stages[i]; var file = reports.SingleOrDefault(r => r.Stage == stage);
            if (!row.TryGetProperty("endFrame", out var end)) break;
            bool link = handoffReady && (stage is "available" or "failed");
            bool ok = SmokeEvidence.Text(row, "stage") == stage && end.GetInt32() > row.GetProperty("startFrame").GetInt32() &&
                row.GetProperty("include").GetBoolean() == (stage != "standard") && row.GetProperty("requestedLink").GetBoolean() == link &&
                row.GetProperty("logOpens").GetInt32() == (stage == "standard" ? 0 : 1) && row.GetProperty("writerCalls").GetInt32() == 1 &&
                row.GetProperty("handoffRequests").GetInt32() == (stage == "available" && link ? 1 : 0) &&
                row.GetProperty("browserCallbacks").GetInt32() == (stage == "available" && link ? 1 : 0) && row.GetProperty("captureVerified").GetBoolean() &&
                row.GetProperty("statusActive").GetBoolean() && row.GetProperty("statusMatches").GetBoolean() && row.GetProperty("priorReportRetained").GetBoolean() == (stage == "failed");
            if (stage != "failed") ok &= file != null && Guid.TryParse(file.Id, out var reportId) && reportId != Guid.Empty &&
                file.Sha256.Length == 64 && file.Sha256.All(char.IsAsciiHexDigit) && file.Sha256 == SmokeEvidence.Text(row, "fileSha256") &&
                file.SummaryMatches && file.UrlMatches && file.Bytes is > 0 and < MaximumReport &&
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
                else if (stage == "failed") handoff = failure;
                else extended = failure;
                continue;
            }
            passed.Add(stage);
            if (stage == "standard") local = new("passed", "Default local creation published a fresh report with zero product log opens and zero browser callbacks.");
        }
        if (passed.IsSupersetOf(new[] { "available", "missing", "shortened" })) extended = new("passed", "Opt-in synthetic content, missing log and bounded shortening matched the actual files and visible status.");
        if (full && handoffReady && passed.Contains("available") && passed.Contains("failed")) handoff = new("passed", "The captured fixed-form handoff matched the fresh summary, and failed creation did not reuse it.");
        if (!handoffReady && handoff.Status != "failed" && observations.TryGetProperty("handoffIssue", out _)) handoff = new("unavailable", "The final browser boundary could not be verified for this player.");
        return new(local, extended, handoff);
    }
}
