using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Separate verdicts for native field editing, camera routing and a subsequent ordinary delivery in the same colony.</summary>
internal sealed record SideScreenResults(SmokeVerdict Editing, SmokeVerdict Keyboard, SmokeVerdict Delivery)
{
    internal SmokeVerdict Combined => new[] { Editing, Keyboard, Delivery }.FirstOrDefault(v => v.Status == "failed") ??
        new[] { Editing, Keyboard, Delivery }.FirstOrDefault(v => v.Status != "passed") ??
        new("passed", "The live temperature fields committed and cleared, the camera followed the focused and unfocused controls, and a Duplicant supplied the cleared bin.");
}

internal static class SideScreenEvidence
{
    internal const string Scenario = "temperature-side-screen";
    internal const int CurrentEvaluationVersion = 2;

    internal static SideScreenResults Evaluate(StorageBinPlan p, JsonElement facts, int world, double lastTick,
        int version = CurrentEvaluationVersion, bool replayFirstObservation = false)
    {
        p.Validate();
        if (version is not (1 or CurrentEvaluationVersion)) throw new InvalidDataException("Unknown side-screen evaluation version.");
        if (p.IsStorageTile || p.AddFallback || p.ColdControl != null || p.UsesIntermediate || p.LowK != 0 || p.HighK != 303)
            throw new InvalidDataException("A side-screen trial requires an existing ordinary bin and the declared UI control.");
        if (!facts.TryGetProperty("binId", out var id))
        {
            var missing = new SmokeVerdict("unavailable", SmokeEvidence.Text(facts, "issue") ?? "The side-screen fixture is unavailable.");
            return new(missing, missing, missing);
        }
        if (world != p.World || facts.GetProperty("world").GetInt32() != world || facts.GetProperty("cell").GetInt32() != p.Cell ||
            id.GetInt32() != p.BinId || !double.IsFinite(lastTick) || facts.GetProperty("startTime").GetDouble() < lastTick)
            throw new InvalidDataException("The observed side screen differs from the designated bin, world or session.");
        bool currentObservations = version >= 2 && !replayFirstObservation;
        if (currentObservations && (!facts.TryGetProperty("observationVersion", out var observed) || observed.GetInt32() != 2 ||
            string.IsNullOrWhiteSpace(SmokeEvidence.Text(facts, "nativeUnitSuffix"))))
            throw new InvalidDataException("The current side-screen record requires its native observation version and unit suffix.");
        return new(Editing(facts, version, currentObservations), Keyboard(facts, version, currentObservations), Delivery(p, facts, lastTick));
    }

    private static bool Flag(JsonElement e, string key) => e.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
    private static bool Focus(JsonElement f, string field, bool panel)
    {
        bool editing = field is "low" or "high";
        return Flag(f, "panel") == panel && Flag(f, "detailsOpen") == panel &&
            (!editing || SmokeEvidence.Text(f, "selected") == field) &&
            Flag(f, "lowFocused") == (field == "low") && Flag(f, "highFocused") == (field == "high") &&
            Flag(f, "lowCapture") == (field == "low") && Flag(f, "highCapture") == (field == "high");
    }

