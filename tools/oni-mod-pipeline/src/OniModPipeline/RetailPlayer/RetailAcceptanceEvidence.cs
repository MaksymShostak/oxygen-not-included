using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Operator-selected external evidence. Reopen and hash each member, then replay its actual game observations.</summary>
internal sealed class RetailAcceptanceEvidence
{
    internal const string ManifestName = "release-gameplay-evidence.json";
    private const int MaximumResult = 16 * 1024 * 1024;
    private const int MaximumLog = 32 * 1024 * 1024;
    private const int MaximumManifest = 256 * 1024;
    private static readonly JsonDocumentOptions StrictDocument = new() { AllowDuplicateProperties = false };
    private sealed record Member(string AttemptId, string ResultSha256, string LogSha256,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ShutdownReportSha256 = null);
    private sealed record Index(int SchemaVersion, RetailAcceptanceCandidate Candidate, string FixtureManifest, Member[] Members);
    private readonly string path;
    private readonly string indexHash;

    private RetailAcceptanceEvidence(string path, string indexHash) { this.path = path; this.indexHash = indexHash; }

    internal static RetailAcceptanceEvidence Read(string path)
    {
        string full = Path.GetFullPath(path);
        if (Directory.Exists(full)) full = Path.Combine(full, ManifestName);
        if (Path.GetFileName(full) != ManifestName) throw new InvalidDataException("Select the external retail evidence manifest or its directory.");
        using var file = RetailEvidenceInput.OpenInput(full, MaximumManifest, out int length);
        byte[] manifest = new byte[length];
        file.ReadExactly(manifest);
        if (file.ReadByte() != -1) throw new InvalidDataException("The selected evidence manifest changed length.");
        return new(full, Hash(manifest));
    }

