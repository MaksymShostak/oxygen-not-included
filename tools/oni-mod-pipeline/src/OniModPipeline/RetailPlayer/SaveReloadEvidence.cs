using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Producer-marked roles and the two different colonies explicitly selected for a native round trip.</summary>
internal sealed record SavedRole(int Id, float X, float Y, bool Stored, int? LowK, int? HighK)
{
    internal static SavedRole From(SaveFixtureInspector.StoredTarget t) => new(t.SavedId!.Value, t.X, t.Y, t.HasStoredLimit, t.LowK, t.HighK);
}
internal sealed record SaveReloadPlan(string Kind, int SourceBuild, string SourceHash, string Colony, string SentinelColony, string SentinelHash,
    SavedRole Bin, SavedRole[] Tiles, SavedRole? DisabledBin, int ObservationSeconds, bool AllowSavedModNotice = false, int HistoryProtocol = 0, bool BoardForSupply = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool VerifyReloadedFilter = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PrepareRefusalPiles = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool StageRefusalPiles = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int StageRefusalProtocol = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HoldRefusalTemperature = false)
{
    internal string? ProducerBuildMismatch(int gameBuild) => Kind == "current" && SourceBuild != gameBuild
        ? $"The current fixture was produced by ONI build {SourceBuild}, but the running player is build {gameBuild}."
        : null;

    internal void Validate()
    {
        bool Hash(string s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);
        if (StageRefusalProtocol != 0 && (!StageRefusalPiles || StageRefusalProtocol is not (SaveReloadEvidence.GuardedStageProtocol or SaveReloadEvidence.CurrentStageProtocol)) ||
            HoldRefusalTemperature && StageRefusalProtocol != SaveReloadEvidence.CurrentStageProtocol ||
            (StageRefusalPiles && !PrepareRefusalPiles) || (PrepareRefusalPiles && !VerifyReloadedFilter) || (VerifyReloadedFilter && !BoardForSupply) ||
            (BoardForSupply && (HistoryProtocol != 2 || Tiles?.Length != 1)) || HistoryProtocol is not (0 or 2) || Kind is not ("legacy" or "current") || SourceBuild <= 0 || (Kind == "legacy") != (SourceBuild < RetailAcceptanceProof.FirstReleaseQualificationBuild) ||
            !Hash(SourceHash) || !Hash(Colony) || !Hash(SentinelColony) || !Hash(SentinelHash) || SourceHash == SentinelHash || Colony == SentinelColony || ObservationSeconds <= 0 ||
            Tiles == null || Tiles.Length is < 1 or > 16 || Bin == null || !Bin.Stored || Bin.LowK == null || Bin.HighK == null)
            throw new InvalidDataException("A verified named bin, tile and different intervening colony are required for save qualification.");
        ValidateStorageRoles(Bin, Tiles, DisabledBin);
    }

    internal static void ValidateStorageRoles(SavedRole bin, SavedRole[] tiles, SavedRole? disabledBin)
    {
        var roles = tiles.Append(bin).Concat(disabledBin == null ? [] : new[] { disabledBin }).ToArray();
        if (roles.Any(t => t == null || t.Id < 0 || !float.IsFinite(t.X) || !float.IsFinite(t.Y) ||
                (t.Stored ? t.LowK is not (>= 0 and <= 10000) || t.HighK is not (>= 0 and <= 10000) : t.LowK != null || t.HighK != null)) ||
            roles.Select(t => t.Id).Distinct().Count() != roles.Length || (disabledBin != null && disabledBin.HighK != 0))
            throw new InvalidDataException("Invalid or ambiguous producer-recorded storage roles.");
    }
}

/// <summary>Producer-marked targets used by both release preflight and the retail qualification driver.</summary>
internal static class ReleaseSaveReloadTargets
{
    internal const int BinId = 8641761;
    internal const int TileId = 8214294;

    internal static void ValidateSource(SaveFixtureInspector.Inventory save)
    {
        var bin = UniqueTarget("StorageLocker", BinId);
        var tile = UniqueTarget("StorageTile", TileId);
        if (bin == null || tile == null || !SaveFixtureInspector.HasStoredBounds(bin) ||
            !SaveFixtureInspector.HasStoredBounds(tile) || !SaveFixtureInspector.HaveDistinctBounds(bin, tile))
            throw new InvalidDataException($"The current Proto fixture must contain distinct saved bounds on qualification bin {BinId} and tile {TileId}.");

        SaveReloadPlan.ValidateStorageRoles(SavedRole.From(bin), [SavedRole.From(tile)], SaveReloadSelection.SelectDisabledBin(save, BinId));

        // A second object with the designated ID remains ambiguous even without a limit component.
        SaveFixtureInspector.StoredTarget? UniqueTarget(string prefab, int id) =>
            save.Targets.Where(target => target.Prefab == prefab && target.SavedId == id).Take(2).ToArray() is [var target]
                ? target : null;
    }
}

