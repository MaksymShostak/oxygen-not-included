using System.Diagnostics;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;
using VdfEntry = MaksymShostak.OniModPipeline.EnvironmentDiscovery.SteamLibraryCatalog.VdfEntry;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Route Steam installations through the unique app/library owner before the player gets a chance to resume.</summary>
internal sealed record RetailLaunch(ProcessStartInfo Start)
{
    private const string AppId = "457140";

    internal static RetailLaunch Select(string player, string log, GameInstallationCandidateSource system, string mode = "windowed")
    {
        var root = RegisteredSteamRoot(player, system);
        var start = new ProcessStartInfo(Path.Combine(root, "steam.exe")) { UseShellExecute = false };
        start.WorkingDirectory = root;
        start.WindowStyle = ProcessWindowStyle.Hidden;
        start.ArgumentList.Add("-applaunch");
        start.ArgumentList.Add(AppId);
        // Only the authenticated game's independently observed attempt log can authorize fixture selection.
        string[] graphics = mode switch { "windowed" => ["-screen-fullscreen", "0"], "batch" => ["-batchmode"],
            "batch-nographics" => ["-batchmode", "-nographics"], _ => throw new InvalidDataException("Unknown retail player mode.") };
        foreach (var arg in graphics) start.ArgumentList.Add(arg);
        start.ArgumentList.Add("-logFile");
        start.ArgumentList.Add(log);
        return new(start);
    }

    /// <summary>Return the unique registered owner without preparing a launch.</summary>
    internal static string RegisteredSteamRoot(string player, GameInstallationCandidateSource system)
    {
        string game = Path.GetDirectoryName(player)!;
        var roots = system.SteamRoots.Where(root => File.Exists(Path.Combine(root, "steam.exe"))).ToArray();
        var owners = new List<(string Root, string Game)>();
        foreach (string root in roots)
        {
            var index = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(index)) continue;
            foreach (var library in Block(Read(index), "libraryfolders").Where(item => item.Key.All(char.IsAsciiDigit)))
            {
                // Older catalogs without an apps index cannot establish what -applaunch will start.
                if (library.Children == null) continue;
                var apps = Optional(library.Children, "apps")?.Children;
                if (apps == null || Optional(apps, AppId) == null) continue;
                string libraryPath = Scalar(library.Children, "path");
                if (!Path.IsPathFullyQualified(libraryPath)) throw new InvalidDataException("Steam's active library is not an absolute path.");
                var app = Block(Read(Path.Combine(libraryPath, "steamapps", "appmanifest_" + AppId + ".acf")), "AppState");
                string dir = Scalar(app, "installdir");
                if (Scalar(app, "appid") != AppId || dir is "." or ".." || dir.IndexOfAny(['/', '\\', ':']) >= 0)
                    throw new InvalidDataException("The active Steam manifest does not name an ONI installation.");
                owners.Add((root, Path.Combine(libraryPath, "steamapps", "common", dir)));
            }
        }
        if (owners.Count != 1 || !SmokeEvidence.SamePath(owners[0].Game, game))
            throw new InvalidDataException("Steam has not uniquely registered the selected ONI directory as its active installation.");
        var steam = Path.Combine(owners[0].Root, "steam.exe");
        SmokeWorkspace.CheckPath(steam);
        return owners[0].Root;
    }

    internal void CheckRunningClient(int session) => IsClientRunning(Start.FileName, session);

    internal static bool IsClientRunning(string steam, int session)
    {
        bool running = false;
        foreach (var client in Process.GetProcessesByName("steam"))
        {
            using (client)
            {
                if (client.HasExited || client.SessionId != session) continue;
                if (!SmokeEvidence.SamePath(client.MainModule?.FileName, steam))
                    throw new InvalidDataException("The active Steam client differs from the registered launch owner.");
                running = true;
            }
        }
        return running;
    }

    private static IReadOnlyList<VdfEntry> Read(string path)
    {
        SmokeWorkspace.CheckPath(path);
        try { return SteamLibraryCatalog.VdfParser.Parse(File.ReadAllText(path)); }
        catch (FormatException) { throw new InvalidDataException("The Steam registration file is malformed."); }
    }

    private static VdfEntry? Optional(IReadOnlyList<VdfEntry> entries, string key)
    {
        var matches = entries.Where(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length switch { 0 => null, 1 => matches[0], _ => throw new InvalidDataException("Ambiguous Steam registration key: " + key) };
    }

    private static IReadOnlyList<VdfEntry> Block(IReadOnlyList<VdfEntry> entries, string key) =>
        Optional(entries, key)?.Children ?? throw new InvalidDataException("Missing Steam registration block: " + key);

    private static string Scalar(IReadOnlyList<VdfEntry> entries, string key) =>
        Optional(entries, key)?.Value is { Length: > 0 } value ? value : throw new InvalidDataException("Missing Steam registration field: " + key);
}
