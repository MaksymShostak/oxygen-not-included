using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SideScreenEvidenceTests
{
    [Test]
    [Arguments("complete", "passed", "passed", "passed")]
    [Arguments("bad-high-first", "failed", "passed", "passed")]
    [Arguments("invalid-applied", "failed", "passed", "passed")]
    [Arguments("unfocused-edit", "failed", "passed", "passed")]
    [Arguments("missing-delete", "failed", "passed", "passed")]
    [Arguments("camera-leak", "passed", "failed", "passed")]
    [Arguments("no-camera-control", "passed", "inconclusive", "passed")]
    [Arguments("missing-dispatch", "passed", "inconclusive", "passed")]
    [Arguments("wrong-source", "passed", "passed", "inconclusive")]
    [Arguments("wrong-destination", "passed", "passed", "inconclusive")]
    [Arguments("retail-celsius-suffix", "passed", "passed", "passed")]
    [Arguments("wrong-unit", "failed", "passed", "passed")]
    [Arguments("hidden-warning", "failed", "passed", "passed")]
    [Arguments("swallowed-camera-release", "passed", "inconclusive", "passed")]
    [Arguments("unobserved-latch", "passed", "inconclusive", "passed")]
    public async Task Evaluate_KeepsFieldCameraAndPhysicalSupplyEvidenceIndependent(string trial, string e, string k, string d)
    {
        var p = new StorageBinPlan(0, 40, 301, 11, 298, 12, 299, 0, 303, 45, true);
        object Focus(bool panel, string field = "") => new { panel, detailsOpen = panel, selected = field, lowFocused = field == "low",
            highFocused = field == "high", lowCapture = field == "low", highCapture = field == "high" };
        var stages = new[] { ("initial", "", "", 0, 0), ("high-first", "", "30", 0, 303), ("bounded", "10", "30", 283, 303),
            ("invalid", "40", "30", 283, 303), ("restored", "10", "30", 283, 303), ("low-deleted", "", "30", 0, 303),
            ("both-deleted", "", "", 0, 0), ("before-button", "", "30", 0, 303), ("button-cleared", "", "", 0, 0) };
        var edits = stages.Select((s, i) => new { stage = s.Item1, lowText = s.Item2, highText = s.Item3,
            lowK = trial == "invalid-applied" && i == 3 ? 313 : s.Item4, highK = trial == "bad-high-first" && i == 1 ? 0 : s.Item5,
            frame = 10 + i * 4, time = 20 + i, lowUnit = trial == "wrong-unit" ? "ºF" : trial == "retail-celsius-suffix" ? "ºC" : "°C",
            highUnit = trial == "retail-celsius-suffix" ? "ºC" : "°C", feedback = i == 3 ? "Invalid range" : "",
            feedbackActive = i == 3 && trial != "hidden-warning", focus = Focus(true) }).ToArray();
        var keys = edits.Skip(1).Take(7).Select(row =>
        {
            string field = row.stage is "high-first" or "both-deleted" or "before-button" ? "high" : "low";
            return new { row.stage, field, typed = field == "low" ? row.lowText : row.highText, route = "TMP_InputField.ProcessEvent", frame = row.frame - 1,
                delete = trial != "missing-delete" && row.stage.EndsWith("-deleted", StringComparison.Ordinal), focus = Focus(true, trial == "unfocused-edit" ? "" : field) };
        });
        var camera = new[] { "closed", "open", "focused", "released" }.Select((stage, i) => new { stage, action = "PanRight", binding = "D",
            startFrame = 20 * i + 2, endFrame = 20 * i + 15, beforeX = 12.0, heldX = stage == "focused" && trial != "camera-leak" || trial == "no-camera-control" ? 12 : 14,
            afterX = stage == "focused" ? 12 : 14, downConsumed = trial != "missing-dispatch", upConsumed = true, actionReleased = true,
            cameraPanningAfter = trial == "unobserved-latch" ? (bool?)null : false,
            cameraDownConsumed = stage != "focused", cameraUpConsumed = stage != "focused" && trial != "swallowed-camera-release",
            fieldDownConsumed = stage == "focused", fieldUpConsumed = stage == "focused",
            focusBefore = Focus(i != 0, i == 2 ? "high" : ""), focusHeld = Focus(i != 0, i == 2 ? "high" : "") });
        var transfer = new { phase = "relaxed", assignmentPhase = "relaxed", nativeTakeStore = true, item = 50, source = trial == "wrong-source" ? 11 : 12,
            worker = 14, chore = 81, choreStart = 33, time = 38, kg = 200, beforeKg = 10, afterKg = 210, kelvin = 336,
            binId = trial == "wrong-destination" ? 41 : 40, cell = 301, world = 0, effectiveHighK = 0 };
        var f = JsonSerializer.SerializeToElement(new { observationVersion = 2, nativeUnitSuffix = trial == "retail-celsius-suffix" ? "ºC" : "°C",
            world = 0, binId = 40, cell = 301, startTime = 20, startFrame = 1, unit = "celsius", complete = true,
            editingComplete = true, edits, keys, camera, delivery = new { startTime = 32, endTime = 40, binId = 40, cell = 301, world = 0,
                highK = 0, acceptsCeramic = true, lost = false, transfers = new[] { transfer } } });
        var result = SideScreenEvidence.Evaluate(p, f, 0, 19.0);
        await Assert.That((result.Editing.Status, result.Keyboard.Status, result.Delivery.Status)).IsEqualTo((e, k, d));
    }
}