    private static SmokeVerdict Editing(JsonElement f, int version, bool currentObservations)
    {
        var (l, h, bad, suffix) = SmokeEvidence.Text(f, "unit") switch {
            "celsius" => ("10", "30", "40", "°C"), "fahrenheit" => ("50", "86", "104", "°F"), "kelvin" => ("283", "303", "313", "K"),
            _ => throw new InvalidDataException("Unknown temperature display unit.") };
        var stages = new[] { ("initial", "", "", 0, 0), ("high-first", "", h, 0, 303), ("bounded", l, h, 283, 303),
            ("invalid", bad, h, 283, 303), ("restored", l, h, 283, 303), ("low-deleted", "", h, 0, 303),
            ("both-deleted", "", "", 0, 0), ("before-button", "", h, 0, 303), ("button-cleared", "", "", 0, 0) };
        var rows = f.GetProperty("edits").EnumerateArray().ToArray();
        var keys = f.GetProperty("keys").EnumerateArray().ToArray();
        // Retail 764961's Celsius and Fahrenheit strings use U+00BA. New records also retain the game's own localized suffix.
        string? native = version >= 2 ? SmokeEvidence.Text(f, "nativeUnitSuffix") : null;
        bool UnitMatches(string? observed) => native != null ? native.Length > 0 && observed == native :
            observed == suffix || (version >= 2 && observed == suffix.Replace('°', 'º'));
        int previous = f.GetProperty("startFrame").GetInt32();
        for (int i = 0; i < stages.Length; i++)
        {
            if (i >= rows.Length) return new("inconclusive", "The live field sequence stopped before " + stages[i].Item1 + ". " + SmokeEvidence.Text(f, "issue"));
            var (name, lower, upper, lk, hk) = stages[i]; var row = rows[i];
            int frame = row.GetProperty("frame").GetInt32();
            if (SmokeEvidence.Text(row, "stage") != name || frame <= previous || !Focus(row.GetProperty("focus"), "", true) ||
                !UnitMatches(SmokeEvidence.Text(row, "lowUnit")) || SmokeEvidence.Text(row, "highUnit") != SmokeEvidence.Text(row, "lowUnit") ||
                row.GetProperty("highK").GetInt32() != hk || (hk != 0 && row.GetProperty("lowK").GetInt32() != lk) ||
                SmokeEvidence.Text(row, "highText") != upper || (SmokeEvidence.Text(row, "lowText") != lower &&
                    !(name == "invalid" && SmokeEvidence.Text(row, "lowText") == l)))
                return new("failed", "Stored limits, live field values, units, focus or frame progression differ at " + name + ".");
            if (i > 0 && i < stages.Length - 1)
            {
                string field = name is "high-first" or "both-deleted" or "before-button" ? "high" : "low";
                if (keys.Length < i) return new("inconclusive", "Missing native text-edit evidence.");
                var key = keys[i - 1];
                if (SmokeEvidence.Text(key, "stage") != name || SmokeEvidence.Text(key, "field") != field ||
                    SmokeEvidence.Text(key, "route") != "TMP_InputField.ProcessEvent" || !Focus(key.GetProperty("focus"), field, true) ||
                    key.GetProperty("frame").GetInt32() < previous || key.GetProperty("frame").GetInt32() >= frame ||
                    SmokeEvidence.Text(key, "typed") != (field == "high" ? upper : lower) || Flag(key, "delete") != name.EndsWith("-deleted", StringComparison.Ordinal))
                    return new("failed", "The observed TMP edit or Delete event differs at " + name + ".");
            }
            if (name == "invalid" && (string.IsNullOrWhiteSpace(SmokeEvidence.Text(row, "feedback")) ||
                (currentObservations && !Flag(row, "feedbackActive"))))
                return new("failed", "An invalid range produced no visible validation feedback.");
            previous = frame;
        }
        if (!Flag(f, "editingComplete") || keys.Length != 7 || rows.Length != stages.Length) return new("inconclusive", "The live field controls did not finish cleanly.");
        return new("passed", "High-first editing, a rejected draft, TMP Delete and the native Clear button preserved the expected limits and responsive frames.");
    }

