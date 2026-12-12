using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Evaluate native inventories independently of the mod's delivery predicate.</summary>
internal static class StorageBinFixtureEvidence
{
    internal const string Scenario = "storage-bin-fixture";

    internal static bool MatchesSelection(JsonElement record, RetailPlayerInputs inputs, string companionSha) =>
        inputs.Candidate.PreparedProvenanceSha256 is { } provenance &&
        SmokeEvidence.Text(record, "candidateRunId") == inputs.Candidate.Layout.RunId &&
        SmokeEvidence.Text(record, "buildProvenanceSha256") == provenance &&
        string.Equals(SmokeEvidence.Text(record, "expectedCompanionSha256"), companionSha, StringComparison.OrdinalIgnoreCase);

    internal static async Task<JsonElement> ReadVerifiedAsync(string inventoryPath, RetailPlayerInputs inputs, SmokeWorkspace workspace,
        string companionSha, CancellationToken token)
    {
        var path = Path.GetFullPath(inventoryPath);
        SmokeWorkspace.CheckPath(path);
        using var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = ModInstallation.ModInstaller.ReadJsonFile<JsonElement>(path);
        string launch = SmokeEvidence.Text(header, "launchMode") ?? "";
        var record = SmokeResultReader.Read(path, inputs.Candidate.ContentDigest, inputs.Fixture.Sha256, launch,
            workspace.Scope == "isolated" ? "isolated" : "shared-profile-storage-bin", Scenario);
        var terminal = RetailTerminalEvidence.Read(record);
        bool reconciled = terminal.HasCompleteCustody && SmokeEvidence.Text(record, "status") is "passed" or "unavailable";
        if (!reconciled && MatchesSelection(record, inputs, companionSha) && UnityShutdownFault.Observe(record) is { } fault)
        {
            string attempt = record.GetProperty("attemptId").GetString()!;
            if (!Guid.TryParseExact(attempt, "N", out _)) throw new InvalidDataException("Invalid inventory attempt.");
            string logPath = Path.Combine(Path.GetDirectoryName(workspace.PrivateDirectory)!, attempt, "Player.log");
            var log = await SessionLogReview.ReadAsync(logPath, attempt, Scenario, token).ConfigureAwait(false);
            reconciled = SessionLogReview.VerifyBinding(record, log, fault).Status == "passed";
        }
        if (!reconciled || SmokeEvidence.Text(record, "phase") != "complete" ||
            SmokeEvidence.Text(record, "observedGameSha256") != workspace.GameHash || SmokeEvidence.Text(record, "expectedProductSha256") != workspace.ProductHash ||
            !terminal.ObservedLogMarkers)
            throw new InvalidDataException("Select a reconciled inventory for this exact game, product and fixture.");
        return record;
    }

    internal static SmokeVerdict Evaluate(JsonElement facts, int world, double lastTick)
    {
        double time = facts.GetProperty("time").GetDouble();
        int workers = facts.GetProperty("liveDuplicants").GetInt32(), bins = facts.GetProperty("bins").GetInt32();
        int eligible = facts.GetProperty("eligibleBins").GetInt32(), sources = facts.GetProperty("looseCeramicStacks").GetInt32();
        double total = facts.GetProperty("looseCeramicKg").GetDouble();
        if (world < 0 || facts.GetProperty("world").GetInt32() != world || !double.IsFinite(time) ||
            !double.IsFinite(lastTick) || time < lastTick || workers < 0 || bins < 0 || eligible < 0 || eligible > bins ||
            sources < 0 || !double.IsFinite(total) || total < 0)
            return new("failed", "The inventory's counts, world or collection time contradict the simulation observation.");
        var missing = new List<string>();
        if (workers < 1) missing.Add("a living Duplicant in the bin's world");
        if (eligible != 1)
            missing.Add("one identifiable Storage Bin accepting ceramic with free capacity and temperature controls");
        else
        {
            var bin = facts.GetProperty("eligibleBin");
            if (!IsStandardBin(bin, world) || !bin.GetProperty("acceptsCeramic").GetBoolean())
                return new("failed", "The selected Storage Bin contradicts the eligibility inventory.");
        }
        if (sources < 2) missing.Add("two loose ceramic stacks");
        else
        {
            var cold = facts.GetProperty("coldest"); var hot = facts.GetProperty("hottest");
            double coldK = cold.GetProperty("kelvin").GetDouble(), hotK = hot.GetProperty("kelvin").GetDouble();
            if (!IsSource(cold) || !IsSource(hot) || coldK > hotK)
                return new("failed", "The ceramic observations lack valid source identities, mass or temperature.");
            if (cold.GetProperty("id").GetInt32() == hot.GetProperty("id").GetInt32() || Math.Truncate(hotK) <= Math.Truncate(coldK))
                missing.Add("distinct source stacks separable at a whole-Kelvin boundary");
        }
        return missing.Count == 0 ? new("passed", "Observed the Storage Bin fixture roles and temperature controls.")
            : new("unavailable", "Fixture needs " + string.Join(", ", missing) + ".");
    }

    internal static bool IsStandardBin(JsonElement bin, int world) =>
        SmokeEvidence.Text(bin, "definition") == "StorageLocker" && bin.GetProperty("id").GetInt32() >= 0 &&
        bin.GetProperty("cell").GetInt32() >= 0 && bin.GetProperty("world").GetInt32() == world &&
        bin.GetProperty("hasLimit").GetBoolean() && Positive(bin, "freeKg");

    private static bool IsSource(JsonElement source) => source.GetProperty("id").GetInt32() >= 0 &&
        source.GetProperty("cell").GetInt32() >= 0 && Positive(source, "kg") &&
        double.IsFinite(source.GetProperty("kelvin").GetDouble()) && source.GetProperty("kelvin").GetDouble() >= 0;

    private static bool Positive(JsonElement item, string name)
    {
        double amount = item.GetProperty(name).GetDouble();
        return double.IsFinite(amount) && amount > 0;
    }
}
