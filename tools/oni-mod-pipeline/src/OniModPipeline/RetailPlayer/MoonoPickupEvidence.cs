using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Check the native warning or tie a worker's route choice to a bounded Ceramic deposit.</summary>
internal static class MoonoPickupEvidence
{
    internal static SmokeVerdict Verify(MoonoPickupWorkspace work, JsonElement frame, string stage, string log,
        string gameSha, string productSha, string companionSha, int? savedBin)
    {
        if (SmokeEvidence.Text(frame, "error") is { Length: > 0 } error)
            throw new InvalidDataException($"Moono {stage} companion reported: {error}");
        if (SmokeEvidence.Text(frame, "stage") != stage || frame.GetProperty("gameBuild").GetInt32() != 766861 ||
            !Matches(frame, "gameSha256", gameSha) || !Matches(frame, "productSha256", productSha) ||
            !Matches(frame, "companionSha256", companionSha) ||
            !SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "productPath"), work.Product) ||
            !SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "companionPath"), work.Companion) ||
            !SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "kleiRoot"), work.KleiRoot) ||
            !SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "persistentData"), work.PersistentData))
            throw new InvalidDataException("The observed game, loaded assemblies or private paths differ from the trial inputs.");
        SmokeRuntimeIdentity.VerifyLoadout(frame, isolated: false);
        if (frame.GetProperty("activeMods").GetArrayLength() != 2)
            throw new InvalidDataException("Unexpected additional mods in the private home.");
        bool warning = stage == "warning";
        string option = warning ? "on" : "off";
        var lines = File.ReadAllLines(log);
        if (!lines.Contains($"[engine] option game tweaks {option} (the settings file): fetch-by-cell") ||
            lines.Contains("[engine] game tweak fetch-by-cell") != warning ||
            frame.GetProperty("hookPresent").GetBoolean() != warning || frame.GetProperty("disabled").GetBoolean() != warning)
            throw new InvalidDataException("Moono's effective setting, foreign pickup hook or enforcement state differs from the requested stage.");
        if (warning)
        {
            string conflict = SmokeEvidence.Text(frame, "conflict") ?? "";
            if (!conflict.Contains("FetchByCell.GroupPre", StringComparison.Ordinal) ||
                !conflict.Contains("OniMoono.Host.GameTweaks.fetch-by-cell", StringComparison.Ordinal) ||
                SmokeEvidence.Text(frame, "warningTitle") != "Delivery temperature limits are off" ||
                SmokeEvidence.Text(frame, "warningBody") != "Make a copy of your colony save before you continue. Saving over the original could erase the temperature limits you set on buildings." ||
                !frame.GetProperty("warningDismissed").GetBoolean() || !frame.GetProperty("menuResponsive").GetBoolean())
                throw new InvalidDataException("The pickup conflict, save guidance, dismissal or subsequent menu response was not established.");
            var capture = new FileInfo(Path.Combine(Path.GetDirectoryName(log)!, "warning-1800.png"));
            return VerifyCapture(frame, capture.Exists && capture.Length > 0);
        }
        return VerifyDelivery(frame, savedBin);
    }

    internal static SmokeVerdict VerifyCapture(JsonElement frame, bool captured) =>
        captured && Id(frame, "warningFirstFrame") < 1800 && Id(frame, "warningLastFrame") > 1800
            ? new("passed", "The foreground warning remained visible across the frame 1800 capture.")
            : new("inconclusive", "The warning was not confirmed across the frame 1800 capture.");

    private static bool Matches(JsonElement frame, string key, string expected) =>
        string.Equals(SmokeEvidence.Text(frame, key), expected, StringComparison.OrdinalIgnoreCase);

    internal static SmokeVerdict VerifyDelivery(JsonElement frame, int? savedBin)
    {
        var plan = frame.GetProperty("plan").Deserialize<StorageBinPlan>(RetailPlayerJson.Options)
            ?? throw new InvalidDataException("Missing pickup plan.");
        plan.Validate();
        if (plan.Cell != 137495 || plan.LowK != 250 || plan.HighK != 295 || plan.PhaseSeconds != 90 ||
            plan.EnableCeramic == savedBin.HasValue ||
            plan.IsStorageTile || plan.AddFallback || (savedBin.HasValue && savedBin != plan.BinId))
            throw new InvalidDataException("The copied colony's bin or requested bounds differ from the trial.");
        var inventory = frame.GetProperty("inventory");
        var bin = inventory.GetProperty("binExamples").EnumerateArray().Single(b => Id(b, "cell") == plan.Cell);
        if (Id(inventory, "world") != plan.World || !StorageBinFixtureEvidence.IsStandardBin(bin, plan.World) ||
            Id(bin, "id") != plan.BinId || (savedBin.HasValue && (!bin.GetProperty("acceptsCeramic").GetBoolean() ||
                Id(bin, "lowK") != plan.LowK || Id(bin, "highK") != plan.HighK)))
            throw new InvalidDataException("The initial inventory did not establish the bin and its persisted bounds before edits.");
        var hot = inventory.GetProperty("hottest");
        var cold = inventory.GetProperty("coldest");
        if (Id(hot, "id") != plan.HotId || Id(hot, "cell") != plan.HotCell ||
            Id(cold, "id") != plan.ColdId || Id(cold, "cell") != plan.ColdCell || plan.ColdCell == plan.HotCell ||
            Number(hot, "kg") <= 0 || Number(cold, "kg") <= 0 || Number(hot, "kelvin") < plan.HighK ||
            !StorageBinDelivery.Allows(plan, Number(cold, "kelvin")))
            throw new InvalidDataException("Expected two available ceramic piles on opposite sides of the saved cutoff.");

        var row = frame.GetProperty("observations");
        double start = Number(row, "startTime"), end = Number(row, "endTime");
        var bounded = StorageBinDelivery.EvaluateBounded(plan, row, start);
        if (bounded.Status != "passed")
            return bounded.Status == "unavailable" ? new("inconclusive", bounded.Reason) : bounded;
        if (start < Number(inventory, "time") || end > start + plan.PhaseSeconds)
            throw new InvalidDataException("The bounded observations were incomplete or differ from the selected bin and limits.");

        var choices = row.GetProperty("choices").EnumerateArray().ToArray();
        if (choices.Any(c => Id(c, "selected") != plan.ColdId ||
            Id(c, "hotId") != plan.HotId || Id(c, "coldId") != plan.ColdId))
            throw new InvalidDataException("Contradictory pickup choices.");
        bool matched = false;
        foreach (var deposit in row.GetProperty("transfers").EnumerateArray())
        {
            if (SmokeEvidence.Text(deposit, "assignmentPhase") != "bounded" || Id(deposit, "source") != plan.ColdId)
                throw new InvalidDataException("An unexpected or unattributed Ceramic delivery reached the bounded bin.");
            matched |= choices.Any(c => Id(c, "worker") == Id(deposit, "worker") && Id(c, "chore") == Id(deposit, "chore") &&
                Number(c, "time") == Number(deposit, "choreStart") && c.GetProperty("hotRefusedAtAssignment").GetBoolean() &&
                StorageBinDelivery.HasHotRefusal(plan, row, start, Number(c, "time"), relaxed: false) &&
                Number(c, "hotUnreservedKg") > 0 &&
                Id(c, "hotPriority") == Id(c, "coldPriority") && Id(c, "hotTagBitsHash") == Id(c, "coldTagBitsHash") &&
                Number(c, "hotKg") > 0 && Number(c, "coldKg") > 0 && Number(c, "hotK") >= plan.HighK &&
                StorageBinDelivery.Allows(plan, Number(c, "coldK")) &&
                Number(c, "hotCost") >= 0 && Number(c, "hotCost") < Number(c, "coldCost"));
        }
        return matched
            ? new("passed", "A Duplicant delivered eligible Ceramic over a nearer, available hot pile with matching tags and priority.")
            : new("inconclusive", "No deposit matched an assignment with a nearer, available hot pile, matching tags and priority, and a recorded rejection by assignment time.");
    }

    private static int Id(JsonElement item, string key) => item.GetProperty(key).GetInt32();

    private static double Number(JsonElement item, string key)
    {
        double value = item.GetProperty(key).GetDouble();
        return double.IsFinite(value) ? value : throw new InvalidDataException("Non-finite measurement for " + key);
    }
}
