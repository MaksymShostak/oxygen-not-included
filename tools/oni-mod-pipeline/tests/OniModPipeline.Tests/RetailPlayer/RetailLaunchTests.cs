using MaksymShostak.OniModPipeline.EnvironmentDiscovery;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class RetailLaunchTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Select_UsesTheOwningSteamLibraryAndTheFixedOniAppId(bool registered)
    {
        using var temp = new TemporaryDirectory();
        string steam = Directory.CreateDirectory(temp.GetPath("Steam")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(steam, "steam.exe"), []);
        string game = registered ? Path.Combine(steam, "steamapps", "common", "OxygenNotIncluded") : temp.GetPath("other-game");
        Directory.CreateDirectory(game);
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        await File.WriteAllTextAsync(Path.Combine(steam, "steamapps", "appmanifest_457140.acf"), "test fixture");
        string executable = Path.Combine(game, "OxygenNotIncluded.exe"), log = temp.GetPath("attempt", "Player.log");
        var system = new GameInstallationCandidateSource(HostOperatingSystem.Windows, temp.Path, temp.GetPath("Documents"), [steam]);
        var launch = RetailLaunch.Select(executable, log, system);
        await Assert.That(launch.ThroughSteam).IsEqualTo(registered);
        await Assert.That(launch.Start.FileName).IsEqualTo(registered ? Path.Combine(steam, "steam.exe") : executable);
        string[] expected = registered ? ["-applaunch", "457140", "-screen-fullscreen", "0", "-logFile", log]
            : ["-screen-fullscreen", "0", "-logFile", log];
        await Assert.That(launch.Start.ArgumentList.SequenceEqual(expected)).IsTrue();
    }
}
