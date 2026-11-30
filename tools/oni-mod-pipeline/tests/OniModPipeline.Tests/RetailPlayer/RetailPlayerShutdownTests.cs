using System.Diagnostics;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class RetailPlayerShutdownTests
{
    [Test]
    [Arguments(true, false, true, true, false)]
    [Arguments(true, false, false, true, false)]
    [Arguments(true, false, true, false, false)]
    [Arguments(false, false, false, false, false)]
    [Arguments(false, true, true, true, false)]
    [Arguments(false, false, true, false, false)]
    [Arguments(false, false, false, true, false)]
    [Arguments(false, false, true, true, true)]
    public async Task Disconnect_RequiresAnOwnedIsolatedPlayerBeforeRequestingShutdown(
        bool shared, bool differentColony, bool connected, bool authorized, bool expectedStop)
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("The retail runner is Windows-only.");
            return;
        }
        using var live = Process.GetCurrentProcess();
        var targets = new List<int>();
        await RetailSmokeRunner.RecoverPlayerAsync(shared, differentColony, connected ? live : null,
            authorized, process => { targets.Add(process.Id); return Task.CompletedTask; });
        await Assert.That(targets.SequenceEqual(expectedStop ? [live.Id] : Array.Empty<int>())).IsTrue();
    }
}
