using System.Diagnostics;
using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class RetailPlayerShutdownTests
{
    [Test]
    [Arguments(false, "ticks", false)]
    [Arguments(false, "changed-colony", false)]
    [Arguments(false, "changed-world", false)]
    [Arguments(false, "disconnected", false)]
    [Arguments(true, "quitting-fixture", false)]
    [Arguments(false, "quitting-fixture", true)]
    public async Task Recovery_RequiresMatchedNativeTeardownOfAnIsolatedPlayer(bool shared, string lastMessage, bool expectedStop)
    {
        if (!OperatingSystem.IsWindows()) { Skip.Test("The retail runner is Windows-only."); return; }
        using var player = Process.GetCurrentProcess();
        string fixture = Path.GetFullPath("colony.sav");
        Process? acknowledgedPeer = null;
        if (lastMessage != "disconnected")
        {
            var frame = JsonSerializer.SerializeToElement(new { kind = lastMessage == "ticks" ? "ticks" : "quitting-fixture",
                loadedPath = lastMessage == "changed-colony" ? Path.GetFullPath("other.sav") : fixture,
                world = lastMessage == "changed-world" ? 9 : 0 });
            if (lastMessage == "quitting-fixture") acknowledgedPeer = RetailSmokeRunner.ConfirmTeardown(player, frame, fixture, 0);
            else
            {
                bool refused = false;
                try { acknowledgedPeer = RetailSmokeRunner.ConfirmTeardown(player, frame, fixture, 0); }
                catch (InvalidDataException) { refused = true; }
                await Assert.That(refused).IsTrue();
            }
        }
        var stopped = new List<int>();
        await RetailSmokeRunner.RecoverPlayerAsync(shared, acknowledgedPeer, p => { stopped.Add(p.Id); return Task.CompletedTask; });
        await Assert.That(stopped.SequenceEqual(expectedStop ? [player.Id] : Array.Empty<int>())).IsTrue();
    }
}
