using System.IO.Compression;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModBuild;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ModProfiles;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One disposable Moono installation and user home, shared only by this trial's processes.</summary>
internal sealed class MoonoPickupWorkspace
{
    internal const string ArchiveSha = "c7cc8906399b0ab74025c670810594344d02f03fc47cd5c4f80ec394783146bf";
    internal string Root { get; }
    internal string Evidence { get; }
    internal string Home => Path.Combine(Root, "home");
    internal string Executable => Path.Combine(Root, "oni-moono", "player", "OniMoono.exe");
    internal string KleiRoot => Path.Combine(Home, "Documents", "Klei", "OxygenNotIncluded");
    internal string PersistentData => Path.Combine(Home, "AppData", "LocalLow", "Klei", "Oxygen Not Included");
    internal string Profile => Path.Combine(Home, "AppData", "Local", "MaksymShostak", "OniPlayerTests");
    private string Mods => Path.Combine(KleiRoot, "mods");
    internal string Product => Path.Combine(Mods, "Local", "DeliveryTemperatureLimit", "DeliveryTemperatureLimit.dll");
    internal string Companion => Path.Combine(Mods, "Local", "OniPlayerTests", "OniPlayerTests.dll");
    private const string TestPreferences = @"Software\OniMoonoTests";
    private string PreferencesRoot => TestPreferences + "\\" + Root;
    private string? existingAncestor;

