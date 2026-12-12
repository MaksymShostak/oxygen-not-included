using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One of two fresh processes sharing the same ceramic construction fixture.</summary>
internal sealed record ConstructionPlan(string ComparisonId, bool Enabled, int World, int Cell, int ColdId, int ColdCell,
    int MiddleId, int MiddleCell, int HotId, int HotCell, int PhaseSeconds)
{
    internal const int Minimum = 223, Maximum = 318;

    internal void Validate()
    {
        if (!Guid.TryParseExact(ComparisonId, "N", out _) || PhaseSeconds <= 0 ||
            new[] { World, Cell, ColdId, ColdCell, MiddleId, MiddleCell, HotId, HotCell }.Any(n => n < 0) ||
            new[] { ColdId, MiddleId, HotId }.Distinct().Count() != 3 || new[] { Cell, ColdCell, MiddleCell, HotCell }.Distinct().Count() != 4)
            throw new InvalidDataException("Invalid construction comparison identity, cells, sources or deadline.");
    }
}

internal sealed record ConstructionSelection(string ComparisonId, bool Enabled, string InventoryPath, int Cell, int PhaseSeconds)
{
    internal async Task<(ConstructionPlan Plan, string InventoryAttempt)> ReadAsync(RetailPlayerInputs inputs, SmokeWorkspace workspace,
        string companionSha, CancellationToken token)
    {
        var record = await StorageBinFixtureEvidence.ReadVerifiedAsync(InventoryPath, inputs, workspace, companionSha, token).ConfigureAwait(false);
        var facts = record.GetProperty("storageBinFixture");
        var piles = facts.GetProperty("ceramicExamples").EnumerateArray().OrderBy(p => p.GetProperty("kelvin").GetDouble()).ToArray();
        if (facts.GetProperty("suggestedTileCell").GetInt32() != Cell || facts.GetProperty("liveDuplicants").GetInt32() < 1 ||
            facts.GetProperty("looseCeramicStacks").GetInt32() != 3 || piles.Length != 3 || piles.Any(p => p.GetProperty("kg").GetDouble() != 1000) ||
            !ConstructionDelivery.Allowed(piles[0].GetProperty("kelvin").GetDouble()) || !ConstructionDelivery.Allowed(piles[1].GetProperty("kelvin").GetDouble()) ||
            piles[2].GetProperty("kelvin").GetDouble() < ConstructionPlan.Maximum)
            throw new InvalidDataException("Select the measured empty site and three 1,000 kg ceramic piles, two inside the startup bounds and one hot.");
        var plan = new ConstructionPlan(ComparisonId, Enabled, facts.GetProperty("world").GetInt32(), Cell,
            piles[0].GetProperty("id").GetInt32(), piles[0].GetProperty("cell").GetInt32(), piles[1].GetProperty("id").GetInt32(),
            piles[1].GetProperty("cell").GetInt32(), piles[2].GetProperty("id").GetInt32(), piles[2].GetProperty("cell").GetInt32(), PhaseSeconds);
        plan.Validate();
        return (plan, record.GetProperty("attemptId").GetString()!);
    }
}

/// <summary>Evaluate actual ONI deliveries to the identified blueprint, then compare two independently reconciled arms.</summary>
internal static class ConstructionDelivery
{
    internal const string Scenario = "construction-temperature-filter";
    internal const int DirectSourceEvaluationVersion = 2;
    internal const int MixedSourceEvaluationVersion = 3;
    internal const int SubsetMassEvaluationVersion = 4;
    internal const int CurrentEvaluationVersion = SubsetMassEvaluationVersion;
    internal static bool Allowed(double k) => double.IsFinite(k) && Math.Truncate(k) >= ConstructionPlan.Minimum && Math.Truncate(k) < ConstructionPlan.Maximum;