internal sealed record SaveReloadSelection(string Kind, int BinId, int? TileId, string SentinelPath, string SentinelHash, int Seconds, bool AllowSavedModNotice = false, bool BoardForSupply = false,
    bool VerifyReloadedFilter = false, bool PrepareRefusalPiles = false, bool StageRefusalPiles = false, bool HoldRefusalTemperature = false)
{
    internal static SavedRole? SelectDisabledBin(SaveFixtureInspector.Inventory source, int binId)
    {
        var target = source.Targets.FirstOrDefault(r => r.Prefab == "StorageLocker" && r.SavedId >= 0 && r.SavedId != binId && r.LowK != null && r.HighK == 0);
        return target == null ? null : SavedRole.From(target);
    }

    internal SaveReloadPlan Read(RetailPlayerInputs inputs, CancellationToken token)
    {
        if (VerifyReloadedFilter && !BoardForSupply || PrepareRefusalPiles && !VerifyReloadedFilter || StageRefusalPiles && !PrepareRefusalPiles ||
            HoldRefusalTemperature && !StageRefusalPiles)
            throw new InvalidDataException("Reloaded filtering requires private boarding and explicit approval for any prepared refusal pile.");
        if (BoardForSupply && TileId == null) throw new InvalidDataException("A private boarding order requires an explicitly selected --tile-id.");
        SmokeWorkspace.CheckPath(SentinelPath);
        var source = SaveFixtureInspector.Read(inputs.Fixture.Path, inputs.Fixture.Sha256, token);
        var sentinel = SaveFixtureInspector.Read(SentinelPath, SentinelHash, token);
        var bin = source.Targets.SingleOrDefault(r => r.Prefab == "StorageLocker" && r.SavedId == BinId && r.HasStoredLimit && r.LowK != null && r.HighK != null)
            ?? throw new InvalidDataException("The selected bin lacks producer-recorded bounds.");
        if (sentinel.Targets.Any(r => r.Prefab == "StorageLocker" && r.SavedId == BinId)) throw new InvalidDataException("The intervening colony also contains the marked bin identity.");
        var tiles = source.Targets.Where(r => r.Prefab == "StorageTile" && r.SavedId >= 0 && (TileId == null || r.SavedId == TileId) &&
            (!r.HasStoredLimit || (r.LowK != null && r.HighK != null))).Select(SavedRole.From).ToArray();
        var plan = new SaveReloadPlan(Kind, source.Build, source.Sha256, source.ColonyIdentitySha256, sentinel.ColonyIdentitySha256, sentinel.Sha256,
            SavedRole.From(bin), tiles, SelectDisabledBin(source, BinId), Seconds, AllowSavedModNotice, 2, BoardForSupply,
            VerifyReloadedFilter, PrepareRefusalPiles, StageRefusalPiles, StageRefusalPiles ? SaveReloadEvidence.CurrentStageProtocol : 0, HoldRefusalTemperature);
        plan.Validate();
        return plan;
    }
}

internal sealed record PersistenceResults(SmokeVerdict FirstLoad, SmokeVerdict RoundTrip, SmokeVerdict Deliveries,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SmokeVerdict? ReloadedFilter = null)
{
    internal int[]? StagedTileWorkers { get; init; }
    internal SmokeVerdict Combined => new[] { FirstLoad, RoundTrip, Deliveries }.FirstOrDefault(v => v.Status == "failed") ??
        (ReloadedFilter is { Status: "failed" } ? ReloadedFilter : null) ??
        new[] { FirstLoad, RoundTrip, Deliveries }.FirstOrDefault(v => v.Status != "passed") ??
        (ReloadedFilter is { Status: not "passed" } ? ReloadedFilter : null) ??
        new("passed", "Producer values, a distinct intervening colony, restored building limits and subsequent deliveries were observed.");
}

internal static class SaveReloadEvidence
{
    internal const string Scenario = "save-load-temperature-limits";
    internal const int CurrentEvaluationVersion = 3;
    internal const int FilterEvaluationVersion = 4;
    internal const int StagedFilterEvaluationVersion = 5;
    internal const int GuardedStageProtocol = 2;
    internal const int CurrentStageProtocol = 3;
    internal const int GuardedFilterEvaluationVersion = 6;
    internal const int HeldFilterEvaluationVersion = 7;
    internal const int MixedFilterEvaluationVersion = 8;
    internal static int EvaluationVersion(SaveReloadPlan plan) => plan.StageRefusalProtocol == CurrentStageProtocol ? MixedFilterEvaluationVersion :
        plan.StageRefusalProtocol == GuardedStageProtocol ? GuardedFilterEvaluationVersion :
        plan.StageRefusalPiles ? StagedFilterEvaluationVersion : plan.VerifyReloadedFilter ? FilterEvaluationVersion : CurrentEvaluationVersion;

    internal static SaveReloadPlan ReadPlan(JsonElement record)
    {
        var raw = record.GetProperty("savePlan");
        if (raw.TryGetProperty("stageRefusalProtocol", out var protocol) && (protocol.ValueKind != JsonValueKind.Number ||
            !protocol.TryGetInt32(out int value) || value is not (GuardedStageProtocol or CurrentStageProtocol)))
            throw new InvalidDataException("Unknown or invalid post-reload staging protocol.");
        return raw.Deserialize<SaveReloadPlan>(RetailPlayerJson.Options) ?? throw new InvalidDataException("Missing producer save roles.");
    }

    internal static JsonElement Checkpoint(SaveReloadPlan p, string file, JsonElement facts, CancellationToken token)
    {
        var inv = SaveFixtureInspector.Read(file, facts.GetProperty("checkpointSha256").GetString()!, token);
        int tile = facts.GetProperty("before").GetProperty("tile").GetProperty("id").GetInt32();
        var retained = inv.Targets.Where(r => r.SavedId == p.Bin.Id || r.SavedId == tile || (p.DisabledBin != null && r.SavedId == p.DisabledBin.Id)).ToArray();
        return JsonSerializer.SerializeToElement(new { inv.Build, inv.Sha256, inv.Bytes, inv.ColonyIdentitySha256, targets = retained }, RetailPlayerJson.Options);
    }

    private static bool Target(JsonElement row, SavedRole role, string prefab, int? low, int? high)
    {
        return row.GetProperty("id").GetInt32() == role.Id && SmokeEvidence.Text(row, "prefab") == prefab &&
            Math.Abs(row.GetProperty("x").GetDouble() - role.X) <= 0.02 && Math.Abs(row.GetProperty("y").GetDouble() - role.Y) <= 0.02 &&
            row.GetProperty("world").GetInt32() >= 0 && row.GetProperty("cell").GetInt32() >= 0 && row.GetProperty("component").GetBoolean() &&
            row.GetProperty("lowK").GetInt32() == (low ?? 0) && row.GetProperty("highK").GetInt32() == (high ?? 0);
    }