    internal MoonoPickupWorkspace(string results, params string[] inputs)
    {
        SmokeWorkspace.CheckPath(Path.GetTempPath());
        Evidence = Path.GetFullPath(Path.Combine(results, "moono-" + Guid.NewGuid().ToString("N")));
        SmokeWorkspace.CheckPath(Evidence);
        foreach (string path in inputs.Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                     "Klei", "OxygenNotIncluded")).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                     "AppData", "LocalLow", "Klei", "Oxygen Not Included")))
        {
            SmokeWorkspace.CheckPath(path);
            if (SmokeWorkspace.Within(Evidence, path) || SmokeWorkspace.Within(path, Evidence))
                throw new InvalidDataException("Trial results must be separate from game, profile and input paths.");
        }
        if (Directory.Exists(Evidence)) throw new IOException("Trial evidence already exists.");
        Directory.CreateDirectory(Evidence);
        Root = Directory.CreateTempSubdirectory("oni-moono-").FullName;
    }

    internal static async Task<FileDigest> VerifyAsync(string path, string expected, CancellationToken token)
    {
        SmokeWorkspace.CheckPath(path);
        var actual = await new ContentHasher().HashFileAsync(Path.GetFullPath(path), token);
        if (actual.ByteLength <= 0 || !actual.Sha256.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"SHA-256 mismatch for {path}. Expected {expected}, observed {actual.Sha256}.");
        return actual;
    }

    internal async Task<FileDigest> PrepareAsync(string archive, string mod, BuildResult build, string companion, string companionSha,
        CancellationToken token)
    {
        SmokeWorkspace.CheckPath(Root);
        using (var zip = File.OpenRead(archive))
        {
            if (Convert.ToHexStringLower(await SHA256.HashDataAsync(zip, token)) != ArchiveSha)
                throw new InvalidDataException("The selected ZIP differs from Moono v2026.12.09.02.");
            zip.Position = 0;
            ZipFile.ExtractToDirectory(zip, Root);
        }
        SmokeWorkspace.CheckPath(Executable);
        if (!File.Exists(Executable) || Directory.Exists(Home)) throw new InvalidDataException("Unexpected Moono archive layout.");
        Directory.CreateDirectory(Profile);
        var primary = Path.Combine(build.RunRoot, "output", "DeliveryTemperatureLimit.dll");
        if (!build.SourceBytesUnchanged || !SmokeEvidence.SamePath(build.PrimaryOutputPath, primary) ||
            build.Outputs?.SingleOrDefault(f => SmokeEvidence.SamePath(f.Path, primary)) is not { } expected)
            throw new InvalidDataException("The receipt must identify a unique primary Supercooled build output.");
        var product = StageMod(mod, primary, Product, SmokeWorkspace.ProductId);
        if (product.Version != build.ReleaseVersion) throw new InvalidDataException("The mod manifest differs from the built version.");
        var digest = await VerifyAsync(Product, expected.Sha256, token);
        if (digest.ByteLength != expected.ByteLength) throw new InvalidDataException("Incorrect product assembly size.");
        var qa = StageMod(companion, Path.Combine(companion, "OniPlayerTests.dll"), Companion, SmokeWorkspace.CompanionId);
        await VerifyAsync(Companion, companionSha, token);

        string translations = Path.Combine(mod, "translations");
        SmokeWorkspace.CheckPath(translations);
        var target = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Product)!, "translations"));
        foreach (var file in Directory.EnumerateFiles(translations, "*.po"))
            Copy(file, Path.Combine(target.FullName, Path.GetFileName(file)));

        static object Slot(string id, OniMetadata metadata) => new
        {
            label = new { distribution_platform = 0, id, title = metadata.Title, version = 1 },
            status = 1, enabled = false, enabledForDlc = new[] { "", "EXPANSION1_ID" }, crash_count = 0, staticID = metadata.StaticId
        };
        Write(Path.Combine(Mods, "mods.json"), new
        {
            version = 1, mods = new[] { Slot("DeliveryTemperatureLimit", product), Slot("OniPlayerTests", qa) },
            mod_load_in_progress = false
        });
        return digest;
    }

    private static OniMetadata StageMod(string source, string assembly, string target, string staticId)
    {
        var directory = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        foreach (string name in new[] { "mod.yaml", "mod_info.yaml" })
            Copy(Path.Combine(source, name), Path.Combine(directory.FullName, name));
        Copy(assembly, target);
        var manifest = new OniMetadataReader().Read(directory.FullName, "mod.yaml", "mod_info.yaml");
        if (!manifest.IsSuccess || manifest.Value!.StaticId != staticId || manifest.Value.ApiVersion != 2 ||
            AssemblyName.GetAssemblyName(target).Name != Path.GetFileNameWithoutExtension(target))
            throw new InvalidDataException("Unexpected manifests or DLL for " + staticId);
        return manifest.Value;
    }

    internal void SetSwitch(bool enabled)
    {
        string directory = Path.Combine(PersistentData, "oni-moono");
        string path = Path.Combine(directory, "settings.json");
        SmokeWorkspace.CheckPath(path);
        Directory.CreateDirectory(directory);
        string temporary = path + "." + Guid.NewGuid().ToString("N");
        Write(temporary, new { gameTweaks = new Dictionary<string, bool> { ["fetch-by-cell"] = enabled } });
        File.Move(temporary, path, overwrite: true);
    }

    // Moono redirects PlayerPrefs into HKCU under the literal absolute run-home name.
    // Establish the boundary once, before any player starts. Never adopt a prior trial's data.
    [SupportedOSPlatform("windows")]
    internal void ReservePreferences()
    {
        string path = PreferencesRoot;
        while (path != TestPreferences)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            if (key != null)
            {
                if (path == PreferencesRoot) throw new InvalidDataException("The private Moono preferences root already exists.");
                break;
            }
            path = path[..path.LastIndexOf('\\')];
        }
        existingAncestor = path;
    }

    [SupportedOSPlatform("windows")]
    private void RemovePreferences()
    {
        if (existingAncestor == null) return;
        string path = TestPreferences + "\\" + Home + @"\Klei\Oxygen Not Included";
        if (!Directory.Exists(Home) || !path.StartsWith(PreferencesRoot + "\\", StringComparison.Ordinal))
            throw new InvalidDataException("Cannot verify ownership of the private Moono home.");
        SmokeWorkspace.CheckPath(Home);
        // DeleteSubKey refuses nested keys. Only this trial's game leaf may contain values.
        Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
        while (true)
        {
            path = path[..path.LastIndexOf('\\')];
            if (path == existingAncestor || path == TestPreferences) break;
            using (var key = Registry.CurrentUser.OpenSubKey(path))
                if (key != null && (key.ValueCount != 0 || key.SubKeyCount != 0)) break;
            Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
    }

    internal static void Copy(string source, string target)
    {
        SmokeWorkspace.CheckPath(source);
        SmokeWorkspace.CheckPath(target);
        // A protected source must not leave a read-only copy that Windows cannot remove.
        using var input = File.OpenRead(source);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    internal static void Write(string path, object record)
    {
        SmokeWorkspace.CheckPath(path);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(file, record, RetailPlayerJson.Options);
    }

    [SupportedOSPlatform("windows")]
    internal void Remove()
    {
        SmokeWorkspace.CheckPath(Root);
        if (!SmokeEvidence.SamePath(Path.GetDirectoryName(Root), Path.GetTempPath()) ||
            !Path.GetFileName(Root).StartsWith("oni-moono-", StringComparison.Ordinal))
            throw new InvalidDataException("Cannot establish trial directory ownership: " + Root);
        try { RemovePreferences(); }
        finally { Directory.Delete(Root, recursive: true); }
    }
}
