using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SmokeRuntimeIdentityTests
{
    [Test]
    [Arguments("match")]
    [Arguments("missing-shared-history")]
    [Arguments("loaded-from-elsewhere")]
    [Arguments("different-module")]
    [Arguments("duplicate")]
    [Arguments("another-process")]
    [Arguments("shared-cloud")]
    [Arguments("unknown-dlc")]
    [Arguments("fullscreen")]
    [Arguments("wrong-root")]
    [Arguments("changed-dll")]
    public async Task Verify_RequiresTheSelectedLoaderGraphBeforeAnySaveIsOpened(string trial)
    {
        using var data = new TemporaryDirectory();
        var production = Directory.CreateDirectory(data.GetPath("installed-product")).FullName;
        var companion = Directory.CreateDirectory(data.GetPath("installed-companion")).FullName;
        var assembly = typeof(SmokeEvidence).Assembly;
        string productPath = Path.Combine(production, "DeliveryTemperatureLimit.dll");
        string companionPath = Path.Combine(companion, "OniPlayerTests.dll");
        // Real managed PE bytes exercise the independent on-disk MVID reader without loading ONI.
        File.Copy(assembly.Location, productPath);
        File.Copy(assembly.Location, companionPath);
        string hash = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(assembly.Location)));
        string mvid = assembly.ManifestModule.ModuleVersionId.ToString("D");
        var expected = new SmokeRuntimeIdentity("game-hash", data.GetPath("Klei"), data.GetPath("Unity"),
            data.GetPath("Player.log"), trial != "missing-shared-history", production, hash, companion, hash);
        var ids = new List<string> { SmokeWorkspace.ProductId, SmokeWorkspace.CompanionId };
        if (trial == "duplicate") ids.Add(SmokeWorkspace.ProductId);
        var identity = JsonSerializer.SerializeToElement(new
        {
            processId = trial == "another-process" ? 23 : 22, batch = false, gameBuild = 764025, gameSha256 = "game-hash",
            displayMode = trial == "fullscreen" ? "FullScreenWindow" : "Windowed",
            privateHistoryProtocol = trial == "missing-shared-history" ? 0 : 1,
            kleiRoot = trial == "wrong-root" ? data.GetPath("other-profile") : expected.KleiRoot,
            modsRoot = Path.Combine(expected.KleiRoot, "mods"), persistentData = expected.PersistentData,
            logPath = expected.LogPath, steamCloudEnabled = trial == "shared-cloud", activeMods = ids,
            activeDlc = trial == "unknown-dlc" ? null : new[] { "EXPANSION1_ID" },
            modules = new[]
            {
                new { id = SmokeWorkspace.ProductId, name = "DeliveryTemperatureLimit",
                    path = trial == "loaded-from-elsewhere" ? assembly.Location : productPath,
                    moduleId = trial == "different-module" ? Guid.Empty.ToString() : mvid, sha256 = trial == "changed-dll" ? "other" : hash },
                new { id = SmokeWorkspace.CompanionId, name = "OniPlayerTests", path = companionPath, moduleId = mvid, sha256 = hash }
            }
        });
        if (trial == "match") expected.Verify(identity, 22);
        else if (trial == "fullscreen")
        {
            string message = "";
            try { expected.Verify(identity, 22); }
            catch (InvalidDataException ex) { message = ex.Message; }
            await Assert.That(message).Contains("Options > Graphics");
            await Assert.That(message).Contains("Fullscreen");
        }
        else await Assert.That(() => expected.Verify(identity, 22)).Throws<InvalidDataException>();
    }
}