    internal static PersistenceResults Evaluate(SaveReloadPlan p, JsonElement f, JsonElement? checkpoint, int gameBuild, int version = 1)
    {
        if (version is < 1 or > MixedFilterEvaluationVersion || p.VerifyReloadedFilter != (version >= FilterEvaluationVersion) ||
            p.StageRefusalPiles != (version >= StagedFilterEvaluationVersion) ||
            (p.StageRefusalProtocol == GuardedStageProtocol) != (version == GuardedFilterEvaluationVersion) ||
            (p.StageRefusalProtocol == CurrentStageProtocol) != (version >= HeldFilterEvaluationVersion))
            throw new InvalidDataException("The save qualification evidence version differs from the requested controls.");
        p.Validate();
        SmokeVerdict Missing(string step) => new("inconclusive", "Missing " + step + ". " + SmokeEvidence.Text(f, "issue"));
        var first = Missing("producer comparison"); var trip = Missing("native round trip"); var delivery = Missing("ordinary post-reload delivery controls");
        if (version >= 3 && p.ProducerBuildMismatch(gameBuild) is { } mismatch)
            return new(new("failed", mismatch), trip, delivery);
        if (!f.TryGetProperty("before", out var before)) return new(first, trip, delivery);
        var b = before.GetProperty("bin"); var t = before.GetProperty("tile");
        var tile = p.Tiles.SingleOrDefault(r => r.Id == t.GetProperty("id").GetInt32());
        if (tile == null || !Target(b, p.Bin, "StorageLocker", p.Bin.LowK, p.Bin.HighK) || !Target(t, tile, "StorageTile", tile.LowK, tile.HighK) ||
            !t.GetProperty("moduleInterior").GetBoolean() || t.GetProperty("craftId").GetInt32() < 0 || Generation(before) <= 0 ||
            (p.DisabledBin != null && !Target(before.GetProperty("disabled"), p.DisabledBin, "StorageLocker", p.DisabledBin.LowK, 0)) ||
            SmokeEvidence.Text(before, "colony") != p.Colony || SmokeEvidence.Text(before, "loadedHash") != p.SourceHash)
            return new(new("failed", "First-load component identities or bounds differ from the producer's save."), trip, delivery);
        first = new("passed", tile.Stored ? "The first load restored the bin and tile producer bounds." :
            "The original bin limits survived first load and the previously unconfigured tile initialized disabled.");
        int bl = p.Bin.LowK == 245 && p.Bin.HighK == 315 ? 247 : 245, bh = bl == 245 ? 315 : 317;
        int tl = tile.LowK == 283 && tile.HighK == 323 ? 281 : 283, th = tl == 283 ? 323 : 325;
        if (!f.TryGetProperty("written", out var written))
            return new(first, trip, delivery);
        if (!Snapshot(written) || SmokeEvidence.Text(written, "colony") != p.Colony || SmokeEvidence.Text(written, "loadedHash") != p.SourceHash ||
            Generation(written) != Generation(before) || written.GetProperty("nativeGame").GetInt32() != before.GetProperty("nativeGame").GetInt32())
            return new(first, new("failed", "The write observations do not belong to the initial source session and designated settings."), delivery);
        if (checkpoint == null || checkpoint.Value.ValueKind != JsonValueKind.Object) return new(first, trip, delivery);
        string? sha = SmokeEvidence.Text(f, "checkpointSha256");
        if ((p.HistoryProtocol == 2 && (!f.TryGetProperty("historyPrivate", out var history) || history.ValueKind != JsonValueKind.True)) ||
            sha is not { Length: 64 } || !sha.All(Uri.IsHexDigit) || SmokeEvidence.Text(checkpoint.Value, "sha256") != sha ||
            SmokeEvidence.Text(checkpoint.Value, "colonyIdentitySha256") != p.Colony || checkpoint.Value.GetProperty("build").GetInt32() != gameBuild ||
            !DiskRole(p.Bin, "StorageLocker", bl, bh) || !DiskRole(tile, "StorageTile", tl, th) ||
            (p.DisabledBin != null && !DiskRole(p.DisabledBin, "StorageLocker", p.DisabledBin.LowK!.Value, 0)))
            return new(first, new("failed", "The native checkpoint bytes or saved target limits differ from the intended settings."), delivery);
        if (!f.TryGetProperty("sentinel", out var sentinel)) return new(first, trip, delivery);
        if (SmokeEvidence.Text(sentinel, "colony") != p.SentinelColony || SmokeEvidence.Text(sentinel, "loadedHash") != p.SentinelHash ||
            Generation(before) >= Generation(sentinel) || sentinel.GetProperty("markedBinPresent").GetBoolean() || !sentinel.GetProperty("fromMenu").GetBoolean() ||
            before.GetProperty("frame").GetInt32() >= sentinel.GetProperty("frame").GetInt32() || sentinel.GetProperty("lastTime").GetDouble() <= sentinel.GetProperty("firstTime").GetDouble())
            return new(first, new("failed", "The observed intervening colony, session or loaded bytes differ from the selected control."), delivery);
        if (!f.TryGetProperty("reloaded", out var reload)) return new(first, trip, delivery);
        if (SmokeEvidence.Text(reload, "colony") != p.Colony || SmokeEvidence.Text(reload, "loadedHash") != sha ||
            Generation(reload) <= Generation(sentinel) || sentinel.GetProperty("frame").GetInt32() >= reload.GetProperty("frame").GetInt32() ||
            SmokeEvidence.Text(f, "lastStage") != "checkpoint" || f.GetProperty("terminalWorld").GetInt32() != reload.GetProperty("activeWorld").GetInt32() ||
            reload.GetProperty("lastTime").GetDouble() <= reload.GetProperty("firstTime").GetDouble() ||
            new[] { before, sentinel, reload }.Select(s => s.GetProperty("nativeGame").GetInt32()).Distinct().Count() != 3 ||
            !sentinel.GetProperty("fromMenu").GetBoolean() || !reload.GetProperty("fromMenu").GetBoolean() || !Snapshot(reload))
            return new(first, new("failed", "The native transition, distinct colony or reloaded object identities failed reconciliation."), delivery);
        trip = new("passed", "The marked bin and rocket-interior tile retained their distinct bounds across a native save, another colony and a fresh load.");
        if (f.TryGetProperty("supply", out var supplied)) delivery = CheckSupply(supplied, reload.GetProperty("bin"), reload.GetProperty("tile"),
            p.ObservationSeconds, reload.GetProperty("lastTime").GetDouble(),
            f.TryGetProperty("workerWorldEvidenceVersion", out var workerVersion) ? workerVersion.GetInt32() : 0);
        if (p.BoardForSupply && delivery.Status != "failed")
        {
            if (f.TryGetProperty("boarding", out var boarding) && boarding.TryGetProperty("groundedThroughout", out var grounded) && grounded.ValueKind == JsonValueKind.False)
                delivery = new("failed", "A rocket launch was requested or observed during private boarding.");
            else if (boarding.ValueKind != JsonValueKind.Object || !boarding.TryGetProperty("enteredAt", out _))
                delivery = new("inconclusive", "The requested Duplicant was not observed boarding the restored rocket.");
            else
                delivery = CheckBoarding(boarding, reload, f, delivery, version);
        }
        SmokeVerdict? filtering = null;
        var stagedWorkers = p.StageRefusalPiles ? new HashSet<int>() : null;
        if (p.VerifyReloadedFilter)
            filtering = f.TryGetProperty("boarding", out var filterBoarding) && filterBoarding.ValueKind == JsonValueKind.Object &&
                filterBoarding.TryGetProperty("enteredAt", out _) &&
                f.TryGetProperty("supply", out var filterSupply)
                ? CheckRestoredFilter(p, filterBoarding, reload, filterSupply, stagedWorkers, version) : Missing("restored filter controls");
        return new(first, trip, delivery, filtering) { StagedTileWorkers = stagedWorkers?.Order().ToArray() };

        static long Generation(JsonElement s) => s.GetProperty("generation").GetInt64();
        bool DiskRole(SavedRole r, string type, int minimum, int maximum) => checkpoint.Value.GetProperty("targets").EnumerateArray().Any(x =>
            x.GetProperty("savedId").GetInt32() == r.Id && SmokeEvidence.Text(x, "prefab") == type && x.GetProperty("hasStoredLimit").GetBoolean() &&
            Math.Abs(x.GetProperty("x").GetDouble() - r.X) <= 0.02 && Math.Abs(x.GetProperty("y").GetDouble() - r.Y) <= 0.02 &&
            x.GetProperty("lowK").GetInt32() == minimum && x.GetProperty("highK").GetInt32() == maximum);
        bool Snapshot(JsonElement s)
        {
            var bin = s.GetProperty("bin"); var rt = s.GetProperty("tile");
            return Target(bin, p.Bin, "StorageLocker", bl, bh) && Target(rt, tile, "StorageTile", tl, th) &&
                bin.GetProperty("cell").GetInt32() == b.GetProperty("cell").GetInt32() && bin.GetProperty("world").GetInt32() == b.GetProperty("world").GetInt32() &&
                rt.GetProperty("cell").GetInt32() == t.GetProperty("cell").GetInt32() && rt.GetProperty("world").GetInt32() == t.GetProperty("world").GetInt32() &&
                t.GetProperty("craftId").GetInt32() >= 0 && rt.GetProperty("craftId").GetInt32() == t.GetProperty("craftId").GetInt32() &&
                rt.GetProperty("moduleInterior").GetBoolean() && (p.DisabledBin == null || Target(s.GetProperty("disabled"), p.DisabledBin, "StorageLocker", p.DisabledBin.LowK, 0));
        }
    }

