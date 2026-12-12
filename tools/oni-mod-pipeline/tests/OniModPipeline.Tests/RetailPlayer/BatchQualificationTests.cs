using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Cli;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class BatchQualificationTests
{
    [Test]
    [Arguments("batch", true, "Direct3D11", true)]
    [Arguments("batch", false, "Direct3D11", false)]
    [Arguments("batch-nographics", true, "Null", true)]
    [Arguments("batch-nographics", true, "Direct3D11", false)]
    [Arguments("windowed", true, "Null", false)]
    public async Task NativeGraphics_MustAgreeWithSelectedMode(string mode, bool batch, string device, bool expected) =>
        await Assert.That(BatchQualification.MatchesGraphics(mode, batch, device, "Windowed", mode != "windowed", mode == "batch-nographics")).IsEqualTo(expected);

    [Test]
    public async Task SwitchesAndLog_CannotBeInferredFromAClaimedPass()
    {
        await Assert.That(BatchQualification.HasSwitchObservations(JsonSerializer.SerializeToElement(new { batchSwitch = true }))).IsFalse();
        await Assert.That(BatchQualification.HasSwitchObservations(JsonSerializer.SerializeToElement(new { batchSwitch = true, noGraphicsSwitch = "false" }))).IsFalse();
        await Assert.That(BatchQualification.MatchesGraphics("batch", true, "Null", "Windowed", true, true)).IsFalse();
        await Assert.That(BatchQualification.MatchesGraphics("batch-nographics", true, "Null", "Windowed", true, false)).IsFalse();
        await Assert.That(BatchQualification.CompleteLog(JsonSerializer.SerializeToElement(new { status = "passed" }), "smoke")).IsFalse();
        var log = new SessionLogReview.Evidence("passed", "test", new string('a',64), 1000, 20, 2, 4, 6, 9, 8, 9, 16, false, 0, []);
        await Assert.That(BatchQualification.CompleteLog(JsonSerializer.SerializeToElement(log, RetailPlayerJson.Options), "smoke")).IsTrue();
        await Assert.That(BatchQualification.CompleteLog(JsonSerializer.SerializeToElement(log with { QuitLine = 5 }, RetailPlayerJson.Options), "smoke")).IsFalse();
    }

    [Test]
    [Arguments(true, "unattended", "smoke")]
    [Arguments(false, "operator-started", "smoke")]
    [Arguments(false, "unattended", "temperature-side-screen")]
    public async Task BatchAdmission_RefusesUnsupportedProfileLaunchOrScenario(bool shared, string launch, string scenario) =>
        await Assert.That(() => BatchQualification.SelectMode("windowed-result", false, shared, launch, scenario)).Throws<InvalidDataException>();

    [Test]
    public async Task BeforeLoading_RequiresMatchingNativeLoadoutAndMarkedFixture()
    {
        JsonElement plan = JsonSerializer.SerializeToElement(new { cell = 12 });
        var baseline = new BatchQualification("control", "bytes", "log", 764961, "runtime", "product", "qa", ["test", "product"], ["base", "dlc"], plan, 14, DateTimeOffset.UnixEpoch);
        await Assert.That(baseline.IsDifferentProcess(14, DateTimeOffset.UnixEpoch)).IsFalse();
        await Assert.That(baseline.IsDifferentProcess(14, DateTimeOffset.UnixEpoch.AddDays(1))).IsTrue();
        baseline.MatchInputs("runtime", "product", "qa", plan);
        baseline.MatchPlayer(JsonSerializer.SerializeToElement(new { gameBuild = 764961, activeMods = new[] { "test", "product" }, activeDlc = new[] { "dlc", "base" } }));
        await Assert.That(() => baseline.MatchInputs("runtime", "product", "other", plan)).Throws<InvalidDataException>();
        await Assert.That(() => baseline.MatchInputs("runtime", "product", "qa", JsonSerializer.SerializeToElement(new { cell = 19 }))).Throws<InvalidDataException>();
        await Assert.That(() => baseline.MatchPlayer(JsonSerializer.SerializeToElement(new { gameBuild = 764962, activeMods = new[] { "test", "product" }, activeDlc = new[] { "dlc", "base" } }))).Throws<InvalidDataException>();
        await Assert.That(() => baseline.MatchPlayer(JsonSerializer.SerializeToElement(new { gameBuild = 764961, activeMods = new[] { "product", "test" }, activeDlc = new[] { "dlc", "base" } }))).Throws<InvalidDataException>();
    }

    [Test]
    public async Task OrdinaryBinPlan_MatchesTheWireShapeOfAnEarlierWindowedBaseline()
    {
        var plan = new StorageBinPlan(0, 40, 301, 11, 298, 12, 299, 250, 295, 90, true);
        var wire = JsonSerializer.SerializeToElement(plan, RetailPlayerJson.Options);
        var earlierPlan = JsonNode.Parse(wire.GetRawText())!.AsObject();
        earlierPlan.Remove("fallbackEvidenceVersion");
        var baseline = new BatchQualification("control", "bytes", "log", 764961, "runtime", "product", "qa", [], [],
            JsonSerializer.SerializeToElement(earlierPlan), 14, DateTimeOffset.UnixEpoch);

        baseline.MatchInputs("runtime", "product", "qa", wire);

        var fallback = plan with { AddFallback = true, FallbackEvidenceVersion = StorageBinFallback.CurrentEvidenceVersion };
        var versioned = JsonSerializer.SerializeToElement(fallback, RetailPlayerJson.Options);
        await Assert.That(versioned.GetProperty("fallbackEvidenceVersion").GetInt32()).IsEqualTo(StorageBinFallback.CurrentEvidenceVersion);
    }

    [Test]
    [Arguments("smoke", true)]
    [Arguments("storage-bin", true)]
    [Arguments("side-screen", false)]
    [Arguments("support-report", false)]
    public async Task BatchExperiment_OffersOnlySimulationWithAWindowedControl(string command, bool simulation)
    {
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(), ["test-in-game", command, "--help"]);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput.Contains("--windowed-baseline", StringComparison.Ordinal)).IsEqualTo(simulation);
        await Assert.That(result.StandardOutput.Contains("--no-graphics", StringComparison.Ordinal)).IsEqualTo(simulation);
    }
}
