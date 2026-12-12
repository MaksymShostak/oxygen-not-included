using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SaveFixtureInspectorTests
{
    [Test]
    [Arguments("distinct", true)]
    [Arguments("missing-tile", false)]
    [Arguments("both-disabled", false)]
    [Arguments("unknown-component-layout", false)]
    [Arguments("legacy-36", true)]
    public async Task Read_UsesTheProducerSchemaAndIndependentObjectGroups(string fixture, bool distinct)
    {
        using var temp = new TemporaryDirectory();
        string path = temp.GetPath("colony.sav"); var bytes = Save(fixture); File.WriteAllBytes(path, bytes);
        string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var result = SaveFixtureInspector.Read(path, digest, CancellationToken.None);
        if (fixture == "legacy-36") await Assert.That(result.Minor).IsEqualTo(36);
        await Assert.That(result.Sha256).IsEqualTo(digest);
        await Assert.That(result.PersistenceFixture).IsEqualTo(distinct ? "distinct-producer-bounds-present" : "unavailable");
        await Assert.That(result.Targets[0].SavedId).IsEqualTo(101);
        if (distinct) await Assert.That((result.Targets[0].LowK, result.Targets[0].HighK)).IsEqualTo(((int?)250, (int?)295));
        await Assert.That(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))).IsEqualTo(digest);
    }

    [Test]
    [Arguments("wrong-hash")]
    [Arguments("duplicate-directory")]
    [Arguments("bad-component-size")]
    [Arguments("empty-colony")]
    public async Task Read_RejectsAmbiguousTruncatedOrMismatchedInput(string fixture)
    {
        using var temp = new TemporaryDirectory();
        string path = temp.GetPath("colony.sav"); var bytes = Save(fixture); File.WriteAllBytes(path, bytes);
        string hash = fixture == "wrong-hash" ? new string('0', 64) : Convert.ToHexStringLower(SHA256.HashData(bytes));
        await Assert.That(() => SaveFixtureInspector.Read(path, hash, CancellationToken.None)).Throws<InvalidDataException>();
    }

    internal static byte[] Save(string fixture, int producerBuild = 744825, int binId = 101, int tileId = 102)
    {
        using var stream = new MemoryStream(); using var file = new BinaryWriter(stream, Encoding.UTF8, true);
        int minor = fixture == "legacy-36" ? 36 : 38;
        var header = JsonSerializer.SerializeToUtf8Bytes(new { saveMajorVersion = 7, saveMinorVersion = minor,
            colonyGuid = fixture == "empty-colony" ? Guid.Empty.ToString() : "67cf8ece-a104-4521-a276-69ad75009c7f", dlcIds = new[] { "EXPANSION1_ID" } });
        file.Write(producerBuild); file.Write(header.Length); file.Write(1); file.Write(1); file.Write(header);
        void Text(BinaryWriter w, string value) { var s = Encoding.UTF8.GetBytes(value); w.Write(s.Length); w.Write(s); }
        const string limit = "DeliveryTemperatureLimit.TemperatureLimit";
        file.Write(2);
        foreach (var (type, fields) in new[] { ("KPrefabID", new[] { "InstanceID" }), (limit, new[] { "highLimit", fixture == "unknown-component-layout" ? "other" : "lowLimit" }) })
        {
            Text(file, type); file.Write(fields.Length); file.Write(0);
            foreach (string field in fields) { Text(file, field); file.Write((byte)6); }
        }
        using (var z = new ZLibStream(stream, CompressionLevel.Fastest, true))
        using (var body = new BinaryWriter(z))
        {
            void Target(BinaryWriter w, int index, bool stored, bool disabledControl = false)
            {
                w.Write(new byte[41]); w.Write(stored ? 2 : 1); Text(w, "KPrefabID"); w.Write(4);
                w.Write(disabledControl ? binId + 1 : index == 0 ? binId : tileId);
                if (!stored) return;
                Text(w, limit); w.Write(fixture == "bad-component-size" ? 480 : 8);
                w.Write(disabledControl || fixture == "both-disabled" ? 0 : 295 + index);
                int low = fixture == "equal-bin" && index == 0 ? 295 : 250 + index;
                if (disabledControl) low = fixture == "invalid-disabled-control" ? -1 : 0;
                w.Write(low);
            }
            void Marker() { body.Write("KSAV"u8); body.Write(7); body.Write(minor); }
            Marker(); int count = fixture == "missing-tile" ? 1 : 2; body.Write(count);
            for (int i = 0; i < count; i++)
            {
                using var buffer = new MemoryStream(); using var w = new BinaryWriter(buffer, Encoding.UTF8, true);
                int targets = 1;
                Target(w, i, stored: true);
                if (i == 1 && fixture == "duplicate-unconfigured-tile")
                {
                    Target(w, i, stored: false);
                    targets++;
                }
                if (i == 0 && fixture is "invalid-disabled-control" or "duplicate-unconfigured-control")
                {
                    Target(w, i, stored: true, disabledControl: true);
                    targets++;
                    if (fixture == "duplicate-unconfigured-control")
                    {
                        Target(w, i, stored: false, disabledControl: true);
                        targets++;
                    }
                }
                w.Flush();
                Text(body, i == 0 ? "StorageLocker" : "StorageTile"); body.Write(targets); body.Write((int)buffer.Length); body.Write(buffer.ToArray());
            }
            if (fixture == "duplicate-directory") Marker();
        }
        file.Flush(); return stream.ToArray();
    }
}