    internal sealed record Reassessment(PersistenceResults Gameplay, int? BoardedWorker, int[]? VerifiedTileWorkers, bool? BoardedWorkerSuppliedTile);

    internal static Reassessment Reassess(JsonElement record)
    {
        var plan = ReadPlan(record);
        var facts = record.GetProperty("saveReload");
        var gameplay = Evaluate(plan, facts, record.GetProperty("checkpoint"), record.GetProperty("gameBuild").GetInt32(), EvaluationVersion(plan));
        if (!plan.BoardForSupply || !facts.TryGetProperty("boarding", out var board) || !board.TryGetProperty("enteredAt", out var entered))
            return new(gameplay, null, null, null);
        int selected = board.GetProperty("worker").GetInt32();
        if (gameplay.Deliveries.Status != "passed") return new(gameplay, selected, null, null);
        var chosenTile = board.GetProperty("tileSource");
        int[] workers = gameplay.StagedTileWorkers ?? facts.GetProperty("supply").GetProperty("transfers").EnumerateArray()
            .Where(t => SelectedTileDelivery(t, chosenTile, selected, entered.GetDouble(), EvaluationVersion(plan)) &&
                (!plan.VerifyReloadedFilter || t.GetProperty("source").GetInt32() == chosenTile.GetProperty("source").GetInt32()))
            .Select(t => t.GetProperty("worker").GetInt32()).Distinct().Order().ToArray();
        return new(gameplay, selected, workers, workers.Contains(selected));
    }

