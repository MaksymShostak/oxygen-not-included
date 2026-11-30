using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Check the startup choices consumed by the retail main menu before starting a process.</summary>
internal static class RetailStartup
{
    internal static void Verify(string gameDirectory, string kleiRoot)
    {
        var prefs = ReadOptional(Path.Combine(kleiRoot, "kplayerprefs.yaml"));
        foreach (string name in new[] { "strings", "ints", "floats" })
        {
            var table = ChildMap(prefs, name);
            // KPlayerPrefs.HasKey tests membership even when the stored value is empty or zero.
            if (table?.Children.ContainsKey(new YamlScalarNode("AutoResumeSaveFile")) == true)
                throw new InvalidDataException("ONI has a pending automatic save resume. QA did not change the preference.");
        }
        var settings = ReadOptional(Path.Combine(gameDirectory, "settings.yml"));
        if (Enabled(settings, "autoResumeGame") || Enabled(settings, "devAutoWorldGen") ||
            !string.IsNullOrEmpty(Scalar(ChildMap(settings, "scriptedProfile"), "saveGame")))
            throw new InvalidDataException("ONI startup selects a save or generates a world before QA can choose its fixture.");
    }

    private static YamlMappingNode? ReadOptional(string path)
    {
        SmokeWorkspace.CheckPath(path);
        try
        {
            using var file = File.OpenRead(path);
            using var reader = new StreamReader(file);
            var document = new YamlStream();
            document.Load(reader);
            if (document.Documents.Count == 1 && document.Documents[0].RootNode is YamlMappingNode mapping)
                return mapping;
            throw new InvalidDataException("Expected one mapping in the ONI startup settings.");
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        // Parser diagnostics may echo a private save path from the surrounding YAML.
        catch (YamlException) { throw new InvalidDataException("Cannot verify the ONI startup settings."); }
    }

    private static YamlNode? Value(YamlMappingNode? source, string key) =>
        source != null && source.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    private static YamlMappingNode? ChildMap(YamlMappingNode? source, string key) => Value(source, key) switch
    {
        null => null,
        YamlMappingNode map => map,
        _ => throw new InvalidDataException("Unexpected ONI startup settings structure.")
    };

    private static string? Scalar(YamlMappingNode? source, string key) => Value(source, key) switch
    {
        null => null,
        YamlScalarNode item => item.Value,
        _ => throw new InvalidDataException("Unexpected ONI startup setting value.")
    };

    private static bool Enabled(YamlMappingNode? map, string key)
    {
        string? value = Scalar(map, key);
        return value != null && !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) && value != "0";
    }
}
