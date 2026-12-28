using System.Security.Principal;
using System.Runtime.Versioning;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ModProfiles;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Filesystem boundaries for one attempt. The candidate and any existing Local install are read-only.</summary>
internal sealed class SmokeWorkspace
{
    internal const string ProductId = "MaksymShostak.DeliveryTemperatureLimit";
    internal const string CompanionId = "MaksymShostak.OniPlayerTests";
    private static readonly string[] CompanionFiles = ["OniPlayerTests.dll", "mod.yaml", "mod_info.yaml"];
    internal string KleiRoot { get; }
    internal string PersistentData { get; }
    internal string PrivateDirectory { get; }
    internal string ResultDirectory { get; }
    internal string FixtureCopy => Path.Combine(PrivateDirectory, "colony.sav");
    internal string ProductDirectory => Path.Combine(KleiRoot, "mods", "Local", RetailAcceptanceCandidate.ProductDirectoryName);
    internal string CompanionDirectory => Path.Combine(KleiRoot, "mods", "Local", "OniPlayerTests");
    internal string PlayerExecutable { get; }
    internal string Scope { get; }
    internal string CompanionHash { get; private set; } = "";
    internal string ProductHash { get; }
    internal string GameHash { get; }
    internal string BuildReferenceHash { get; }

    private readonly RetailPlayerInputs inputs;
    private readonly string companionBundle;
    private readonly ContentHasher hasher = new();
    private IReadOnlyList<ModInstaller.RuntimeFileIdentity> companionInventory = [];