    internal static SmokeVerdict CheckBoarding(JsonElement board, JsonElement reloaded, JsonElement facts, SmokeVerdict deliveries, int version = 1)
    {
        var tile = reloaded.GetProperty("tile");
        var bin = reloaded.GetProperty("bin");
        int worker = board.GetProperty("worker").GetInt32(), world = board.GetProperty("insideWorld").GetInt32();
        double entered = board.GetProperty("enteredAt").GetDouble(), start = board.GetProperty("startedAt").GetDouble();
        int expectedMembers = board.GetProperty("initialMembers").GetInt32() + (board.GetProperty("alreadyAssigned").GetBoolean() ? 0 : 1);
        string? order = SmokeEvidence.Text(board, "order");
        if (worker < 0 || board.GetProperty("outsideWorld").GetInt32() == world || board.GetProperty("enteredCell").GetInt32() < 0 ||
            board.GetProperty("tileId").GetInt32() != tile.GetProperty("id").GetInt32() || world != tile.GetProperty("world").GetInt32() ||
            board.GetProperty("craftId").GetInt32() != tile.GetProperty("craftId").GetInt32() || !board.GetProperty("groundedThroughout").GetBoolean() ||
            !double.IsFinite(start) || !double.IsFinite(entered) || start < reloaded.GetProperty("lastTime").GetDouble() || entered < start ||
            order is not ("request-crew" or "move-one") || expectedMembers < 1 || board.GetProperty("assignedMembers").GetInt32() != expectedMembers ||
            (order == "request-crew" && expectedMembers != 1))
            return new("failed", "The crew, timing or grounded craft differs from the private boarding request.");
        if (order == "request-crew" && (!facts.TryGetProperty("supplyOpportunities", out var opportunities) ||
            !opportunities.EnumerateArray().Any(o => o.GetProperty("id").GetInt32() == tile.GetProperty("id").GetInt32() &&
                o.GetProperty("world").GetInt32() == world && o.GetProperty("sameWorldDuplicants").GetInt32() == 0)))
            return new("inconclusive", "The historical crew request lacks evidence that the capsule had no other occupant.");
        if (deliveries.Status != "passed") return deliveries;
        var transfers = facts.GetProperty("supply").GetProperty("transfers").EnumerateArray().ToArray();
        foreach (var (name, target) in new[] { ("tileSource", tile), ("binSource", bin) })
        {
            if (!board.TryGetProperty(name, out var source) || !source.TryGetProperty("source", out var marked) || marked.GetInt32() < 0 ||
                source.GetProperty("id").GetInt32() != target.GetProperty("id").GetInt32() || source.GetProperty("world").GetInt32() != target.GetProperty("world").GetInt32() ||
                source.GetProperty("availableKg").GetDouble() <= 0 || source.GetProperty("kelvin").GetDouble() < target.GetProperty("lowK").GetInt32() ||
                (int)source.GetProperty("kelvin").GetDouble() >= target.GetProperty("highK").GetInt32() ||
                !transfers.Any(t => name == "tileSource" ? SelectedTileDelivery(t, source, worker, entered, version) :
                    t.GetProperty("binId").GetInt32() == target.GetProperty("id").GetInt32() && SmokeEvidence.Text(t, "element") == SmokeEvidence.Text(source, "element")))
                return new("inconclusive", "The selected material and worker could not be matched to both restored targets.");
        }
        return new("passed", version == 1 ? "One Duplicant boarded the grounded rocket and delivered the selected material to the restored tile. The restored bin also received an in-range delivery."
            : "The assigned Duplicant boarded the grounded rocket. ONI scheduled verified in-range deliveries to both restored targets.");
    }

    internal static bool SelectedTileDelivery(JsonElement transfer, JsonElement source, int boarder, double entered, int version)
    {
        int worker = transfer.GetProperty("worker").GetInt32();
        return worker >= 0 && transfer.GetProperty("binId").GetInt32() == source.GetProperty("id").GetInt32() &&
            SmokeEvidence.Text(transfer, "element") == SmokeEvidence.Text(source, "element") && transfer.GetProperty("time").GetDouble() >= entered &&
            (worker == boarder || (version >= 2 && WorkerReachedTarget(transfer, source.GetProperty("world").GetInt32(), 1)));
    }

    private static bool WorkerReachedTarget(JsonElement transfer, int targetWorld, int version)
    {
        bool hasStart = transfer.TryGetProperty("assignmentWorld", out var from);
        bool hasEnd = transfer.TryGetProperty("workerWorldAtDeposit", out var at);
        if (!hasStart && !hasEnd) return version == 0;
        return hasStart && from.ValueKind == JsonValueKind.Number && from.TryGetInt32(out int fromWorld) && fromWorld >= 0 &&
            hasEnd && at.ValueKind == JsonValueKind.Number && at.TryGetInt32(out int atWorld) && atWorld == targetWorld;
    }

