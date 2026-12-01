using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SmokeEvidenceTests
{
    [Test]
    [Arguments(40.0, 41.0, 3, 3, "current", "passed")]
    [Arguments(40.0, 40.0, 3, 3, "current", "inconclusive")]
    [Arguments(40.0, 41.0, 3, 4, "current", "inconclusive")]
    [Arguments(40.0, 41.0, 3, 3, "other", "failed")]
    public async Task Ticks_AreCreditedOnlyToAnAdvancingNamedColony(
        double first, double last, int world, int lastWorld, string observedFile, string expected)
    {
        string copy = Path.GetFullPath("current.sav");
        var observation = JsonSerializer.SerializeToElement(new { firstTime = first, lastTime = last,
            firstFrame = 3, lastFrame = 5, firstWorld = world, lastWorld,
            loadedPath = Path.GetFullPath(observedFile + ".sav"), fixtureSha256 = "abc" });
        var result = SmokeEvidence.EvaluateTicks(observation, copy, "abc", out _);
        await Assert.That(result.Status).IsEqualTo(expected);
    }

    [Test]
    [Arguments("right", 1, "ticks", "n", true)]
    [Arguments("earlier", 1, "ticks", "n", false)]
    [Arguments("right", 2, "ticks", "n", false)]
    [Arguments("right", 1, "identity", "n", false)]
    [Arguments("right", 1, "ticks", "old", false)]
    public async Task Frame_RequiresTheExpectedAttemptVersionPhaseAndNonce(
        string attemptId, int schemaVersion, string kind, string nonce, bool valid)
    {
        var frame = JsonSerializer.SerializeToElement(new { attemptId, schemaVersion, kind, nonce });
        await Assert.That(SmokeEvidence.IsExpectedFrame(frame, "right", "n", "ticks")).IsEqualTo(valid);
    }
}
