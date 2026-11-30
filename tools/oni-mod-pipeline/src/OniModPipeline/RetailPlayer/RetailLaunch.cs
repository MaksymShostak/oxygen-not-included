using System.Diagnostics;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Route Steam-owned installations through their client while retaining a direct player route for other installs.</summary>
internal sealed record RetailLaunch(ProcessStartInfo Start, bool ThroughSteam)
{
    internal static RetailLaunch Select(string player, string log, GameInstallationCandidateSource system)
    {
        var game = Path.GetDirectoryName(player)!;
        var catalog = new SteamLibraryCatalog();
        var start = new ProcessStartInfo(player) { UseShellExecute = false, WorkingDirectory = game };
        bool throughSteam = false;
        foreach (var root in system.SteamRoots)
        {
            var steam = Path.Combine(root, "steam.exe");
            if (!File.Exists(steam)) continue;
            var libraries = catalog.DiscoverLibraries([root]);
            if (!libraries.Any(library => File.Exists(Path.Combine(library, "steamapps", "appmanifest_457140.acf")) &&
                system.GetAutomaticGameDirectories([library]).Any(path => SmokeEvidence.SamePath(path, game)))) continue;
            SmokeWorkspace.CheckPath(steam);
            start.FileName = steam;
            start.WorkingDirectory = root;
            start.WindowStyle = ProcessWindowStyle.Hidden;
            start.ArgumentList.Add("-applaunch");
            start.ArgumentList.Add("457140");
            throughSteam = true;
            break;
        }
        // The authenticated game must report this attempt-specific log path before it can receive the load request.
        foreach (var arg in new[] { "-screen-fullscreen", "0", "-logFile", log }) start.ArgumentList.Add(arg);
        return new(start, throughSteam);
    }
}
