using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class RetailFixtureManifestTests
{
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static JsonObject WithFiles() => JsonNode.Parse(RetailAcceptanceEvidenceTests.TestFixtureManifest)!.AsObject();

    [Test]
    public async Task SelectionUsesTheSameOriginalBytesAsThePin()
    {
        using var root = new TemporaryDirectory();
        string path = root.GetPath("manifest.json");
        var input = WithFiles();
        var delivery = input["fixtures"]!.AsArray().Single(item => item!["id"]!.GetValue<string>() == "blueprints-delivery");
        delivery!["file"] = "Blueprints - DTL fixture.sav";
        string text = " \r\n" + input.ToJsonString() + "\n";
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        await File.WriteAllBytesAsync(path, bytes);
        var manifest = await RetailFixtureManifest.ReadAsync(path, Hash(bytes), CancellationToken.None);
        await File.WriteAllTextAsync(path, text.Trim());
        await Assert.That(manifest.Text).IsEqualTo(text);
        await Assert.That(manifest.ReadFileNames()["blueprints-delivery"]).IsEqualTo("Blueprints - DTL fixture.sav");
        await Assert.That(manifest.Fixtures["proto-legacy"].ProducerBuild).IsEqualTo(679336);
        await Assert.That(async () => await RetailFixtureManifest.ReadAsync(path, Hash(bytes), CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task BoundedInputChecksThePinBeforeStrictDecoding()
    {
        using var root = new TemporaryDirectory();
        string path = root.GetPath("manifest.json");
        byte[] invalid = [0xff];
        await File.WriteAllBytesAsync(path, invalid);
        await Assert.That(async () => await RetailFixtureManifest.ReadAsync(path, Hash([0]), CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(async () => await RetailFixtureManifest.ReadAsync(path, Hash(invalid), CancellationToken.None))
            .Throws<DecoderFallbackException>();
        byte[] oversized = Encoding.UTF8.GetBytes(RetailAcceptanceEvidenceTests.TestFixtureManifest.PadRight(65537));
        await File.WriteAllBytesAsync(path, oversized);
        await Assert.That(async () => await RetailFixtureManifest.ReadAsync(path, Hash(oversized), CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("id")]
    [Arguments("sha256")]
    public async Task EvenAPinnedManifestRequiresDistinctRolesAndHashes(string property)
    {
        var root = WithFiles();
        var items = root["fixtures"]!.AsArray();
        items[1]![property] = items[0]![property]!.DeepClone();
        string text = root.ToJsonString();
        await Assert.That(() => RetailFixtureManifest.ReadEmbedded(text, Hash(Encoding.UTF8.GetBytes(text))))
            .Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("../escape.sav")]
    [Arguments("folder\\save.sav")]
    [Arguments("C:save.sav")]
    [Arguments("*.sav")]
    [Arguments("NUL.sav")]
    [Arguments("save.sav ")]
    [Arguments("save.txt")]
    [Arguments("PROTO-CURRENT.SAV")]
    public async Task OnlyPhysicalSelectionRequiresDistinctPortableSaveNames(string file)
    {
        var root = WithFiles();
        var delivery = root["fixtures"]!.AsArray().Single(item => item!["id"]!.GetValue<string>() == "blueprints-delivery");
        delivery!["file"] = file;
        string text = root.ToJsonString();
        var manifest = RetailFixtureManifest.ReadEmbedded(text, Hash(Encoding.UTF8.GetBytes(text)));
        await Assert.That(() => manifest.ReadFileNames()).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("id", "Id")]
    [Arguments("file", "File")]
    [Arguments("producerBuild", "ProducerBuild")]
    [Arguments("bytes", "Bytes")]
    [Arguments("sha256", "Sha256")]
    public async Task OnlyPhysicalSelectionRequiresCanonicalFieldNames(string property, string alias)
    {
        var root = WithFiles();
        var entry = root["fixtures"]![0]!.AsObject();
        entry[alias] = entry[property]!.DeepClone();
        entry.Remove(property);
        string text = root.ToJsonString();
        var historical = RetailFixtureManifest.ReadEmbedded(text, Hash(Encoding.UTF8.GetBytes(text)));
        await Assert.That(historical.Text).IsEqualTo(text);
        await Assert.That(() => historical.ReadFileNames()).Throws<InvalidDataException>();
    }

    [Test]
    public async Task PhysicalSelectionRejectsAStaleCanonicalDigestShadowedByACorrectAlias()
    {
        var root = WithFiles();
        var entry = root["fixtures"]![0]!.AsObject();
        string id = entry["id"]!.GetValue<string>();
        string correct = entry["sha256"]!.GetValue<string>();
        entry["sha256"] = new string('0', 64);
        entry["Sha256"] = correct;
        string text = root.ToJsonString();
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        var historical = RetailFixtureManifest.ReadEmbedded(text, Hash(bytes));
        await Assert.That(historical.Text).IsEqualTo(text);
        await Assert.That(historical.Fixtures[id].Sha256).IsEqualTo(correct);

        using var directory = new TemporaryDirectory();
        string path = directory.GetPath("manifest.json");
        await File.WriteAllBytesAsync(path, bytes);
        var physical = await RetailFixtureManifest.ReadAsync(path, Hash(bytes), CancellationToken.None);
        await Assert.That(() => physical.ReadFileNames()).Throws<InvalidDataException>();
    }

    [Test]
    public async Task PhysicalSelectionRejectsACaseCollisionAtTheManifestRoot()
    {
        var root = WithFiles();
        root["Fixtures"] = new JsonArray();
        string text = root.ToJsonString();
        var historical = RetailFixtureManifest.ReadEmbedded(text, Hash(Encoding.UTF8.GetBytes(text)));
        await Assert.That(historical.Fixtures.Count).IsEqualTo(4);
        await Assert.That(() => historical.ReadFileNames()).Throws<InvalidDataException>();
    }

    [Test]
    public async Task HistoricalPolicyDoesNotRequireOrInterpretTheFileField()
    {
        var root = WithFiles();
        foreach (var item in root["fixtures"]!.AsArray())
            item!.AsObject().Remove("file");
        string withoutFiles = root.ToJsonString();
        foreach (var item in root["fixtures"]!.AsArray())
            item!["file"] = 42;
        foreach (string text in new[] { withoutFiles, root.ToJsonString() })
        {
            var manifest = RetailFixtureManifest.ReadEmbedded(text, Hash(Encoding.UTF8.GetBytes(text)));
            await Assert.That(manifest.Fixtures.Count).IsEqualTo(4);
            await Assert.That(() => manifest.ReadFileNames()).Throws<InvalidDataException>();
        }
    }
}