    internal static SmokeVerdict CheckRestoredFilter(SaveReloadPlan plan, JsonElement boarding, JsonElement reloaded, JsonElement supply,
        HashSet<int>? stagedTileWorkers = null, int? evaluationVersion = null)
    {
        if (!supply.TryGetProperty("filterDecisions", out var decisions) || decisions.ValueKind != JsonValueKind.Array)
            return new("inconclusive", "The observer did not report native restored-filter decisions.");
        if (plan.StageRefusalPiles && decisions.EnumerateArray().Any(d => !d.TryGetProperty("eligibilityRoute", out _)))
            throw new InvalidDataException("Staged post-reload refusals require their recorded native eligibility route.");
        var nativeDecisions = decisions.EnumerateArray().Where(HasNativeEligibility).ToArray();
        var transfers = supply.GetProperty("transfers");
        var sequences = plan.StageRefusalPiles ? StagedRefusalEvidence.UniqueEventSequences(decisions, transfers) : null;
        var claimedStagedSources = new HashSet<int>();
        var positiveControls = new List<string>();
        double start = supply.GetProperty("startTime").GetDouble(), end = supply.GetProperty("endTime").GetDouble();
        double entered = boarding.GetProperty("enteredAt").GetDouble();
        var tile = reloaded.GetProperty("tile");
        int craft = tile.GetProperty("craftId").GetInt32();
        SmokeVerdict? incomplete = null;
        int guardedParcels = 0;
        if (plan.StageRefusalPiles)
        {
            if (!boarding.TryGetProperty("stagingGuardCleanup", out var cleanup) || cleanup.ValueKind != JsonValueKind.Object)
                return new("inconclusive", "The private parcel cleanup was not recorded.");
            guardedParcels = StagedRefusalEvidence.Integer(cleanup, "applied");
            int released = StagedRefusalEvidence.Integer(cleanup, "released"), gone = StagedRefusalEvidence.Integer(cleanup, "gone");
            if (guardedParcels is < 0 or > 4 || released is < 0 or > 4 || gone is < 0 or > 4 ||
                guardedParcels != released + gone || StagedRefusalEvidence.Integer(cleanup, "remaining") != 0 ||
                plan.StageRefusalProtocol >= GuardedStageProtocol && !StagedRefusalEvidence.ValidGuardCleanup(cleanup, boarding, guardedParcels, released, gone))
                return new("failed", "The temporary absorb guards for the private parcels did not reconcile at cleanup.");
        }
        foreach (var (name, target, earliest) in new[] { ("bin", reloaded.GetProperty("bin"), start), ("tile", tile, entered) })
        {
            if (!boarding.TryGetProperty(name + "Source", out var chosen) || !chosen.TryGetProperty("excluded", out var excluded) ||
                !chosen.TryGetProperty("offeredAt", out var offer))
            {
                incomplete ??= new("inconclusive", $"No distinct opposed-temperature material pair was offered to the restored {name}.");
                continue;
            }
            int world = target.GetProperty("world").GetInt32(), cell = target.GetProperty("cell").GetInt32();
            int id = target.GetProperty("id").GetInt32(), low = target.GetProperty("lowK").GetInt32(), high = target.GetProperty("highK").GetInt32();
            int source = chosen.GetProperty("source").GetInt32(), rejected = excluded.GetProperty("source").GetInt32();
            double offeredAt = offer.GetDouble(), hot = excluded.GetProperty("kelvin").GetDouble();
            string? element = SmokeEvidence.Text(chosen, "element");
            var role = new StorageBinPlan(world, id, cell, source, chosen.GetProperty("cell").GetInt32(),
                rejected, excluded.GetProperty("cell").GetInt32(), low, high, plan.ObservationSeconds, false);
            if (source < 0 || rejected < 0 || source == rejected || role.ColdCell < 0 || role.HotCell < 0 || string.IsNullOrEmpty(element) ||
                chosen.GetProperty("id").GetInt32() != id || chosen.GetProperty("world").GetInt32() != world ||
                excluded.GetProperty("world").GetInt32() != world || SmokeEvidence.Text(excluded, "element") != element ||
                !StorageBinDelivery.Allows(role, chosen.GetProperty("kelvin").GetDouble()) || !double.IsFinite(hot) || hot < 0 ||
                StorageBinDelivery.Allows(role, hot) || !Positive(chosen, "availableKg") || !Positive(excluded, "availableKg") ||
                !double.IsFinite(offeredAt) || offeredAt < earliest || offeredAt > end)
                return new("failed", $"The restored {name} material pair differs from the observed roles, bounds or interval.");
            bool hasPreparation = chosen.TryGetProperty("preparation", out var prepared);
            bool preparationMatches = SmokeEvidence.Text(chosen, "pairKind") switch
            {
                "natural" => !plan.StageRefusalPiles && !hasPreparation,
                "prepared" => !plan.StageRefusalPiles && hasPreparation && prepared.ValueKind == JsonValueKind.Object &&
                    ValidRefusalPreparation(plan, role, chosen, excluded, prepared, earliest, offeredAt),
                "staged" => plan.StageRefusalPiles && plan.PrepareRefusalPiles && hasPreparation && prepared.ValueKind == JsonValueKind.Object &&
                    StagedRefusalEvidence.ValidPreparation(role, name == "tile", chosen, excluded, prepared, earliest, offeredAt, claimedStagedSources,
                        plan.StageRefusalProtocol),
                _ => false
            };
            if (!preparationMatches)
                return new("failed", $"The private refusal split at the restored {name} does not reconcile to its source, mass and temperature.");
            if (plan.StageRefusalProtocol == CurrentStageProtocol &&
                !StagedRefusalEvidence.ValidThermalHold(plan, role, prepared, offeredAt, supply))
                return new("failed", $"The excluded {name} parcel's temperature hold differs from its permission, custody or bounded measurements.");
            if (!HasHeadroom(chosen, chosen.GetProperty("availableKg").GetDouble()))
            {
                incomplete ??= new("inconclusive", $"The restored {name} has no measured capacity beyond the included material when the pair was offered.");
                continue;
            }

            bool Matches(JsonElement row, int root) => row.GetProperty("source").GetInt32() == root &&
                SmokeEvidence.Text(row, "element") == element && row.GetProperty("world").GetInt32() == world &&
                row.GetProperty("binId").GetInt32() == id && row.GetProperty("cell").GetInt32() == cell &&
                row.TryGetProperty("filterState", out var state) && state.ValueKind == JsonValueKind.Object &&
                True(state, "settled") && True(state, "grounded") && HasHeadroom(state, 0) && state.GetProperty("craftId").GetInt32() == craft &&
                state.GetProperty("lowK").GetInt32() == low && state.GetProperty("highK").GetInt32() == high;

            var qualified = nativeDecisions.Where(d =>
                Matches(d, rejected) && d.GetProperty("time").GetDouble() >= offeredAt && d.GetProperty("time").GetDouble() <= end &&
                d.GetProperty("kelvin").GetDouble() is var kelvin && double.IsFinite(kelvin) && kelvin >= 0 &&
                !StorageBinDelivery.Allows(role, kelvin) && True(d, "originalRan") && True(d, "beforeProduct")).ToArray();
            if (qualified.Any(d => True(d, "afterProduct") || True(d, "allowed")))
                return new("failed", $"An out-of-range eligible pickup was allowed for the restored {name}.");
            var refusals = qualified.Where(d => d.GetProperty("afterProduct").ValueKind == JsonValueKind.False &&
                d.GetProperty("allowed").ValueKind == JsonValueKind.False &&
                (plan.StageRefusalProtocol < GuardedStageProtocol || StagedRefusalEvidence.Is(d, "parcelGuarded", true)) &&
                (plan.StageRefusalProtocol != CurrentStageProtocol || StagedRefusalEvidence.ValidDecisionClimate(d, role)) &&
                (sequences == null || sequences.Contains(StagedRefusalEvidence.Integer(d, "filterEventSequence")))).ToArray();
            bool refused = refusals.Length != 0;
            if (plan.HoldRefusalTemperature)
            {
                var hold = prepared.GetProperty("excludedThermalHold");
                double stoppedAt = StagedRefusalEvidence.Number(hold, "stoppedAt");
                if (refusals.Any(r => r.GetProperty("time").GetDouble() < stoppedAt))
                    return new("failed", $"The excluded {name} parcel was still held after its recorded native refusal.");
                if (SmokeEvidence.Text(hold, "stopReason") == "decision-observed" ||
                    SmokeEvidence.Text(hold, "stopReason") == "refusal-observed" && !refusals.Any(r => r.GetProperty("time").GetDouble() == stoppedAt))
                    return new("inconclusive", $"The {name} hold stopped without a matching independently observed native refusal.");
            }
            bool PhysicalPositive(JsonElement d) => StorageBinDelivery.IsPhysicalDeposit(role, d, "bounded", offeredAt, end, offeredAt) &&
                SmokeEvidence.Text(d, "assignmentPhase") == "bounded" && WorkerReachedTarget(d, world, 1) &&
                StorageBinDelivery.Allows(role, d.GetProperty("kelvin").GetDouble());
            bool supplied;
            if (sequences == null)
                supplied = transfers.EnumerateArray().Any(d => Matches(d, source) && PhysicalPositive(d));
            else
            {
                int donor = StagedRefusalEvidence.Integer(prepared, "source");
                double donorCapacity = StagedRefusalEvidence.Number(prepared, "afterKg");
                var mixed = (evaluationVersion ?? EvaluationVersion(plan)) == MixedFilterEvaluationVersion && True(prepared, "donorRegistered")
                    ? StagedMixedSupply.Read(supply, id, source, donor, donorCapacity, offeredAt, end) : null;
                double consumedParcelKg = 0, consumedDonorKg = 0, mixedKg = 0, minimumMixedParcelKg = 0, minimumMixedDonorKg = 0;
                bool parcelSupplied = false, donorSupplied = false, mixtureSupplied = false;
                var deliveredItems = new HashSet<int>();
                foreach (var deposit in transfers.EnumerateArray())
                {
                    bool parcel = Matches(deposit, source);
                    int sequence = StagedRefusalEvidence.Integer(deposit, "filterEventSequence");
                    StagedMixedSupply.Contribution? mixture = null;
                    if (mixed != null && Matches(deposit, -1)) mixed.TryGetValue(sequence, out mixture);
                    if (!parcel && mixture == null && !(True(prepared, "donorRegistered") && Matches(deposit, donor))) continue;
                    if (!PhysicalPositive(deposit)) continue;
                    if (mixed != null && mixture == null && (deposit.TryGetProperty("possibleSources", out _) ||
                        deposit.TryGetProperty("lineageAbsorbSequence", out _)))
                        return new("failed", $"The restored {name} transfer claims conflicting exact and mixed source identities.");
                    double time = deposit.GetProperty("time").GetDouble(), kg = deposit.GetProperty("kg").GetDouble();
                    if (kg > StagedRefusalEvidence.Number(deposit.GetProperty("filterState"), "freeKg") + 0.01 ||
                        !deliveredItems.Add(deposit.GetProperty("item").GetInt32()))
                        return new("failed", $"The staged {name} transfer exceeds measured headroom or repeats a deposited item.");
                    if (mixture != null)
                    {
                        mixedKg += kg;
                        minimumMixedParcelKg += mixture.MinimumParcel;
                        minimumMixedDonorKg += mixture.MinimumDonor;
                    }
                    else if (parcel) consumedParcelKg += kg; else consumedDonorKg += kg;
                    if (!sequences.Contains(sequence)) continue;
                    if (parcel) parcelSupplied = true;
                    else
                    {
                        if (!refusals.Any(r => r.GetProperty("time").GetDouble() <= time &&
                                StagedRefusalEvidence.Integer(r, "filterEventSequence") < sequence)) continue;
                        if (mixture == null) donorSupplied = true; else mixtureSupplied = true;
                    }
                    if (name == "tile") stagedTileWorkers?.Add(deposit.GetProperty("worker").GetInt32());
                }
                if (consumedParcelKg + minimumMixedParcelKg > 5.01 || consumedDonorKg + minimumMixedDonorKg > donorCapacity + 0.01 ||
                    mixedKg > 0 && consumedParcelKg + consumedDonorKg + mixedKg > donorCapacity + 5.01)
                    return new("failed", $"The staged {name} transfers exceed their measured source mass.");
                supplied = parcelSupplied || donorSupplied || mixtureSupplied;
                positiveControls.Add(name + " from " + (mixtureSupplied ? "the native mixture of the included parcel and registered donor after refusal" :
                    parcelSupplied && donorSupplied ? "the included parcel and the donor" :
                    parcelSupplied ? "the included parcel" : donorSupplied ? "the donor after native refusal" : "no verified positive source"));
            }
            if (!refused || !supplied)
                incomplete ??= new("inconclusive", $"Restored {name} controls observed: attributed refusal={refused}, traced in-range delivery={supplied}.");
        }
        if (incomplete != null)
            return plan.StageRefusalPiles && positiveControls.Count != 0
                ? new(incomplete.Status, incomplete.Reason + " In-range supplies observed for the " + string.Join(" and the ", positiveControls) + ".") : incomplete;
        if (plan.StageRefusalPiles)
        {
            if (guardedParcels != 4) return new("inconclusive", "The guard receipt did not cover all four staged private parcels.");
            return new("passed", "Both restored destinations rejected the staged out-of-range parcel. In-range Duplicant supplies reached the " +
                string.Join(" and the ", positiveControls) + ".");
        }
        return new("passed", "Both restored destinations rejected otherwise eligible out-of-range material and received a traced in-range Duplicant delivery.");
    }