    [SupportedOSPlatform("windows")]
    internal SmokeWorkspace(RetailPlayerInputs inputs, string gameDirectory, string? expectedRuntimeSha, string companionBundle,
        string resultRoot, string attempt, bool shared, string? isolatedProfile, string scenario = "smoke")
    {
        this.inputs = inputs;
        this.companionBundle = Path.GetFullPath(companionBundle);
        if (shared == (isolatedProfile != null))
            throw new InvalidDataException("Select either the explicit shared opt-in for this case or --isolated-profile.");
        var source = inputs.Candidate;
        if (source.Layout.StaticId != ProductId || source.Provenance.ManagedDirectoryName != RetailAcceptanceCandidate.ProductDirectoryName)
            throw new InvalidDataException("The smoke scenario requires the Delivery Temperature Limit candidate.");
        ProductHash = source.RuntimeFiles.Single(f => f.RelativePath == RetailAcceptanceCandidate.ProductAssemblyFileName).Sha256;
        BuildReferenceHash = source.Provenance.GameReferences.Single(f => f.Path.EndsWith("/Assembly-CSharp.dll", StringComparison.Ordinal)).Sha256;
        GameHash = expectedRuntimeSha?.ToLowerInvariant() ?? BuildReferenceHash;
        Scope = !shared ? "isolated" : scenario switch
        {
            "smoke" => "shared-profile-smoke",
            ConstructionDelivery.Scenario => "shared-profile-construction",
            SideScreenEvidence.Scenario => "shared-profile-ui",
            SaveReloadEvidence.Scenario => "shared-profile-save-reload",
            SupportDialogEvidence.Scenario => "shared-profile-support",
            StorageTileDelivery.Scenario => "shared-profile-storage-tile",
            StorageBinFallback.Scenario => "shared-profile-storage-bin-fallback",
            _ => "shared-profile-storage-bin"
        };
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (new[] { profile, documents, appData }.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("The Windows user profile and known folders must be available.");
        KleiRoot = Path.Combine(documents, "Klei", "OxygenNotIncluded");
        PersistentData = Path.Combine(profile, "AppData", "LocalLow", "Klei", "Oxygen Not Included");
        var privateRoot = Path.Combine(appData, "MaksymShostak", "OniPlayerTests", "attempts");
        PrivateDirectory = Path.Combine(privateRoot, attempt);
        var results = Path.GetFullPath(resultRoot);
        PlayerExecutable = PlayerPath(gameDirectory);
        if (isolatedProfile != null)
        {
            CheckPath(Path.GetFullPath(isolatedProfile));
            var file = new FileInfo(isolatedProfile);
            if (file.Length > 64 * 1024) throw new InvalidDataException("Oversized QA provisioning record.");
            using var json = JsonDocument.Parse(File.ReadAllBytes(file.FullName));
            var record = json.RootElement;
            using var identity = WindowsIdentity.GetCurrent();
            var normalSid = new SecurityIdentifier(record.GetProperty("normalPlayerSid").GetString()!);
            if (record.GetProperty("schemaVersion").GetInt32() != 1 || identity.User == null ||
                identity.User.Value != record.GetProperty("qaAccountSid").GetString() || identity.User == normalSid ||
                !SmokeEvidence.SamePath(record.GetProperty("userProfile").GetString(), profile) ||
                !SmokeEvidence.SamePath(record.GetProperty("documents").GetString(), documents) ||
                !Within(documents, profile) || !Within(appData, profile) ||
                !record.GetProperty("steamCloudDisabledForOni").GetBoolean())
                throw new InvalidDataException("The disposable account, known folders or Steam Cloud provisioning does not match.");
        }
        foreach (var path in new[] { KleiRoot, PersistentData, PrivateDirectory, results, PlayerExecutable,
                     source.Layout.CandidateDirectory, this.companionBundle, inputs.Fixture.Path }) CheckPath(path);
        foreach (var protectedRoot in new[] { source.Layout.ReleaseCandidatesDirectory, KleiRoot, PersistentData,
                     Path.GetFullPath(gameDirectory), this.companionBundle, privateRoot })
            if (Within(results, protectedRoot) || Within(protectedRoot, results))
                throw new InvalidDataException("The external results directory overlaps protected game, candidate or QA input data.");
        if (Within(inputs.Fixture.Path, results) || Within(inputs.Fixture.Path, privateRoot))
            throw new InvalidDataException("Select the original QA fixture outside attempt output.");
        ResultDirectory = Path.Combine(results, source.ContentDigest, attempt);
        CheckPath(ResultDirectory);
        if (Directory.Exists(ResultDirectory) || Directory.Exists(PrivateDirectory))
            throw new IOException("The attempt already exists.");
    }

    internal static string PlayerPath(string gameDirectory) =>
        Path.Combine(Path.GetFullPath(gameDirectory), "OxygenNotIncluded.exe");

    /// <summary>Verify the selected player and companion sources without resolving or staging a profile.</summary>
    internal static async Task<(string DllSha256, IReadOnlyList<ModInstaller.RuntimeFileIdentity> Inventory)> ReadPlayerSourcesAsync(
        string playerExecutable, string gameHash, string companionBundle, string expectedCompanionSha256, CancellationToken token)
    {
        CheckPath(playerExecutable);
        if (!File.Exists(playerExecutable)) throw new FileNotFoundException("Retail Windows player unavailable.", playerExecutable);
        await VerifyGameAsync(playerExecutable, gameHash, token);

        CheckPath(companionBundle);
        var metadata = new OniMetadataReader().Read(companionBundle, "mod.yaml", "mod_info.yaml");
        if (!metadata.IsSuccess || metadata.Value!.StaticId != CompanionId || metadata.Value.ApiVersion != 2)
            throw new InvalidDataException("The selected companion bundle does not declare the expected QA mod and API.");
        var companion = new List<ModInstaller.RuntimeFileIdentity>();
        var hasher = new ContentHasher();
        foreach (string name in CompanionFiles)
        {
            var source = ContainedPathResolver.ResolveExistingFile(companionBundle, name);
            if (!source.IsSuccess) throw new InvalidDataException("Missing or linked companion input: " + name);
            var file = await hasher.HashFileAsync(source.Value!, token);
            companion.Add(new(name, file.ByteLength, file.Sha256, file.Path));
        }
        if (!string.Equals(companion[0].Sha256, expectedCompanionSha256, StringComparison.OrdinalIgnoreCase) ||
            System.Reflection.AssemblyName.GetAssemblyName(companion[0].SourcePath!).Name != "OniPlayerTests")
            throw new InvalidDataException("The QA companion DLL differs from the independently selected build.");
        return (companion[0].Sha256, companion);
    }

    /// <summary>Stage only previously absent QA trees. Verify existing trees without replacing their files.</summary>
    internal async Task PrepareAsync(string expectedCompanionSha256, CancellationToken token)
    {
        // Read every source and reconcile existing targets before changing the QA profile.
        (CompanionHash, companionInventory) = await ReadPlayerSourcesAsync(
            PlayerExecutable, GameHash, companionBundle, expectedCompanionSha256, token);
        CheckPath(ProductDirectory);
        CheckPath(CompanionDirectory);
        if (Directory.Exists(ProductDirectory) || Scope != "isolated")
            await VerifyProductAsync(token);
        if (Directory.Exists(CompanionDirectory)) await VerifyCompanionAsync(token);

        Directory.CreateDirectory(PrivateDirectory);
        Directory.CreateDirectory(ResultDirectory);
        string formalPath = inputs.Candidate.Layout.InstallationReceiptPath;
        if (File.Exists(formalPath))
        {
            CheckPath(formalPath);
            var receipt = ModInstaller.ReadJsonFile<InstallationReceipt>(formalPath);
            await using var local = new FileStream(Path.Combine(PrivateDirectory, "formal-installation.json"),
                FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await JsonSerializer.SerializeAsync(local, new { receipt.AbsoluteTargetPath, receipt.ContentDigest,
                receiptSha256 = (await hasher.HashFileAsync(formalPath, token)).Sha256 }, cancellationToken: token);
        }
        await CopyNewAsync(inputs.Fixture.Path, FixtureCopy, token);
        if ((await hasher.HashFileAsync(FixtureCopy, token)).Sha256 != inputs.Fixture.Sha256)
            throw new InvalidDataException("Fixture copy changed during staging.");

        if (Scope == "isolated" && !Directory.Exists(ProductDirectory))
            await StageNewTreeAsync(ProductDirectory, inputs.Candidate.RuntimeFiles, token);
        if (!Directory.Exists(CompanionDirectory))
            await StageNewTreeAsync(CompanionDirectory, companionInventory, token);
        await VerifyProductAsync(token);
        await VerifyCompanionAsync(token);
    }

    internal Task VerifyCompanionAsync(CancellationToken token) =>
        VerifyTreeAsync(CompanionDirectory, companionInventory, null, token);

    internal Task VerifyGameAsync(CancellationToken token) => VerifyGameAsync(PlayerExecutable, GameHash, token);

    private static async Task VerifyGameAsync(string playerExecutable, string gameHash, CancellationToken token)
    {
        string managed = Path.Combine(Path.GetDirectoryName(playerExecutable)!, "OxygenNotIncluded_Data", "Managed", "Assembly-CSharp.dll");
        CheckPath(managed);
        if ((await new ContentHasher().HashFileAsync(managed, token)).Sha256 != gameHash)
            throw new InvalidDataException("The installed game assembly differs from the selected runtime SHA-256.");
    }

    internal Task VerifyProductAsync(CancellationToken token)
    {
        var marker = Scope != "isolated" || File.Exists(Path.Combine(ProductDirectory, ModInstaller.OwnershipMarkerFileName))
            ? new OwnershipMarker(1, ProductId, "DeliveryTemperatureLimit", inputs.Candidate.ContentDigest) : null;
        return VerifyTreeAsync(ProductDirectory, inputs.Candidate.RuntimeFiles, marker, token);
    }

    private static async Task VerifyTreeAsync(string root, IReadOnlyList<ModInstaller.RuntimeFileIdentity> files,
        OwnershipMarker? marker, CancellationToken token)
    {
        CheckPath(root);
        var diagnostic = await ModInstaller.CreateDefault().VerifyInstalledTreeAsync(root, files, marker, token);
        if (diagnostic != null) throw new InvalidDataException(diagnostic.Evidence);
    }

    private async Task StageNewTreeAsync(string destination, IReadOnlyList<ModInstaller.RuntimeFileIdentity> inventory, CancellationToken token)
    {
        // Stage on the target volume outside mods, so interrupted copies cannot be discovered by Klei.
        var stage = Path.Combine(KleiRoot, "OniPlayerTestStaging",
            Path.GetFileName(PrivateDirectory) + "-" + Path.GetFileName(destination));
        CheckPath(stage);
        if (Directory.Exists(stage) || File.Exists(stage)) throw new IOException("The QA staging path already exists: " + stage);
        Directory.CreateDirectory(stage);
        foreach (var file in inventory)
        {
            var target = Path.GetFullPath(Path.Combine(stage, file.RelativePath));
            if (!Within(target, stage)) throw new InvalidDataException("Uncontained runtime file.");
            CheckPath(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await CopyNewAsync(file.SourcePath!, target, token);
        }
        await VerifyTreeAsync(stage, inventory, null, token);
        CheckPath(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        Directory.Move(stage, destination);
    }

    internal async Task StageSentinelAsync(string source, string sha, CancellationToken token)
    {
        string dest = Path.Combine(PrivateDirectory, "sentinel.sav"); CheckPath(source); CheckPath(dest);
        await CopyNewAsync(source, dest, token);
        if (!string.Equals((await hasher.HashFileAsync(dest, token)).Sha256, sha, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Intervening colony changed during staging.");
    }

    private static async Task CopyNewAsync(string source, string destination, CancellationToken token)
    {
        CheckPath(source);
        CheckPath(destination);
        await using var input = File.OpenRead(source);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output, token);
    }

    internal static bool Within(string path, string root)
    {
        string relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Reject existing links, including ancestor junctions, before using a local QA path.</summary>
    internal static void CheckPath(string path)
    {
        string full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows() && (full.StartsWith(@"\\", StringComparison.Ordinal) || full.AsSpan(2).Contains(':')))
            throw new InvalidDataException("A local drive path is required for retail QA.");
        for (string? entry = full; entry != null; entry = Path.GetDirectoryName(entry))
        {
            try
            {
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked paths are not admitted for a retail QA attempt: " + entry);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }
}