    private static SmokeVerdict Keyboard(JsonElement f, int version, bool currentObservations)
    {
        var rows = f.GetProperty("camera").EnumerateArray().ToArray();
        if (rows.Length != 4 || SmokeEvidence.Text(f, "keyboardIssue") is { Length: > 0 })
            return new("inconclusive", "Camera dispatch controls were incomplete. " + SmokeEvidence.Text(f, "keyboardIssue"));
        int previous = -1; string? binding = null;
        string[] stages = ["closed", "open", "focused", "released"];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i]; bool focused = i == 2; string wanted = focused ? "high" : "";
            if (currentObservations && (!row.TryGetProperty("cameraPanningAfter", out var latch) || latch.ValueKind != JsonValueKind.False))
                return new("inconclusive", "The released camera latch was not observed.");
            string? mapped = SmokeEvidence.Text(row, "binding"); binding ??= mapped;
            if (SmokeEvidence.Text(row, "stage") != stages[i] || SmokeEvidence.Text(row, "action") != "PanRight" || string.IsNullOrWhiteSpace(mapped) || mapped != binding ||
                !Focus(row.GetProperty("focusBefore"), wanted, i != 0) || !Focus(row.GetProperty("focusHeld"), wanted, i != 0) ||
                row.GetProperty("startFrame").GetInt32() <= previous || row.GetProperty("endFrame").GetInt32() <= row.GetProperty("startFrame").GetInt32() ||
                !Flag(row, "actionReleased")) return new("inconclusive", "A camera control lacks its expected mapping, focus or release.");
            double before = row.GetProperty("beforeX").GetDouble(), held = row.GetProperty("heldX").GetDouble(), after = row.GetProperty("afterX").GetDouble();
            if (!double.IsFinite(before) || !double.IsFinite(held) || !double.IsFinite(after)) throw new InvalidDataException("Invalid camera position.");
            if (!Flag(row, "downConsumed") || !Flag(row, "upConsumed")) return new("inconclusive", "The paired Klei input events were not both consumed.");
            if (focused && (!Flag(row, "fieldDownConsumed") || !Flag(row, "fieldUpConsumed") || Flag(row, "cameraDownConsumed") ||
                    Math.Abs(held - before) > 0.01 || Math.Abs(after - before) > 0.01))
                return new("failed", "The focused temperature editor did not consume the pan gesture with a stationary camera.");
            if (!focused && (!Flag(row, "cameraDownConsumed") || held - before <= 0.01 || (version >= 2 &&
                    (!Flag(row, "cameraUpConsumed") || Flag(row, "fieldDownConsumed") || Flag(row, "fieldUpConsumed") || Flag(row, "cameraPanningAfter")))))
                return new(i == 3 && Flag(row, "fieldDownConsumed") ? "failed" : "inconclusive", "The camera did not receive and move for the " + stages[i] + " control.");
            previous = row.GetProperty("endFrame").GetInt32();
        }
        return new("passed", "The mapped pan moved the camera with the panel closed, open and released, and the focused field consumed the paired events.");
    }

    private static SmokeVerdict Delivery(StorageBinPlan p, JsonElement f, double lastTick)
    {
        if (!Flag(f, "complete") || !f.TryGetProperty("delivery", out var row)) return new("inconclusive", "No completed supply control after the UI clear. " + SmokeEvidence.Text(f, "issue"));
        double start = row.GetProperty("startTime").GetDouble(), end = row.GetProperty("endTime").GetDouble();
        var edits = f.GetProperty("edits").EnumerateArray().ToArray();
        if (edits.Length == 0 || SmokeEvidence.Text(edits[^1], "stage") != "button-cleared" || start < edits[^1].GetProperty("time").GetDouble() ||
            start < lastTick || end < start || end > start + p.PhaseSeconds || row.GetProperty("binId").GetInt32() != p.BinId || row.GetProperty("world").GetInt32() != p.World ||
            row.GetProperty("cell").GetInt32() != p.Cell || row.GetProperty("highK").GetInt32() != 0 || !Flag(row, "acceptsCeramic") || Flag(row, "lost"))
            return new("inconclusive", "The cleared-bin supply control lacks a stable target, limits or interval.");
        bool hot = false;
        foreach (var t in row.GetProperty("transfers").EnumerateArray())
        {
            if (!StorageBinDelivery.IsPhysicalDeposit(p, t, "relaxed", start, end, start) || SmokeEvidence.Text(t, "assignmentPhase") != "relaxed" ||
                t.GetProperty("effectiveHighK").GetInt32() != 0) return new("inconclusive", "A post-clear deposit lacks its native errand, mass or disabled limit.");
            if (t.GetProperty("source").GetInt32() == p.HotId && t.GetProperty("kelvin").GetDouble() >= p.HighK) hot = true;
        }
        return hot ? new("passed", "A Duplicant delivered the formerly out-of-range hot ceramic to the same bin after clearing.") :
            new("inconclusive", "No traced hot delivery reached the cleared bin.");
    }
}