    internal static bool SettingsMatch(ConstructionPlan p, JsonElement settings)
    {
        bool Match(JsonElement s) => s.GetProperty("enabled").GetBoolean() == p.Enabled &&
            s.GetProperty("lowK").GetInt32() == ConstructionPlan.Minimum && s.GetProperty("highK").GetInt32() == ConstructionPlan.Maximum;
        return Match(settings.GetProperty("runtime")) && Match(settings.GetProperty("saved")) && settings.GetProperty("currentSchema").GetBoolean();
    }

    private static bool Target(ConstructionPlan p, JsonElement s, int id) => s.GetProperty("siteId").GetInt32() == id &&
        s.GetProperty("cell").GetInt32() == p.Cell && s.GetProperty("world").GetInt32() == p.World &&
        SmokeEvidence.Text(s, "definition") == "InsulationTile" && SmokeEvidence.Text(s, "selectedTag") == "Ceramic" &&
        s.GetProperty("recipeKg").GetDouble() == 400 && s.GetProperty("constructable").GetBoolean() &&
        s.GetProperty("highK").GetInt32() == (p.Enabled ? ConstructionPlan.Maximum : 0) &&
        (!p.Enabled || s.GetProperty("lowK").GetInt32() == ConstructionPlan.Minimum);

    internal static SmokeVerdict Evaluate(ConstructionPlan p, JsonElement startup, JsonElement row, int world, double lastTick, int version = CurrentEvaluationVersion)
    {
        p.Validate();
        if (version is < 1 or > CurrentEvaluationVersion) throw new InvalidDataException("Unknown construction evaluation version.");
        if (row.TryGetProperty("cleanupFailed", out var cleanup) && cleanup.ValueKind == JsonValueKind.True)
            return new("failed", "The construction observers did not detach.");
        if (!SettingsMatch(p, startup)) return new("inconclusive", "The process did not load the expected construction settings, or a restart is pending.");
        if (!row.GetProperty("ready").GetBoolean()) return new("unavailable", SmokeEvidence.Text(row, "reason") ?? "Construction fixture unavailable.");
        var setup = row.GetProperty("setup");
        if (!SettingsMatch(p, setup.GetProperty("settings"))) return new("inconclusive", "Saved and effective construction settings differ at placement.");
        int id = setup.GetProperty("site").GetProperty("siteId").GetInt32();
        double start = row.GetProperty("startTime").GetDouble(), end = row.GetProperty("endTime").GetDouble();
        if (id < 0 || p.World != world || !double.IsFinite(lastTick) || !double.IsFinite(start) || !double.IsFinite(end) || start < lastTick || end < start || end > start + p.PhaseSeconds ||
            SmokeEvidence.Text(setup, "selectedBlueprint") != "InsulationTile" || setup.GetProperty("initialSiteKg").GetDouble() != 0 ||
            !setup.GetProperty("nativeTryPlace").GetBoolean() || !Target(p, setup.GetProperty("site"), id))
            return new("failed", "The construction site, selected ingredient, inherited limits or observation window differs from the plan.");
        if (!Prepared(setup, p, lastTick, start))
            return new("failed", "The loose ceramic sources or their measured preparations differ from the construction fixture.");
        var target = new StorageBinPlan(p.World, id, p.Cell, p.ColdId, p.ColdCell, p.HotId, p.HotCell,
            ConstructionPlan.Minimum, ConstructionPlan.Maximum, p.PhaseSeconds, false);
        string phase = p.Enabled ? "bounded" : "relaxed";
        var workers = setup.GetProperty("workers").EnumerateArray().Select(w => w.GetInt32()).ToHashSet();
        var priority = setup.GetProperty("site").GetProperty("priority");
        bool SameSite(JsonElement s) => Target(p, s, id) && JsonElement.DeepEquals(priority, s.GetProperty("priority"));
        bool refused = row.GetProperty("decisions").EnumerateArray().Any(d =>
            d.GetProperty("time").GetDouble() >= start && d.GetProperty("time").GetDouble() <= end &&
            d.GetProperty("source").GetInt32() == p.HotId && d.GetProperty("kelvin").GetDouble() >= ConstructionPlan.Maximum &&
            d.GetProperty("binId").GetInt32() == id && d.GetProperty("cell").GetInt32() == p.Cell && d.GetProperty("world").GetInt32() == p.World &&
            d.GetProperty("originalRan").GetBoolean() && d.GetProperty("beforeProduct").GetBoolean() && !d.GetProperty("afterProduct").GetBoolean() &&
            !d.GetProperty("allowed").GetBoolean() && SameSite(d.GetProperty("constructionSite")));
        bool lost = row.GetProperty("lost").GetBoolean();
        double cold = 0, middle = 0, hot = 0, total = 0;
        double mixedCold = 0, mixedHotTemperatureKg = 0, previousMass = 0, previousTime = start;
        double hotWithOnlyColdKg = 0, hotWithOnlyMiddleKg = 0;
        var depositedItems = new HashSet<int>();
        foreach (var t in row.GetProperty("transfers").EnumerateArray())
        {
            if (!StorageBinDelivery.IsPhysicalDeposit(target, t, phase, start, end, start) || SmokeEvidence.Text(t, "assignmentPhase") != phase ||
                !workers.Contains(t.GetProperty("worker").GetInt32()) || !SameSite(t.GetProperty("constructionSite"))) { lost = true; continue; }
            if (version >= MixedSourceEvaluationVersion && SmokeEvidence.Text(t, "element") != "Ceramic") { lost = true; continue; }
            int source = t.GetProperty("source").GetInt32();
            double k = t.GetProperty("kelvin").GetDouble(), kg = t.GetProperty("kg").GetDouble();
            total += kg;
            if (p.Enabled && !Allowed(k)) return new("failed", "A Duplicant delivered out-of-range ceramic to the temperature-limited construction site.");
            if (version >= MixedSourceEvaluationVersion)
            {
                double before = t.GetProperty("beforeKg").GetDouble(), after = t.GetProperty("afterKg").GetDouble();
                double time = t.GetProperty("time").GetDouble();
                // Only disjoint physical additions to this initially empty 400 kg site can support a mass bound.
                if (before != previousMass || time < previousTime || after > 400.04 ||
                    !depositedItems.Add(t.GetProperty("item").GetInt32())) lost = true;
                previousMass = after;
                previousTime = time;
                if (t.TryGetProperty("possibleSources", out var roots))
                {
                    var known = KnownMixedRoots(p, roots);
                    if (source != -1 || known == null || p.Enabled && known.Contains(p.HotId))
                        lost = true;
                    else if (!known.Contains(p.HotId))
                    {
                        if (!Allowed(k)) lost = true;
                        else mixedCold += kg;
                    }
                    else if (k >= ConstructionPlan.Maximum)
                    {
                        double observedKg = Math.Min(kg, after - before);
                        mixedHotTemperatureKg += observedKg;
                        if (version >= SubsetMassEvaluationVersion && known.Count == 2)
                        {
                            if (known.Contains(p.ColdId)) hotWithOnlyColdKg += observedKg;
                            else hotWithOnlyMiddleKg += observedKg;
                        }
                    }
                    continue;
                }
            }
            if (source == p.ColdId && Allowed(k)) cold += kg;
            else if (source == p.MiddleId && Allowed(k)) middle += kg;
            else if (source == p.HotId && k >= ConstructionPlan.Maximum) hot += kg;
            // A native deposit from mixed or unknown lineage still counts against site demand.
            // It earns neither positive control. A forbidden temperature fails regardless of its source.
            else if (source != -1 || version == 1) lost = true;
        }
        if (lost || cold > 100.01 || middle > 100.01 || hot > 1000.01 || total > 400.04 || (version >= 2 && p.Enabled && total > 200.02) ||
            mixedCold > 0 && (cold + middle + mixedCold > 200 || p.Enabled && (total > 200 || previousMass > 200)))
            return new("inconclusive", "The construction supplies could not be reconciled to their marked piles and site demand.");
        if (p.Enabled && end >= start + p.PhaseSeconds && cold + middle + mixedCold > 0 && refused)
            return new("passed", "A Duplicant supplied allowed ceramic and the product rejected the otherwise eligible hot source at the blueprint.");
        if (!p.Enabled && hot > 0)
            return new("passed", "A Duplicant delivered ceramic from the designated hot source to the ordinary construction site.");
        // Even allowing the existing 0.01 kg tolerance for each prepared in-range pile, this subset had to contain hot-root material.
        if (!p.Enabled && mixedHotTemperatureKg > 200.02)
            return new("passed", "Hot-temperature deliveries from the marked roots exceeded the combined mass of both in-range piles.");
        if (!p.Enabled && (hotWithOnlyColdKg > 100.01 || hotWithOnlyMiddleKg > 100.01))
            return new("passed", "Hot-temperature deliveries from the same two marked roots exceeded the mass of their one possible in-range pile.");
        return new("inconclusive", "The required construction transfer or native hot-source refusal was not observed.");
    }

