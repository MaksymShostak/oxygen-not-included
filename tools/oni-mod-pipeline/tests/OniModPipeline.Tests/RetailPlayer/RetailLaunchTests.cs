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
        await File.WriteAllTextAsync(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{steam.Replace('\\', '/')}\" \"apps\" {{ \"457140\" \"123\" }} }} }}");
        await File.WriteAllTextAsync(Path.Combine(steam, "steamapps", "appmanifest_457140.acf"),
            "\"AppState\" { \"appid\" \"457140\" \"installdir\" \"OxygenNotIncluded\" }");
        string executable = Path.Combine(game, "OxygenNotIncluded.exe"), log = temp.GetPath("attempt", "Player.log");
        var system = new GameInstallationCandidateSource(HostOperatingSystem.Windows, temp.Path, temp.GetPath("Documents"), [steam]);
        if (!registered)
        {
            await Assert.That(() => RetailLaunch.Select(executable, log, system)).Throws<InvalidDataException>();
            return;
        }
        var launch = RetailLaunch.Select(executable, log, system);
        await Assert.That(launch.Start.FileName).IsEqualTo(Path.Combine(steam, "steam.exe"));
        string[] expected = ["-applaunch", "457140", "-screen-fullscreen", "0", "-logFile", log];
        await Assert.That(launch.Start.ArgumentList.SequenceEqual(expected)).IsTrue();
        var headless = RetailLaunch.Select(executable, log, system, "batch-nographics");
        await Assert.That(headless.Start.ArgumentList.SequenceEqual(new[] { "-applaunch", "457140", "-batchmode", "-nographics", "-logFile", log })).IsTrue();
    }

    [Test]
    [Arguments("missing-app")]
    [Arguments("wrong-directory")]
    [Arguments("duplicate-owner")]
    [Arguments("wrong-app")]
    public async Task Select_RefusesStaleOrAmbiguousSteamRegistrations(string defect)
    {
        using var temp = new TemporaryDirectory();
        var root = temp.GetPath("Steam");
        var apps = Directory.CreateDirectory(Path.Combine(root, "steamapps")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(root, "steam.exe"), []);
        string member = defect == "missing-app" ? "" : "\"457140\" \"123\"";
        string library = "{ \"path\" \"" + root.Replace('\\', '/') + "\" \"apps\" { " + member + " } }";
        string index = "\"0\" " + library + (defect == "duplicate-owner" ? " \"1\" " + library : "");
        await File.WriteAllTextAsync(Path.Combine(apps, "libraryfolders.vdf"), "\"libraryfolders\" { " + index + " }");
        string appId = defect == "wrong-app" ? "123" : "457140";
        string dir = defect == "wrong-directory" ? "OtherCopy" : "OxygenNotIncluded";
        await File.WriteAllTextAsync(Path.Combine(apps, "appmanifest_457140.acf"),
            $"\"AppState\" {{ \"appid\" \"{appId}\" \"installdir\" \"{dir}\" }}");
        var system = new GameInstallationCandidateSource(HostOperatingSystem.Windows, temp.Path, temp.GetPath("docs"), [root]);
        await Assert.That(() => RetailLaunch.Select(Path.Combine(apps, "common", "OxygenNotIncluded", "OxygenNotIncluded.exe"),
            temp.GetPath("Player.log"), system)).Throws<InvalidDataException>();
    }
}
