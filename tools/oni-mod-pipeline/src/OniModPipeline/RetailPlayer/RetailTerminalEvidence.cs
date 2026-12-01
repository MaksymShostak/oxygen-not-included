using System.Text.Json;
using System.Text.Json.Nodes;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Reconcile a scenario with the shutdown of its own player. Missing legacy measurements are never inferred from an acknowledgement.</summary>
internal sealed record RetailTerminalEvidence(int? ExitCode, bool? WorkingCopyVerified, bool? ObserversDetached,
    bool? Acknowledged, bool? RecoveryRequired, bool ObservedLogMarkers, JsonElement? SessionLog)
{
    internal const int CurrentVersion = 2;

    internal static int Version(JsonElement record)
    {
        if (!record.TryGetProperty("terminalEvidenceVersion", out var version))
        {
            if (record.TryGetProperty("scenarioVerdict", out _) || record.TryGetProperty("fixtureIdentityMatched", out _) ||
                record.TryGetProperty("firstFrame", out _) || record.TryGetProperty("lastFrame", out _))
                throw new InvalidDataException("Current terminal observations require their evidence version.");
            return 1;
        }
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int value) || value != CurrentVersion)
            throw new InvalidDataException("Unknown terminal evidence version.");
        return value;
    }

    internal static RetailTerminalEvidence Read(JsonElement record)
    {
        bool? Flag(string name) => record.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
        int? exit = record.TryGetProperty("gameExitCode", out var code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out int n) ? n : null;
        return new(exit, Flag("workingCopyVerified"), Flag("observersDetached"), Flag("terminalAcknowledged"), Flag("operatorRecoveryRequired"),
            Flag("observedLogMarkers") == true, record.TryGetProperty("sessionLog", out var log) && log.ValueKind == JsonValueKind.Object ? log : null);
    }

    internal SmokeVerdict Evaluate(SmokeVerdict controls, int version = CurrentVersion)
    {
        if (ObserversDetached == false) return new("failed", "The QA player could not confirm observer cleanup.");
        if (WorkingCopyVerified == false) return new("failed", "The working save changed during the smoke.");
        if (ExitCode.HasValue && ExitCode != 0) return new("failed", "The identified player exited with an error.");
        if (version >= CurrentVersion && SessionLog is { } log && SmokeEvidence.Text(log, "status") == "failed")
        {
            if (IsAttributed(log)) return new("failed", "The bound player log contains an attributed runtime failure.");
            if (controls.Status != "failed") return new("inconclusive", "The reported log failure lacks a matching process interval.");
        }
        if (controls.Status == "passed" && !HasCompleteCustody)
            return new("inconclusive", "The player lacks complete shutdown, working-copy or observer evidence.");
        if (!ObservedLogMarkers && controls.Status == "passed") return new("inconclusive", "The player's log does not contain both smoke markers in order.");
        return controls;
    }

    internal bool HasCompleteCustody =>
        Acknowledged == true && RecoveryRequired == false && ExitCode == 0 &&
        WorkingCopyVerified == true && ObserversDetached == true;

    private static bool IsAttributed(JsonElement log)
    {
        int Line(string key) => log.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out int value) ? value : 0;
        return SessionLogReview.HasBoundTickPair(log) && Line("diagnosisCount") > 0 && Line("diagnosisCount") <= Line("lines") &&
            Line("initializationLine") > 0 && Line("loadingLine") > Line("initializationLine");
    }

    /// <summary>Keep the original file and recorded assessment when current terminal policy limits a historical claim.</summary>
    internal static JsonElement WithAssessment(JsonElement record, SmokeVerdict assessment)
    {
        if (SmokeEvidence.Text(record, "status") == assessment.Status && SmokeEvidence.Text(record, "reason") == assessment.Reason) return record;
        var view = JsonNode.Parse(record.GetRawText())!.AsObject();
        view["recordedStatus"] = SmokeEvidence.Text(record, "status");
        view["recordedReason"] = SmokeEvidence.Text(record, "reason");
        view["status"] = assessment.Status;
        view["reason"] = assessment.Reason;
        return JsonSerializer.SerializeToElement(view);
    }
}