    private static bool Prepared(JsonElement setup, ConstructionPlan p, double earliest, double start)
    {
        var piles = setup.GetProperty("piles").EnumerateArray().ToArray();
        if (piles.Length != 3) return false;
        foreach (var (id, cell, kg) in new[] { (p.ColdId, p.ColdCell, 100), (p.MiddleId, p.MiddleCell, 100), (p.HotId, p.HotCell, 1000) })
        {
            var match = piles.Where(s => s.GetProperty("source").GetInt32() == id).ToArray();
            if (match.Length != 1) return false;
            var s = match[0]; double k = s.GetProperty("kelvin").GetDouble(), time = s.GetProperty("time").GetDouble();
            if (s.GetProperty("world").GetInt32() != p.World || s.GetProperty("cell").GetInt32() != cell ||
                s.GetProperty("beforeKg").GetDouble() != 1000 || s.GetProperty("afterKg").GetDouble() != kg ||
                s.GetProperty("reservedBefore").GetDouble() != 0 || s.GetProperty("reservedAfter").GetDouble() != 0 ||
                s.GetProperty("unreservedBeforeKg").GetDouble() != 1000 || s.GetProperty("unreservedAfterKg").GetDouble() != kg ||
                !double.IsFinite(time) || time < earliest || time > start || !double.IsFinite(k) ||
                (id == p.HotId ? k < ConstructionPlan.Maximum : !Allowed(k)) ||
                SmokeEvidence.Text(s, "status") != (id == p.HotId ? "observed" : "applied")) return false;
        }
        return true;
    }

