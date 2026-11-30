using MaksymShostak.OniModPipeline.Cli;

namespace MaksymShostak.OniModPipeline.Tests.Cli;

public sealed class StorageBinFixtureCommandTests
{
    [Test]
    public async Task InspectBinFixture_DescribesANativeInventoryWithItsOwnProfileOptIn()
    {
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(), ["test-in-game", "inspect-bin-fixture", "--help"]);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.StandardError);
        await Assert.That(result.StandardOutput).Contains("--shared-profile-storage-bin");
        await Assert.That(result.StandardOutput).DoesNotContain("--shared-profile-smoke");
    }
}