    private static bool HasNativeEligibility(JsonElement decision)
    {
        // Earlier v4 records observed only the complete FetchManager decision and omitted the route.
        if (!decision.TryGetProperty("eligibilityRoute", out var route))
        {
            if (decision.TryGetProperty("loosePickup", out _) || decision.TryGetProperty("markedForMove", out _))
                throw new InvalidDataException("A pickup carrying fetch-area eligibility facts requires its recorded route.");
            return true;
        }
        if (route.ValueKind == JsonValueKind.String)
        {
            if (route.GetString() == "fetch-manager") return true;
            if (route.GetString() == "fetch-area-reach")
                return True(decision, "loosePickup") && decision.TryGetProperty("markedForMove", out var marked) &&
                    marked.ValueKind == JsonValueKind.False;
        }
        throw new InvalidDataException("Unknown native restored-filter eligibility route.");
    }

    private static bool ValidRefusalPreparation(SaveReloadPlan plan, StorageBinPlan role, JsonElement chosen, JsonElement excluded,
        JsonElement receipt, double earliest, double offeredAt)
    {
        double before = receipt.GetProperty("beforeKg").GetDouble(), remaining = receipt.GetProperty("afterKg").GetDouble(),
            split = receipt.GetProperty("splitKg").GetDouble(), time = receipt.GetProperty("time").GetDouble();
        double originalK = receipt.GetProperty("beforeK").GetDouble();
        return plan.PrepareRefusalPiles && SmokeEvidence.Text(receipt, "status") == "applied" &&
            receipt.GetProperty("source").GetInt32() == role.ColdId && receipt.GetProperty("split").GetInt32() == role.HotId &&
            receipt.GetProperty("cell").GetInt32() == role.ColdCell && role.ColdCell == role.HotCell &&
            receipt.GetProperty("world").GetInt32() == role.World &&
            double.IsFinite(time) && time >= earliest && time <= offeredAt &&
            double.IsFinite(before) && before >= 10 && double.IsFinite(remaining) && remaining > 0 && split == 5 &&
            Math.Abs(before - remaining - split) <= 0.01 && remaining == chosen.GetProperty("availableKg").GetDouble() &&
            split == excluded.GetProperty("availableKg").GetDouble() && receipt.GetProperty("reservedBefore").GetDouble() == 0 &&
            receipt.GetProperty("reservedAfter").GetDouble() == 0 && receipt.GetProperty("splitReserved").GetDouble() == 0 &&
            originalK == chosen.GetProperty("kelvin").GetDouble() && originalK == receipt.GetProperty("splitBeforeK").GetDouble() &&
            originalK == receipt.GetProperty("afterK").GetDouble() && receipt.GetProperty("splitAfterK").GetDouble() == role.HighK + 8 &&
            receipt.GetProperty("splitAfterK").GetDouble() == excluded.GetProperty("kelvin").GetDouble();
    }

