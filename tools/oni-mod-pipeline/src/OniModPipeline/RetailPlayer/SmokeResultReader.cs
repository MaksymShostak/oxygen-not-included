using System.Text.Json;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Read back one external smoke record under its candidate and attempt identities.</summary>
internal static class SmokeResultReader
{
    internal static JsonElement Read(string path, string candidate, string fixture, string launch, string scope, string scenario = "smoke",
        string playerMode = "windowed", string? windowedBaseline = null)
    {
        path = Path.GetFullPath(path);
        SmokeWorkspace.CheckPath(path);
        var attemptDirectory = Directory.GetParent(path);
        if (Path.GetFileName(path) != "result.json" || attemptDirectory?.Parent == null ||
            !Guid.TryParseExact(attemptDirectory.Name, "N", out _) ||
            !IsHash(candidate) || !IsHash(fixture) ||
            !string.Equals(attemptDirectory.Parent.Name, candidate, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Select result.json under the expected candidate digest and attempt directory.");
        var record = ModInstaller.ReadJsonFile<JsonElement>(path);
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (record.ValueKind != JsonValueKind.Object || record.EnumerateObject().Any(p => !names.Add(p.Name)))
            throw new InvalidDataException("The smoke record must be an object with unique fields.");
        var closure = RetailTerminalEvidence.Read(record);
        int terminalVersion = closure.EvidenceVersion;
        string? status = SmokeEvidence.Text(record, "status");
        bool construction = scenario == ConstructionDelivery.Scenario;
        bool ui = scenario == SideScreenEvidence.Scenario;
        bool save = scenario == SaveReloadEvidence.Scenario;
        bool support = scenario == SupportDialogEvidence.Scenario;
        string admittedMode = BatchQualification.SelectMode(windowedBaseline, playerMode == "batch-nographics", scope != "isolated", launch, scenario);
        if (admittedMode != playerMode) throw new InvalidDataException("A batch result requires its exact player mode and independent windowed baseline.");
        string sharedScope = support ? "shared-profile-support" : save ? "shared-profile-save-reload" : ui ? "shared-profile-ui" : construction ? "shared-profile-construction" : scenario == "smoke" ? "shared-profile-smoke" : scenario == StorageTileDelivery.Scenario ? "shared-profile-storage-tile" : scenario == StorageBinFallback.Scenario ?
            "shared-profile-storage-bin-fallback" : "shared-profile-storage-bin";
        bool trial = scenario is StorageBinDelivery.Scenario or StorageTileDelivery.Scenario or StorageBinFallback.Scenario;
        if (scenario is not ("smoke" or StorageBinFixtureEvidence.Scenario or StorageBinDelivery.Scenario or StorageTileDelivery.Scenario or StorageBinFallback.Scenario or ConstructionDelivery.Scenario or SideScreenEvidence.Scenario or SaveReloadEvidence.Scenario or SupportDialogEvidence.Scenario) ||
            record.GetProperty("schemaVersion").GetInt32() != 1 || SmokeEvidence.Text(record, "scenario") != scenario ||
            SmokeEvidence.Text(record, "attemptId") != attemptDirectory.Name ||
            !Guid.TryParseExact(SmokeEvidence.Text(record, "runId"), "N", out _) ||
            !string.Equals(SmokeEvidence.Text(record, "candidateDigest"), candidate, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(SmokeEvidence.Text(record, "fixtureSha256"), fixture, StringComparison.OrdinalIgnoreCase) ||
            launch is not ("unattended" or "operator-started") || (scope != "isolated" && scope != sharedScope) ||
            SmokeEvidence.Text(record, "launchMode") != launch || SmokeEvidence.Text(record, "profileScope") != scope ||
            SmokeEvidence.Text(record, "playerMode") != playerMode || string.IsNullOrWhiteSpace(SmokeEvidence.Text(record, "reason")) ||
            status is not ("passed" or "failed" or "inconclusive" or "cancelled" or "unavailable"))
            throw new InvalidDataException("The external smoke record has an unsupported schema, scope, identity or outcome.");
        var baseline = windowedBaseline == null ? null : BatchQualification.Read(windowedBaseline, candidate, fixture, scenario);
        if (baseline != null && (baseline.AttemptId == attemptDirectory.Name ||
            !JsonElement.DeepEquals(record.GetProperty("windowedControl"), JsonSerializer.SerializeToElement(baseline))))
            throw new InvalidDataException("The selected windowed run and recorded batch control differ.");
        bool completeTrial = trial && SmokeEvidence.Text(record, "phase") == "complete" &&
            record.TryGetProperty("bounded", out var trialData) && trialData.ValueKind == JsonValueKind.Object;
        bool completeConstruction = construction && SmokeEvidence.Text(record, "phase") == "complete" &&
            record.TryGetProperty("construction", out var buildRow) && buildRow.ValueKind == JsonValueKind.Object;
        bool completeUi = ui && SmokeEvidence.Text(record, "phase") == "complete" &&
            record.TryGetProperty("sideScreen", out var uiRow) && uiRow.ValueKind == JsonValueKind.Object;
        bool completeSave = save && SmokeEvidence.Text(record, "phase") == "complete" && record.TryGetProperty("saveReload", out var saveRow) && saveRow.ValueKind == JsonValueKind.Object;
        bool completeSupport = support && SmokeEvidence.Text(record, "phase") == "complete" && record.TryGetProperty("supportReport", out var supportRow) && supportRow.ValueKind == JsonValueKind.Object;
        bool completeSmoke = scenario == "smoke" && SmokeEvidence.Text(record, "phase") == "complete";
        bool completeInventory = scenario == StorageBinFixtureEvidence.Scenario && SmokeEvidence.Text(record, "phase") == "complete" &&
            record.TryGetProperty("storageBinFixture", out var inventory) && inventory.ValueKind == JsonValueKind.Object;
        bool hasScenarioObservations = completeInventory || completeTrial || completeConstruction || completeUi || completeSave || completeSupport;
        if (status == "passed" || (scenario == StorageBinFixtureEvidence.Scenario && status == "unavailable") || completeSmoke || hasScenarioObservations ||
            (terminalVersion == RetailTerminalEvidence.CurrentVersion && SmokeEvidence.Text(record, "phase") == "complete"))
        {
            string? runtime = SmokeEvidence.Text(record, "expectedGameSha256");
            string? reference = SmokeEvidence.Text(record, "candidateBuildReferenceSha256");
            string? selection = SmokeEvidence.Text(record, "runtimeSelection"), provider = SmokeEvidence.Text(record, "launchProvider");
            SmokeRuntimeIdentity.VerifyLoadout(record, scope == "isolated");
            var reported = new SmokeVerdict(status!, SmokeEvidence.Text(record, "reason")!);
            SmokeVerdict? newControl = null;
            bool tickOnly = false;
            if (terminalVersion == RetailTerminalEvidence.CurrentVersion)
            {
                newControl = record.GetProperty("scenarioVerdict").Deserialize<SmokeVerdict>(RetailPlayerJson.Options);
                if (newControl == null || newControl.Status is not ("passed" or "failed" or "inconclusive" or "unavailable") || string.IsNullOrWhiteSpace(newControl.Reason))
                    throw new InvalidDataException("A completed record requires its scenario observation before terminal reconciliation.");
                if (closure.ObservedLogMarkers && (closure.SessionLog is not { } capturedLog ||
                    !SessionLogReview.HasBoundTickPair(capturedLog)))
                    throw new InvalidDataException("The terminal marker claim lacks a bounded process log interval.");
                if (closure.EvaluateRecorded(newControl, terminalVersion) != reported)
                    throw new InvalidDataException("The terminal verdict differs from the process and bound log evidence.");
                if ((scope != "isolated" || save) && !record.TryGetProperty("privateHistoryProtocol", out _))
                    throw new InvalidDataException("Missing private history protocol on the protected attempt.");
                if (closure.OriginalV2Result != null)
                {
                    tickOnly = !hasScenarioObservations;
                    if ((hasScenarioObservations || newControl.Status == "passed") && !SmokeEvidence.AdvancedInSameWorld(record) ||
                        tickOnly && (newControl.Status == "unavailable" || newControl.Status == "passed" && scenario != "smoke"))
                        throw new InvalidDataException("The historical scenario verdict lacks its recorded world, time or gameplay observations.");
                }
                else
                {
                    var tickVerdict = SmokeEvidence.EvaluateTicks(record, record.GetProperty("fixtureIdentityMatched").GetBoolean());
                    tickOnly = scenario == "smoke" || tickVerdict.Status != "passed";
                    if (tickOnly ? hasScenarioObservations || tickVerdict != newControl : !hasScenarioObservations)
                        throw new InvalidDataException("The recorded scenario verdict differs from its tick or gameplay observations.");
                }
            }
            SmokeVerdict Replay(SmokeVerdict measured)
            {
                if (newControl != null && measured != newControl)
                    throw new InvalidDataException("The recorded scenario verdict differs from its observations.");
                return closure.EvaluateRecorded(measured, terminalVersion);
            }
            int EvaluationVersion(string field, int required, int? oldestRetainedVersion = null)
            {
                if (!record.TryGetProperty(field, out var value) &&
                    (terminalVersion == 1 || closure.OriginalV2Result != null && field == "supportEvaluationVersion")) return 1;
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int observed))
                    throw new InvalidDataException($"Missing or invalid {scenario} evidence version.");
                if (oldestRetainedVersion is not int oldest || observed < oldest || observed > required)
                    RequireCurrentScenarioVersion(observed, required);
                return observed;
            }
            void RequireCurrentScenarioVersion(int observed, int required)
            {
                if (terminalVersion == RetailTerminalEvidence.CurrentVersion && observed != required)
                    throw new InvalidDataException($"A current {scenario} result requires evidence version {required}.");
            }
            if ((scope != "isolated" || save) && record.TryGetProperty("privateHistoryProtocol", out var protocol) &&
                (protocol.ValueKind != JsonValueKind.Number || !protocol.TryGetInt32(out int historyVersion) || historyVersion != 1 ||
                !record.TryGetProperty("privateHistoryThroughQuit", out var history) || history.ValueKind != JsonValueKind.True))
                throw new InvalidDataException("The private history protection did not reconcile at shutdown.");
            if (baseline != null)
            {
                if (!BatchQualification.HasSwitchObservations(record)) throw new InvalidDataException("A batch result must contain both native switch observations.");
                JsonElement? plan = trial ? record.GetProperty("binPlan") : null;
                baseline.MatchInputs(runtime ?? "", SmokeEvidence.Text(record, "expectedProductSha256") ?? "", SmokeEvidence.Text(record, "expectedCompanionSha256") ?? "", plan);
                baseline.MatchPlayer(record);
                if (!baseline.IsDifferentProcess(record.GetProperty("processId").GetInt32(), record.GetProperty("processStartedUtc").GetDateTimeOffset()))
                    throw new InvalidDataException("The batch and windowed evidence identify the same game process.");
                if (status == "passed" && (!BatchQualification.CompleteLog(record.GetProperty("sessionLog"), scenario) ||
                    string.Equals(SmokeEvidence.Text(record.GetProperty("sessionLog"), "sha256"), baseline.LogSha256, StringComparison.OrdinalIgnoreCase) ||
                    record.GetProperty("gameExitCode").GetInt32() != 0 || !record.GetProperty("workingCopyVerified").GetBoolean() || !record.GetProperty("observersDetached").GetBoolean()))
                    throw new InvalidDataException("A batch pass requires its own complete log, unchanged input and clean shutdown.");
            }
            if (support && !tickOnly)
            {
                if (!completeSupport) throw new InvalidDataException("A passing support result needs its private dialog observations.");
                int version = EvaluationVersion("supportEvaluationVersion", SupportDialogEvidence.CurrentEvaluationVersion);
                var files = record.GetProperty("supportFiles").Deserialize<SupportDialogEvidence.FileFacts[]>(RetailPlayerJson.Options) ?? throw new InvalidDataException("Missing support file inventory.");
                var observed = SupportDialogEvidence.Evaluate(record.GetProperty("supportReport"), files, record.GetProperty("gameBuild").GetInt32(), version);
                var terminal = Replay(observed.Combined);
                if (!JsonElement.DeepEquals(record.GetProperty("supportResults"), JsonSerializer.SerializeToElement(observed, RetailPlayerJson.Options)) ||
                    terminal.Status != status || terminal.Reason != SmokeEvidence.Text(record, "reason"))
                    throw new InvalidDataException("The private dialog observations disagree with their recorded result.");
            }
            if (save && !tickOnly)
            {
                if (!completeSave) throw new InvalidDataException("The save qualification lacks a reconciled native observation.");

                var plan = SaveReloadEvidence.ReadPlan(record);
                int version = EvaluationVersion("saveEvaluationVersion", SaveReloadEvidence.EvaluationVersion(plan),
                    plan.StageRefusalProtocol == SaveReloadEvidence.CurrentStageProtocol ? SaveReloadEvidence.HeldFilterEvaluationVersion : null);
                if (!string.Equals(plan.SourceHash, fixture, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The planned save differs from the selected input.");
                if (plan.HistoryProtocol == 2 && (!record.TryGetProperty("privateHistoryThroughQuit", out var protectedHistory) || protectedHistory.ValueKind != JsonValueKind.True))
                    throw new InvalidDataException("The terminal save result lacks full-session private history protection.");
                var observed = SaveReloadEvidence.Evaluate(plan, record.GetProperty("saveReload"), record.GetProperty("checkpoint"), record.GetProperty("gameBuild").GetInt32(),
                    version);
                var terminal = Replay(observed.Combined);
                if (!JsonElement.DeepEquals(record.GetProperty("saveResults"), JsonSerializer.SerializeToElement(observed, RetailPlayerJson.Options)) ||
                    terminal.Status != status || terminal.Reason != SmokeEvidence.Text(record, "reason"))
                    throw new InvalidDataException("The save/reload verdict disagrees with producer, checkpoint or live native evidence.");
            }
            if (ui && !tickOnly)
            {
                if (!completeUi || !Guid.TryParseExact(SmokeEvidence.Text(record, "inventoryAttemptId"), "N", out _))
                    throw new InvalidDataException("The UI result lacks the selected inventory or observations.");
                int version = EvaluationVersion("sideScreenEvaluationVersion", SideScreenEvidence.CurrentEvaluationVersion);
                var plan = record.GetProperty("binPlan").Deserialize<StorageBinPlan>(RetailPlayerJson.Options) ?? throw new InvalidDataException("Missing UI fixture roles.");
                var assessment = SideScreenEvidence.Evaluate(plan, record.GetProperty("sideScreen"), record.GetProperty("lastWorld").GetInt32(),
                    record.GetProperty("lastTime").GetDouble(), version);
                var terminal = Replay(assessment.Combined);
                if (!JsonElement.DeepEquals(record.GetProperty("sideScreenResults"), JsonSerializer.SerializeToElement(assessment, RetailPlayerJson.Options)) ||
                    terminal.Status != status || terminal.Reason != SmokeEvidence.Text(record, "reason"))
                    throw new InvalidDataException("The UI verdict disagrees with its editing, keyboard, delivery or shutdown evidence.");
            }
            if (construction && !tickOnly)
            {
                if (!completeConstruction || !Guid.TryParseExact(SmokeEvidence.Text(record, "inventoryAttemptId"), "N", out _))
                    throw new InvalidDataException("The construction result lacks its independent fixture or observations.");
                int version = EvaluationVersion("constructionEvaluationVersion", ConstructionDelivery.CurrentEvaluationVersion,
                    ConstructionDelivery.DirectSourceEvaluationVersion);
                var observations = record.GetProperty("construction");
                if (version < ConstructionDelivery.MixedSourceEvaluationVersion && observations.TryGetProperty("transfers", out var transfers) &&
                    transfers.EnumerateArray().Any(transfer => transfer.TryGetProperty("possibleSources", out _)))
                    throw new InvalidDataException("Mixed construction lineage requires its current evidence version.");
                var plan = record.GetProperty("constructionPlan").Deserialize<ConstructionPlan>(RetailPlayerJson.Options) ?? throw new InvalidDataException("Missing construction plan.");
                var arm = ConstructionDelivery.Evaluate(plan, record.GetProperty("constructionStartup"), observations,
                    record.GetProperty("lastWorld").GetInt32(), record.GetProperty("lastTime").GetDouble(), version);
                var terminal = Replay(arm);
                if (arm.Status != SmokeEvidence.Text(record, "deliveryStatus") || arm.Reason != SmokeEvidence.Text(record, "deliveryReason") ||
                    terminal.Status != status || terminal.Reason != SmokeEvidence.Text(record, "reason"))
                    throw new InvalidDataException("The construction verdict disagrees with its gameplay observations or process reconciliation.");
            }
            if (scenario == StorageBinFixtureEvidence.Scenario && !tickOnly)
            {
                var measured = StorageBinFixtureEvidence.Evaluate(record.GetProperty("storageBinFixture"),
                    record.GetProperty("firstWorld").GetInt32(), record.GetProperty("lastTime").GetDouble());
                if (Replay(measured) != reported)
                    throw new InvalidDataException("The recorded Storage Bin fixture outcome disagrees with the measured prerequisites.");
            }
            if (trial && !tickOnly)
            {
                var plan = record.GetProperty("binPlan").Deserialize<StorageBinPlan>(RetailPlayerJson.Options)
                    ?? throw new InvalidDataException("Missing independent bin plan.");
                if (plan.AddFallback != (scenario == StorageBinFallback.Scenario) || plan.IsStorageTile != (scenario == StorageTileDelivery.Scenario))
                    throw new InvalidDataException("The trial's fixture effects differ from the selected scenario.");
                if (plan.AddFallback) RequireCurrentScenarioVersion(plan.FallbackEvidenceVersion, StorageBinFallback.CurrentEvidenceVersion);
                if (plan.IsStorageTile) RequireCurrentScenarioVersion(plan.TileEvidenceVersion, 3);
                if (plan.IsStorageTile && status == "passed" && plan.TileEvidenceVersion is not (2 or 3))
                    throw new InvalidDataException("A passing ordinary tile trial requires event-time material observations.");
                if (!Guid.TryParseExact(SmokeEvidence.Text(record, "inventoryAttemptId"), "N", out _))
                    throw new InvalidDataException("Missing source inventory identity.");
                var second = record.GetProperty("relaxed");
                var measured = StorageBinDelivery.Evaluate(plan, record.GetProperty("bounded"),
                    second.ValueKind == JsonValueKind.Null ? null : second, record.GetProperty("lastWorld").GetInt32(),
                    record.GetProperty("lastTime").GetDouble());
                if (measured.Status != SmokeEvidence.Text(record, "deliveryStatus") || measured.Reason != SmokeEvidence.Text(record, "deliveryReason"))
                    throw new InvalidDataException("The recorded bin outcome disagrees with its transfer evidence.");
                var terminal = Replay(measured);
                if (terminal.Status != status || terminal.Reason != SmokeEvidence.Text(record, "reason"))
                    throw new InvalidDataException("The final bin result disagrees with process, save or log reconciliation.");
            }
            if (!IsHash(reference) || !IsHash(SmokeEvidence.Text(record, "buildProvenanceSha256")) ||
                !CandidateLayout.IsCanonicalRunId(SmokeEvidence.Text(record, "candidateRunId")) ||
                selection is not ("candidate-reference" or "explicit-compatibility") ||
                (selection == "candidate-reference" && reference != runtime) ||
                provider != (launch == "unattended" ? "steam" : "operator") ||
                !BatchQualification.MatchesGraphics(playerMode, record.TryGetProperty("observedBatch", out var observedBatch) && observedBatch.ValueKind == JsonValueKind.True,
                    SmokeEvidence.Text(record, "graphicsDevice"), SmokeEvidence.Text(record, "observedDisplayMode"),
                    record.TryGetProperty("batchSwitch", out var batchFlag) && batchFlag.ValueKind == JsonValueKind.True,
                    record.TryGetProperty("noGraphicsSwitch", out var graphicsFlag) && graphicsFlag.ValueKind == JsonValueKind.True) ||
                record.GetProperty("processStartedUtc").GetDateTimeOffset() < record.GetProperty("armedUtc").GetDateTimeOffset() ||
                record.GetProperty("watchdogSeconds").GetInt32() <= 0 || record.GetProperty("elapsedSeconds").GetDouble() < 0)
                throw new InvalidDataException("The recorded pass does not identify a consistent candidate, runtime, process and launch mode.");
            if (SmokeEvidence.Text(record, "phase") != "complete" || (terminalVersion == 1 && status == "passed" && !completeTrial && !completeConstruction && !completeUi && !completeSave && !completeSupport && !record.GetProperty("observedLogMarkers").GetBoolean()) ||
                !record.GetProperty("terminalAcknowledged").GetBoolean() || record.GetProperty("operatorRecoveryRequired").GetBoolean() ||
                record.GetProperty("processId").GetInt32() <= 0 || record.GetProperty("gameBuild").GetInt32() < 764025 ||
                !IsHash(runtime) || SmokeEvidence.Text(record, "observedGameSha256") != runtime ||
                !IsHash(SmokeEvidence.Text(record, "expectedCompanionSha256")) ||
                !IsHash(SmokeEvidence.Text(record, "expectedProductSha256")) ||
                (terminalVersion == 1 && (status == "passed" || !completeSmoke) && !SmokeEvidence.AdvancedInSameWorld(record)))
                throw new InvalidDataException("The recorded pass lacks reconciled runtime identity, simulation progress or log evidence.");
            if (terminalVersion == 1) return RetailTerminalEvidence.WithAssessment(record, closure.Evaluate(reported));
            if (closure.OriginalV2Result != null)
                return RetailTerminalEvidence.WithAssessment(record, closure.Evaluate(reported), RetailTerminalEvidence.MissingHistoricalTicks);
        }
        return record;
    }

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
