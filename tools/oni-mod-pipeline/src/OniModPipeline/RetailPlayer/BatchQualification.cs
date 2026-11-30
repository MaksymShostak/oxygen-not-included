using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ModInstallation;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Bind one isolated batch experiment to a passing windowed simulation on the same retail installation and fixture.</summary>
internal sealed record BatchQualification(string AttemptId, string ResultSha256, string LogSha256, int Build, string Runtime,
    string Product, string Companion, string[] ActiveMods, string[] ActiveDlc, JsonElement? BinPlan)
{
    internal static string SelectMode(string? baseline, bool noGraphics, bool shared, string launch, string scenario)
    {
        if (baseline == null && !noGraphics) return "windowed";
        if (string.IsNullOrWhiteSpace(baseline) || shared || launch != "unattended" || scenario is not ("smoke" or StorageBinDelivery.Scenario))
            throw new InvalidDataException("A batch experiment requires an isolated, unattended smoke or Storage Bin run and a passing windowed baseline.");
        return noGraphics ? "batch-nographics" : "batch";
    }

    internal static BatchQualification Read(string path, string candidate, string fixture, string scenario)
    {
        SmokeWorkspace.CheckPath(path);
        using var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = ModInstaller.ReadJsonFile<JsonElement>(path);
        var record = SmokeResultReader.Read(path, candidate, fixture, SmokeEvidence.Text(header, "launchMode") ?? "", "isolated", scenario);
        if (SmokeEvidence.Text(record, "status") != "passed" || record.GetProperty("gameExitCode").GetInt32() != 0 ||
            !record.GetProperty("workingCopyVerified").GetBoolean() || !record.GetProperty("observersDetached").GetBoolean() ||
            !record.TryGetProperty("sessionLog", out var log) || log.ValueKind != JsonValueKind.Object || SmokeEvidence.Text(log, "status") != "passed" ||
            SmokeEvidence.Text(log, "sha256") is not { Length: 64 } logHash || !logHash.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("The selected windowed run lacks verified gameplay, shutdown or complete process-log evidence.");
        return new(record.GetProperty("attemptId").GetString()!, Convert.ToHexStringLower(SHA256.HashData(lease)), logHash,
            record.GetProperty("gameBuild").GetInt32(), record.GetProperty("expectedGameSha256").GetString()!, record.GetProperty("expectedProductSha256").GetString()!,
            record.GetProperty("expectedCompanionSha256").GetString()!, Strings(record, "activeMods"), Strings(record, "activeDlc"),
            scenario == StorageBinDelivery.Scenario ? record.GetProperty("binPlan").Clone() : null);
    }

    internal void MatchInputs(string runtime, string product, string companion, JsonElement? plan)
    {
        if (Runtime != runtime || Product != product || !string.Equals(Companion, companion, StringComparison.OrdinalIgnoreCase) ||
            BinPlan.HasValue != plan.HasValue || (BinPlan.HasValue && !JsonElement.DeepEquals(BinPlan.Value, plan!.Value)))
            throw new InvalidDataException("The runtime, product, QA companion or marked storage control differs from the windowed baseline.");
    }

    internal void MatchPlayer(JsonElement identity)
    {
        if (identity.GetProperty("gameBuild").GetInt32() != Build || !Strings(identity, "activeMods").SequenceEqual(ActiveMods) ||
            !Strings(identity, "activeDlc").Order().SequenceEqual(ActiveDlc.Order()))
            throw new InvalidDataException("Batch and windowed mode have different native builds, DLC or ordered mod lists.");
    }

    internal static bool MatchesGraphics(string mode, bool batch, string? graphics, string? display) => mode switch
    {
        "windowed" => !batch && display == "Windowed",
        "batch" => batch && !string.IsNullOrWhiteSpace(graphics),
        "batch-nographics" => batch && graphics == "Null",
        _ => false
    };

    private static string[] Strings(JsonElement element, string property) => element.GetProperty(property).EnumerateArray()
        .Select(v => v.GetString() ?? throw new InvalidDataException("A native loadout identifier is missing.")).ToArray();
}
