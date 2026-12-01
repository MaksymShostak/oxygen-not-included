using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Producer-marked roles and the two different colonies explicitly selected for a native round trip.</summary>
internal sealed record SavedRole(int Id, float X, float Y, bool Stored, int? LowK, int? HighK)
{
    internal static SavedRole From(SaveFixtureInspector.StoredTarget t) => new(t.SavedId!.Value, t.X, t.Y, t.HasStoredLimit, t.LowK, t.HighK);
}
internal sealed record SaveReloadPlan(string Kind, int SourceBuild, string SourceHash, string Colony, string SentinelColony, string SentinelHash,
    SavedRole Bin, SavedRole[] Tiles, SavedRole? DisabledBin, int ObservationSeconds, bool AllowSavedModNotice = false, int HistoryProtocol = 0, bool BoardForSupply = false)
{
    internal string? ProducerBuildMismatch(int gameBuild) => Kind == "current" && SourceBuild != gameBuild
        ? $"The current fixture was produced by ONI build {SourceBuild}, but the running player is build {gameBuild}."
        : null;

    internal void Validate()
    {
        bool Hash(string s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);
        if ((BoardForSupply && (HistoryProtocol != 2 || Tiles?.Length != 1)) || HistoryProtocol is not (0 or 2) || Kind is not ("legacy" or "current") || SourceBuild <= 0 || (Kind == "legacy") != (SourceBuild < 764025) ||
            !Hash(SourceHash) || !Hash(Colony) || !Hash(SentinelColony) || !Hash(SentinelHash) || SourceHash == SentinelHash || Colony == SentinelColony || ObservationSeconds <= 0 ||
            Tiles == null || Tiles.Length is < 1 or > 16 || Bin == null || !Bin.Stored || Bin.LowK == null || Bin.HighK == null)
            throw new InvalidDataException("A verified named bin, tile and different intervening colony are required for save qualification.");
        var roles = Tiles.Append(Bin).Concat(DisabledBin == null ? [] : new[] { DisabledBin }).ToArray();
        if (roles.Any(t => t == null || t.Id < 0 || !float.IsFinite(t.X) || !float.IsFinite(t.Y) ||
                (t.Stored ? t.LowK is not (>= 0 and <= 10000) || t.HighK is not (>= 0 and <= 10000) : t.LowK != null || t.HighK != null)) ||
            roles.Select(t => t.Id).Distinct().Count() != roles.Length || (DisabledBin != null && DisabledBin.HighK != 0))
            throw new InvalidDataException("Invalid or ambiguous producer-recorded storage roles.");
    }
}

internal sealed record SaveReloadSelection(string Kind, int BinId, int? TileId, string SentinelPath, string SentinelHash, int Seconds, bool AllowSavedModNotice = false, bool BoardForSupply = false)
{
    internal SaveReloadPlan Read(RetailPlayerInputs inputs, CancellationToken token)
    {
        if (BoardForSupply && TileId == null) throw new InvalidDataException("A private boarding order requires an explicitly selected --tile-id.");
        SmokeWorkspace.CheckPath(SentinelPath);
        var source = SaveFixtureInspector.Read(inputs.Fixture.Path, inputs.Fixture.Sha256, token);
        var sentinel = SaveFixtureInspector.Read(SentinelPath, SentinelHash, token);
        var bin = source.Targets.SingleOrDefault(r => r.Prefab == "StorageLocker" && r.SavedId == BinId && r.HasStoredLimit && r.LowK != null && r.HighK != null)
            ?? throw new InvalidDataException("The selected bin lacks producer-recorded bounds.");
        if (sentinel.Targets.Any(r => r.Prefab == "StorageLocker" && r.SavedId == BinId)) throw new InvalidDataException("The intervening colony also contains the marked bin identity.");
        var tiles = source.Targets.Where(r => r.Prefab == "StorageTile" && r.SavedId >= 0 && (TileId == null || r.SavedId == TileId) &&
            (!r.HasStoredLimit || (r.LowK != null && r.HighK != null))).Select(SavedRole.From).ToArray();
        var disabled = source.Targets.FirstOrDefault(r => r.Prefab == "StorageLocker" && r.SavedId >= 0 && r.SavedId != BinId && r.LowK != null && r.HighK == 0);
        var plan = new SaveReloadPlan(Kind, source.Build, source.Sha256, source.ColonyIdentitySha256, sentinel.ColonyIdentitySha256, sentinel.Sha256,
            SavedRole.From(bin), tiles, disabled == null ? null : SavedRole.From(disabled), Seconds, AllowSavedModNotice, 2, BoardForSupply);
        plan.Validate();
        return plan;
    }
}

internal sealed record PersistenceResults(SmokeVerdict FirstLoad, SmokeVerdict RoundTrip, SmokeVerdict Deliveries)
{
    internal SmokeVerdict Combined => new[] { FirstLoad, RoundTrip, Deliveries }.FirstOrDefault(v => v.Status == "failed") ??
        new[] { FirstLoad, RoundTrip, Deliveries }.FirstOrDefault(v => v.Status != "passed") ??
        new("passed", "Producer values, a distinct intervening colony, restored building limits and subsequent deliveries were observed.");
}

internal static class SaveReloadEvidence
{
    internal const string Scenario = "save-load-temperature-limits";
    internal const int CurrentEvaluationVersion = 3;

    internal static JsonElement Checkpoint(SaveReloadPlan p, string file, JsonElement facts, CancellationToken token)
    {
        var inv = SaveFixtureInspector.Read(file, facts.GetProperty("checkpointSha256").GetString()!, token);
        int tile = facts.GetProperty("before").GetProperty("tile").GetProperty("id").GetInt32();
        var retained = inv.Targets.Where(r => r.SavedId == p.Bin.Id || r.SavedId == tile || (p.DisabledBin != null && r.SavedId == p.DisabledBin.Id)).ToArray();
        return JsonSerializer.SerializeToElement(new { inv.Build, inv.Sha256, inv.Bytes, inv.ColonyIdentitySha256, targets = retained }, StorageBinDelivery.Wire);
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
        if (version is not (1 or 2 or CurrentEvaluationVersion)) throw new InvalidDataException("Unknown save qualification evaluation version.");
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
        return new(first, trip, delivery);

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
        var plan = record.GetProperty("savePlan").Deserialize<SaveReloadPlan>(StorageBinDelivery.Wire) ?? throw new InvalidDataException("Missing save roles.");
        var facts = record.GetProperty("saveReload");
        var gameplay = Evaluate(plan, facts, record.GetProperty("checkpoint"), record.GetProperty("gameBuild").GetInt32(), CurrentEvaluationVersion);
        if (!plan.BoardForSupply || !facts.TryGetProperty("boarding", out var board) || !board.TryGetProperty("enteredAt", out var entered))
            return new(gameplay, null, null, null);
        int selected = board.GetProperty("worker").GetInt32();
        if (gameplay.Deliveries.Status != "passed") return new(gameplay, selected, null, null);
        var chosenTile = board.GetProperty("tileSource");
        int[] workers = facts.GetProperty("supply").GetProperty("transfers").EnumerateArray()
            .Where(t => SelectedTileDelivery(t, chosenTile, selected, entered.GetDouble(), CurrentEvaluationVersion))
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