    internal async Task<RetailAcceptanceProof> VerifyAsync(RetailAcceptanceCandidate candidate, CancellationToken token,
        RetailAcceptanceProof? recordedProof = null)
    {
        if (recordedProof != null && (recordedProof.Candidate != candidate || recordedProof.BundleManifestSha256 != indexHash))
            throw new InvalidDataException("The recorded retail proof belongs to a different candidate or bundle.");
        byte[] manifest = await RetailEvidenceInput.ReadBytesAsync(path, MaximumManifest, token).ConfigureAwait(false);
        if (Hash(manifest) != indexHash) throw new InvalidDataException("The selected retail evidence manifest changed.");
        using var manifestDocument = JsonDocument.Parse(manifest, StrictDocument);
        var index = manifestDocument.RootElement.Deserialize<Index>(RetailPlayerJson.Options);
        if (index == null || index.SchemaVersion != 1 || index.Candidate != candidate || !RetailAcceptanceProof.IsHash(candidate.ContentDigest) ||
            index.Members is not { Length: 6 } || index.Members.Any(m => m == null || !Guid.TryParseExact(m.AttemptId, "N", out _) ||
                !RetailAcceptanceProof.IsHash(m.ResultSha256) || !RetailAcceptanceProof.IsHash(m.LogSha256)) ||
            index.Members.Select(m => m.AttemptId).Distinct(StringComparer.Ordinal).Count() != 6)
            throw new InvalidDataException("The bundle requires this exact candidate and six distinct hash-bound attempts.");
        RetailFixtureManifest.ReadEmbedded(index.FixtureManifest, candidate.FixtureManifestSha256);
        var runs = new List<RetailAcceptanceRun>();
        var construction = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var member in index.Members)
        {
            token.ThrowIfCancellationRequested();
            string directory = Path.Combine(Path.GetDirectoryName(path)!, candidate.ContentDigest, member.AttemptId);
            string resultPath = Path.Combine(directory, "result.json");
            byte[] resultBytes = await RetailEvidenceInput.ReadBytesAsync(resultPath, MaximumResult, token).ConfigureAwait(false);
            if (Hash(resultBytes) != member.ResultSha256) throw new InvalidDataException("A selected result changed after qualification.");
            using var raw = JsonDocument.Parse(resultBytes, StrictDocument);
            var header = raw.RootElement;
            string scenario = Text(header, "scenario");
            var record = SmokeResultReader.Read(resultPath, candidate.ContentDigest, Text(header, "fixtureSha256"),
                Text(header, "launchMode"), Text(header, "profileScope"), scenario);
            if (!JsonElement.DeepEquals(header, record) || Text(record, "phase") != "complete" || Text(record, "candidateRunId") != candidate.RunId ||
                Text(record, "expectedProductSha256") != candidate.ProductSha256 ||
                Text(record, "candidateBuildReferenceSha256") != candidate.BuildReferenceSha256 ||
                Text(record, "buildProvenanceSha256") != candidate.ProvenanceSha256 ||
                Text(record, "attemptId") != member.AttemptId)
                throw new InvalidDataException("The replayed result has different candidate, process or retained observations.");
            var terminal = RetailTerminalEvidence.Read(record);
            if (terminal.EvidenceVersion != RetailTerminalEvidence.CurrentVersion || terminal.OriginalV2Result != null ||
                !terminal.HasVerifiedCleanup || !terminal.ObservedLogMarkers)
                throw new InvalidDataException("A release process requires complete fixture, tick, observer and shutdown custody.");
            string logPath = Path.Combine(directory, "Player.log");
            var log = await SessionLogReview.ReadAsync(logPath, member.AttemptId, scenario, token).ConfigureAwait(false);
            if (log.Sha256 != member.LogSha256 || log.DiagnosisCount != 0)
                throw new InvalidDataException("A selected original log differs from its capture or contains a diagnostic.");
            // Capture and recording require a live Windows event. Only final verification can
            // reuse its measurement from the validated write-once receipt for these same bytes.
            var fault = recordedProof == null ? UnityShutdownFault.Observe(record) :
                recordedProof.Runs.SingleOrDefault(r => r.AttemptId == member.AttemptId &&
                    r.ResultSha256 == member.ResultSha256 && r.Log.Sha256 == member.LogSha256)?.ShutdownFault;
            VerifyReportDigest(member.ShutdownReportSha256, fault);
            if (fault == null && !terminal.HasCompleteCustody)
                throw new InvalidDataException("The player exit lacks a verified release shutdown exception.");
            RequirePassed(SessionLogReview.VerifyBinding(record, log, fault), "shutdown-bound process log");
            string role = ReplayGameplay(scenario, record, construction, fault, out var saved);
            var identity = new RetailRunIdentity(record.GetProperty("gameBuild").GetInt32(), Text(record, "observedGameSha256"),
                Text(record, "expectedCompanionSha256"), IdentifiersDigest(record, "activeDlc", unordered: true),
                IdentifiersDigest(record, "activeMods", unordered: false));
            var markers = new GameplayLogSet.Markers(log.InitializationLine, log.PrefabsLine, log.LoadingLine, log.TicksLine,
                log.ActivityLine, log.CompletionLine, log.QuitLine);
            string? comparison = scenario == ConstructionDelivery.Scenario ? Text(record.GetProperty("constructionPlan"), "comparisonId") : null;
            runs.Add(new(role, member.AttemptId, Text(record, "runId"), record.GetProperty("processId").GetInt32(),
                record.GetProperty("processStartedUtc").GetDateTimeOffset(), Text(record, "fixtureSha256"), member.ResultSha256, identity,
                new(member.LogSha256, log.Bytes, log.Lines, markers), comparison, saved, fault));
        }
        if (!construction.TryGetValue("construction-enabled", out var enabled) || !construction.TryGetValue("construction-disabled", out var disabled))
            throw new InvalidDataException("A measured enabled and disabled construction pair is required.");
        RequirePassed(ConstructionDelivery.Compare(enabled, disabled, ConstructionDelivery.ReassessGameplay(enabled), ConstructionDelivery.ReassessGameplay(disabled)),
            "matched construction comparison");
        return RetailAcceptanceProof.Create(candidate, index.FixtureManifest, runs, indexHash);
    }

    private static string ReplayGameplay(string scenario, JsonElement record, Dictionary<string, JsonElement> construction,
        UnityShutdownFault? fault, out RetailRestoredColony? saved)
    {
        saved = null;
        int world = record.GetProperty("lastWorld").GetInt32();
        double last = record.GetProperty("lastTime").GetDouble();
        switch (scenario)
        {
            case StorageBinDelivery.Scenario:
                var bin = Plan<StorageBinPlan>(record, "binPlan");
                if (bin.IsStorageTile || bin.AddFallback) throw new InvalidDataException("The release bin requires an ordinary Storage Bin.");
                RequirePassed(StorageBinDelivery.Evaluate(bin, record.GetProperty("bounded"), record.GetProperty("relaxed"), world, last), "ordinary bin");
                return "bin";
            case ConstructionDelivery.Scenario:
                if (fault == null && Text(record, "status") != "passed")
                    throw new InvalidDataException("A release construction arm must have recorded a passing verdict under its own evaluation version.");
                var arm = Plan<ConstructionPlan>(record, "constructionPlan");
                string role = arm.Enabled ? "construction-enabled" : "construction-disabled";
                if (!construction.TryAdd(role, record)) throw new InvalidDataException("Duplicate construction arm.");
                return role;
            case SideScreenEvidence.Scenario:
                var ui = SideScreenEvidence.Evaluate(Plan<StorageBinPlan>(record, "binPlan"), record.GetProperty("sideScreen"), world, last);
                RequirePassed(ui.Editing, "editing");
                RequirePassed(ui.Keyboard, "keyboard");
                RequirePassed(ui.Sequence, "ordered editing and keyboard observations");
                return "side-screen";
            case SaveReloadEvidence.Scenario:
                var plan = Plan<SaveReloadPlan>(record, "savePlan");
                int retained = record.GetProperty("saveEvaluationVersion").GetInt32();
                if (fault == null && Text(record, "status") != "passed")
                    throw new InvalidDataException("A release save trial must have recorded a passing verdict under its own evaluation version.");
                if (!plan.VerifyReloadedFilter || retained != SaveReloadEvidence.EvaluationVersion(plan) && !(plan.StageRefusalProtocol == SaveReloadEvidence.CurrentStageProtocol &&
                        retained == SaveReloadEvidence.HeldFilterEvaluationVersion))
                    throw new InvalidDataException("Qualification needs post-reload in-range supply and product-attributed refusals at both targets.");
                var facts = record.GetProperty("saveReload");
                var persistence = SaveReloadEvidence.Evaluate(plan, facts, record.GetProperty("checkpoint"), record.GetProperty("gameBuild").GetInt32(),
                    SaveReloadEvidence.EvaluationVersion(plan));
                RequirePassed(persistence.FirstLoad, "producer save");
                RequirePassed(persistence.RoundTrip, "native save and reload");
                RequirePassed(persistence.Deliveries, "restored supplies");
                RequirePassed(persistence.ReloadedFilter, "restored bin and grounded rocket tile refusals");
                var restored = facts.GetProperty("reloaded");
                var tile = restored.GetProperty("tile");
                saved = new(plan.SourceBuild, plan.Colony, plan.SentinelHash, plan.SentinelColony, Text(facts, "checkpointSha256"),
                    tile.GetProperty("craftId").GetInt32(), Target(restored.GetProperty("bin")), Target(tile));
                return "save-" + plan.Kind;
            default:
                throw new InvalidDataException("This gameplay scenario cannot qualify a release role.");
        }
    }

    private static RetailRestoredTarget Target(JsonElement row) => new(row.GetProperty("id").GetInt32(), row.GetProperty("world").GetInt32(),
        row.GetProperty("cell").GetInt32(), row.GetProperty("lowK").GetInt32(), row.GetProperty("highK").GetInt32());

    private static T Plan<T>(JsonElement record, string name) => record.GetProperty(name).Deserialize<T>(RetailPlayerJson.Options)
        ?? throw new InvalidDataException("Missing release scenario plan.");
    private static string Text(JsonElement record, string field) => SmokeEvidence.Text(record, field)
        ?? throw new InvalidDataException("Missing retail evidence field " + field + ".");
    private static void RequirePassed(SmokeVerdict? verdict, string label)
    {
        if (verdict?.Status != "passed") throw new InvalidDataException($"The {label} control did not pass ({verdict?.Status ?? "unavailable"}).");
    }
    private static string IdentifiersDigest(JsonElement record, string key, bool unordered)
    {
        var ids = record.GetProperty(key).EnumerateArray().Select(i => i.GetString() ?? throw new InvalidDataException("Missing loadout identifier.")).ToArray();
        if (unordered) Array.Sort(ids, StringComparer.Ordinal);
        return Hash(JsonSerializer.SerializeToUtf8Bytes(ids));
    }

    internal static async Task<string> ReadApprovedFixtureManifestAsync(string path, RetailAcceptanceCandidate candidate,
        CancellationToken token, FileDigest? selectedFixture = null)
    {
        var policy = await RetailFixtureManifest.ReadAsync(path, candidate.FixtureManifestSha256, token).ConfigureAwait(false);
        if (selectedFixture != null && !policy.Fixtures.Values.Any(f => f.Sha256 == selectedFixture.Sha256 && f.Bytes == selectedFixture.ByteLength))
            throw new InvalidDataException("This save is outside the fixture set approved for the release candidate.");
        return policy.Text;
    }

    internal static async Task<RetailAcceptanceProof> CaptureAsync(string candidateDirectory, string digest, string fixtureManifest,
        string[] results, string[] logs, string privateOutput, CancellationToken token)
    {
        SmokeWorkspace.CheckPath(candidateDirectory);
        var source = await ModInstaller.ReadCandidateSourceAsync(candidateDirectory, new ContentHasher(), token, requireIndexedProvenance: true).ConfigureAwait(false);
        var candidate = RetailAcceptanceCandidate.From(source);
        if (!string.Equals(candidate.ContentDigest, digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Candidate digest differs from the selected release.");
        if (results.Length != 6 || logs.Length != 6) throw new InvalidDataException("Supply six original result/log pairs in matching order.");
        string policy = await ReadApprovedFixtureManifestAsync(fixtureManifest, candidate, token).ConfigureAwait(false);
        string output = Path.TrimEndingDirectorySeparator(RetailAcceptanceCandidate.SelectExternalEvidence(source.Layout, privateOutput));
        SmokeWorkspace.CheckPath(output);
        string parent = Path.GetDirectoryName(output) ?? throw new InvalidDataException("Select a fresh private output directory.");
        if (File.Exists(output) || Directory.Exists(output))
            throw new InvalidDataException("A private evidence bundle must be written to a fresh directory.");
        for (var ancestor = new DirectoryInfo(parent); ancestor != null; ancestor = ancestor.Parent)
            if (File.Exists(Path.Combine(ancestor.FullName, "release-evidence", "build-provenance.json")) &&
                Directory.Exists(Path.Combine(ancestor.FullName, "workshop-content")))
                throw new InvalidDataException("A private bundle cannot be written in another prepared candidate.");
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, ".retail-evidence-" + Guid.NewGuid().ToString("N"));
        SmokeWorkspace.CheckPath(staging);
        Directory.CreateDirectory(staging);
        var ownedFiles = new List<string>();
        var ownedDirectories = new List<string> { staging };
        try
        {
            var members = new List<Member>();
            string digestDirectory = Directory.CreateDirectory(Path.Combine(staging, candidate.ContentDigest)).FullName;
            ownedDirectories.Add(digestDirectory);
            for (int i = 0; i < results.Length; i++)
            {
                string path = Path.GetFullPath(results[i]);
                string? attempt = Directory.GetParent(path)?.Name;
                if (Path.GetFileName(path) != "result.json" || !Guid.TryParseExact(attempt, "N", out _) ||
                    Directory.GetParent(path)?.Parent?.Name != candidate.ContentDigest || members.Any(m => m.AttemptId == attempt))
                    throw new InvalidDataException("Select distinct original result.json files in their candidate/attempt directories.");
                byte[] result = await RetailEvidenceInput.ReadBytesAsync(path, MaximumResult, token).ConfigureAwait(false);
                using var record = JsonDocument.Parse(result, StrictDocument);
                if (Text(record.RootElement, "attemptId") != attempt || Text(record.RootElement, "candidateRunId") != candidate.RunId)
                    throw new InvalidDataException("An original result belongs to another player or candidate.");
                byte[] log = await RetailEvidenceInput.ReadBytesAsync(logs[i], MaximumLog, token).ConfigureAwait(false);
                string logHash = Hash(log);
                if (!record.RootElement.TryGetProperty("sessionLog", out var captured) || captured.ValueKind != JsonValueKind.Object ||
                    SmokeEvidence.Text(captured, "sha256") != logHash)
                    throw new InvalidDataException("Select the original log whose digest was captured at this player's shutdown.");
                string target = Directory.CreateDirectory(Path.Combine(digestDirectory, attempt)).FullName;
                ownedDirectories.Add(target);
                await WriteNewAsync(Path.Combine(target, "result.json"), result, ownedFiles, token).ConfigureAwait(false);
                await WriteNewAsync(Path.Combine(target, "Player.log"), log, ownedFiles, token).ConfigureAwait(false);
                var observed = UnityShutdownFault.Observe(record.RootElement);
                members.Add(new(attempt, Hash(result), logHash, ReportDigest(observed)));
            }
            string manifest = Path.Combine(staging, ManifestName);
            await WriteNewAsync(manifest, JsonSerializer.SerializeToUtf8Bytes(new Index(1, candidate, policy, members.OrderBy(m => m.AttemptId, StringComparer.Ordinal).ToArray()),
                RetailPlayerJson.Options), ownedFiles, token).ConfigureAwait(false);
            var proof = await Read(manifest).VerifyAsync(candidate, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, output);
            return proof;
        }
        catch
        {
            // Staging is private to this operation. Never recursively remove unknown entries.
            foreach (string file in ownedFiles)
            {
                SmokeWorkspace.CheckPath(file);
                File.Delete(file);
            }
            for (int i = ownedDirectories.Count - 1; i >= 0; i--)
            {
                string directory = ownedDirectories[i];
                SmokeWorkspace.CheckPath(directory);
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
            }
            throw;
        }
    }

    private static async Task WriteNewAsync(string path, byte[] bytes, ICollection<string> ownedFiles, CancellationToken token)
    {
        SmokeWorkspace.CheckPath(path);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        ownedFiles.Add(path);
        await output.WriteAsync(bytes, token).ConfigureAwait(false);
    }

    internal static string? ReportDigest(UnityShutdownFault? report) =>
        report == null ? null : Hash(JsonSerializer.SerializeToUtf8Bytes(report, RetailPlayerJson.Options));

    internal static void VerifyReportDigest(string? captured, UnityShutdownFault? report)
    {
        if (captured != ReportDigest(report))
            throw new InvalidDataException("The Windows shutdown report differs from the original private bundle.");
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