    private static bool True(JsonElement row, string property) =>
        row.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool Positive(JsonElement row, string property) =>
        row.GetProperty(property).GetDouble() is var value && double.IsFinite(value) && value > 0;

    private static bool HasHeadroom(JsonElement row, double requiredKg) =>
        row.TryGetProperty("freeKg", out var capacity) && capacity.ValueKind == JsonValueKind.Number &&
        capacity.TryGetDouble(out double freeKg) && double.IsFinite(freeKg) && freeKg > requiredKg;

    private static SmokeVerdict CheckSupply(JsonElement row, JsonElement bin, JsonElement tile, int seconds, double reloadedTick, int workerWorldVersion)
    {
        if (workerWorldVersion is not (0 or 1)) throw new InvalidDataException("Unknown worker world evidence version.");
        double start = row.GetProperty("startTime").GetDouble(), end = row.GetProperty("endTime").GetDouble();
        bool lost = row.GetProperty("lost").GetBoolean(), atBin = false, atTile = false;
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < reloadedTick || end < start || end > start + seconds) throw new InvalidDataException("Invalid post-reload interval.");
        foreach (var t in row.GetProperty("transfers").EnumerateArray())
        {
            bool isBin = t.GetProperty("binId").GetInt32() == bin.GetProperty("id").GetInt32();
            var target = isBin ? bin : tile;
            int lo = target.GetProperty("lowK").GetInt32(), hi = target.GetProperty("highK").GetInt32();
            var role = new StorageBinPlan(target.GetProperty("world").GetInt32(), target.GetProperty("id").GetInt32(), target.GetProperty("cell").GetInt32(),
                0, 0, 1, 1, lo, hi, seconds, false);
            if (!StorageBinDelivery.IsPhysicalDeposit(role, t, "bounded", start, end, start) || SmokeEvidence.Text(t, "assignmentPhase") != "bounded" ||
                t.GetProperty("persistedLowK").GetInt32() != lo || t.GetProperty("effectiveHighK").GetInt32() != hi ||
                !WorkerReachedTarget(t, target.GetProperty("world").GetInt32(), workerWorldVersion) ||
                string.IsNullOrEmpty(SmokeEvidence.Text(t, "element"))) { lost = true; continue; }
            if (!StorageBinDelivery.Allows(role, t.GetProperty("kelvin").GetDouble())) return new("failed", "A Duplicant delivered outside a restored building's range.");
            if (isBin) atBin = true; else atTile = true;
        }
        return !lost && atBin && atTile ? new("passed", "Duplicants supplied both restored targets within their reloaded bounds.") :
            new("inconclusive", $"Post-reload supply observed at bin={atBin}, tile={atTile}, lost={lost}.");
    }
}