    private static HashSet<int>? KnownMixedRoots(ConstructionPlan plan, JsonElement roots)
    {
        if (roots.ValueKind != JsonValueKind.Array || roots.GetArrayLength() is < 2 or > 3) return null;
        var unique = new HashSet<int>();
        foreach (var value in roots.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int id) || !unique.Add(id) ||
                id != plan.ColdId && id != plan.MiddleId && id != plan.HotId) return null;
        }
        return unique;
    }

    internal static int ReassessmentVersion(JsonElement record) =>
        record.TryGetProperty("constructionEvaluationVersion", out var recordedVersion) &&
            recordedVersion.GetInt32() is >= MixedSourceEvaluationVersion and <= CurrentEvaluationVersion
            ? CurrentEvaluationVersion : DirectSourceEvaluationVersion;

    internal static SmokeVerdict Reassess(JsonElement record)
    {
        var recorded = new SmokeVerdict(record.GetProperty("status").GetString()!, record.GetProperty("reason").GetString()!);
        if (recorded.Status == "failed" || SmokeEvidence.Text(record, "phase") != "complete" ||
            !record.TryGetProperty("construction", out var row) || row.ValueKind != JsonValueKind.Object) return recorded;
        return RetailTerminalEvidence.Read(record).Evaluate(ReassessGameplay(record));
    }

    internal static SmokeVerdict ReassessGameplay(JsonElement record)
    {
        var p = record.GetProperty("constructionPlan").Deserialize<ConstructionPlan>(RetailPlayerJson.Options) ?? throw new InvalidDataException("Missing construction plan.");
        return Evaluate(p, record.GetProperty("constructionStartup"), record.GetProperty("construction"), record.GetProperty("lastWorld").GetInt32(),
            record.GetProperty("lastTime").GetDouble(), ReassessmentVersion(record));
    }

    internal static SmokeVerdict Compare(JsonElement enabled, JsonElement disabled, SmokeVerdict onVerdict, SmokeVerdict offVerdict)
    {
        RequireMatchingInputs(enabled, disabled);
        if (onVerdict.Status == "failed") return onVerdict;
        if (offVerdict.Status == "failed") return offVerdict;
        if (onVerdict.Status != "passed" || offVerdict.Status != "passed")
            return new("inconclusive", "Both independent construction arms must complete with their required controls.");
        RequireMatchingNativeSetup(enabled, disabled);
        return new("passed", "The enabled construction limit admitted an in-range delivery and rejected the hot source. A second process delivered that hot source with the option off.");
    }

    internal static void RequireMatchingInputs(JsonElement enabled, JsonElement disabled)
    {
        ConstructionPlan Plan(JsonElement record) => record.GetProperty("constructionPlan").Deserialize<ConstructionPlan>(RetailPlayerJson.Options)
            ?? throw new InvalidDataException("Missing construction arm.");
        var on = Plan(enabled); var off = Plan(disabled);
        if (!on.Enabled || off.Enabled || (on with { Enabled = false }) != off)
            throw new InvalidDataException("Select enabled and disabled arms of the same construction comparison and fixture.");
        foreach (string field in new[] { "candidateDigest", "candidateRunId", "fixtureSha256", "inventoryAttemptId",
            "expectedGameSha256", "expectedCompanionSha256", "expectedProductSha256", "launchMode", "playerMode", "profileScope" })
            if (!JsonElement.DeepEquals(enabled.GetProperty(field), disabled.GetProperty(field))) throw new InvalidDataException("Different construction controls: " + field);
        if (SmokeEvidence.Text(enabled, "runId") == SmokeEvidence.Text(disabled, "runId") ||
            SmokeEvidence.Text(enabled, "attemptId") == SmokeEvidence.Text(disabled, "attemptId"))
            throw new InvalidDataException("Construction controls must come from distinct runs, attempts and player processes.");
    }

    internal static void RequireMatchingNativeSetup(JsonElement enabled, JsonElement disabled)
    {
        foreach (string field in new[] { "gameBuild", "observedGameSha256", "activeMods", "activeDlc" })
            if (!JsonElement.DeepEquals(enabled.GetProperty(field), disabled.GetProperty(field))) throw new InvalidDataException("Different construction loadout: " + field);
        if (enabled.GetProperty("processId").GetInt32() == disabled.GetProperty("processId").GetInt32() &&
            enabled.GetProperty("processStartedUtc").GetDateTimeOffset() == disabled.GetProperty("processStartedUtc").GetDateTimeOffset())
            throw new InvalidDataException("The same player process supplied both construction arms.");
        var a = enabled.GetProperty("construction").GetProperty("setup").GetProperty("site");
        var b = disabled.GetProperty("construction").GetProperty("setup").GetProperty("site");
        if (!JsonElement.DeepEquals(a.GetProperty("priority"), b.GetProperty("priority")) ||
            !JsonElement.DeepEquals(enabled.GetProperty("construction").GetProperty("setup").GetProperty("workers"),
                disabled.GetProperty("construction").GetProperty("setup").GetProperty("workers")))
            throw new InvalidDataException("Different native blueprint priorities or fixture Duplicants.");
    }
}
