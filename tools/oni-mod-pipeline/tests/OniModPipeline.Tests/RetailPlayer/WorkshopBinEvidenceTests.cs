using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopBinEvidenceTests
{
    internal static JsonElement View(bool edited = false, Action<JsonObject>? change = null, string suffix = "\u00B0C")
    {
        var facts = JsonSerializer.SerializeToNode(new
        {
            world = 0, cell = 137495, binId = 78, prefab = "StorageLocker",
            lowK = edited ? 223 : 243, highK = edited ? 278 : 293,
            unit = "celsius", nativeUnitSuffix = suffix,
            lowText = edited ? "-50" : "-30", highText = edited ? "5" : "20",
            lowLabel = "At least", highLabel = "Below", lowUnit = suffix, highUnit = suffix,
            focused = false, feedbackActive = false,
            camera = new { x = 81.5, y = 110, z = -30, zoom = 5 },
            viewport = new { width = 1280, height = 720 },
            panelRect = new { x = 980, y = 100, width = 300, height = 620 },
            lowRect = new { x = 1010, y = 180, width = 82, height = 28 },
            highRect = new { x = 1092, y = 180, width = 85, height = 28 }
        })!.AsObject();
        change?.Invoke(facts);
        return JsonSerializer.SerializeToElement(facts);
    }

    [Test]
    public async Task BothNativeCelsiusSpellingsKeepTheSameTopLeftRecorderCrops()
    {
        foreach (string suffix in new[] { "\u00B0C", "\u00BAC" })
        {
            var first = WorkshopBinEvidence.ReadFirst(View(suffix: suffix), 0, 1280, 720);
            first.RequireSame(View(suffix: suffix), 1280, 720);
            var second = first.ReadSecond(View(true, suffix: suffix), 1280, 720);
            second.RequireSame(View(true, suffix: suffix), 1280, 720);
            await Assert.That(second.World).IsEqualTo(0);
            await Assert.That(second.BinId).IsEqualTo(78);
            await Assert.That(first.Minimum).IsEqualTo(new Rectangle(1010, 180, 82, 28));
            await Assert.That(first.Maximum).IsEqualTo(new Rectangle(1092, 180, 85, 28));
        }
    }

    [Test]
    public async Task EveryDisplayedAndCommittedFactIsRequired()
    {
        var zero = WorkshopBinEvidence.ReadFirst(View(change: f => f["binId"] = 0), 0, 1280, 720);
        await Assert.That(zero.BinId).IsEqualTo(0);
        Action<JsonObject>[] changes =
        [
            f => f["world"] = 1, f => f["cell"] = 137496,
            f => f["binId"] = -1, f => f["prefab"] = "StorageBin", f => f["lowK"] = 242,
            f => f["highK"] = 294, f => f["unit"] = "kelvin", f => f["lowText"] = "-50",
            f => f["highText"] = "5", f => f["lowLabel"] = "Above", f => f["highLabel"] = "At most",
            f => f["lowUnit"] = "C", f => f["highUnit"] = "\u00BAC", f => f["focused"] = true,
            f => f["feedbackActive"] = true, f => f["focused"] = "false", f => f["lowK"] = "243",
            f => f.Remove("lowLabel"), f => f["extra"] = false, f => f["camera"] = null,
            f => f["camera"]!["x"] = "NaN", f => f["camera"]!["zoom"] = 0,
            f => f["camera"]!["zoom"] = -1, f => f["camera"]!["y"] = JsonNode.Parse("1e400"),
            f => f["viewport"]!["height"] = 721, f => f["viewport"]!["extra"] = 1,
            f => f["camera"]!["extra"] = 1, f => f["lowRect"]!["extra"] = 1
        ];
        foreach (var change in changes)
            await Assert.That(() => WorkshopBinEvidence.ReadFirst(View(change: change), 0, 1280, 720))
                .Throws<InvalidDataException>();
        await Assert.That(() => WorkshopBinEvidence.ReadFirst(View(suffix: "C"), 0, 1280, 720)).Throws<InvalidDataException>();
        await Assert.That(() => WorkshopBinEvidence.ReadFirst(View(), 1, 1280, 720)).Throws<InvalidDataException>();
        await Assert.That(() => WorkshopBinEvidence.ReadFirst(View(), 0, 1281, 720)).Throws<InvalidDataException>();
        string duplicate = """{"world":1,""" + View().GetRawText()[1..];
        using var document = JsonDocument.Parse(duplicate);
        await Assert.That(() => WorkshopBinEvidence.ReadFirst(document.RootElement, 0, 1280, 720))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task NoClippingOverlapOrWrappedCoordinatesCanReachTheRecorder()
    {
        Action<JsonObject>[] changes =
        [
            f => f["panelRect"]!["width"] = 301, f => f["panelRect"]!["y"] = -1,
            f => f["lowRect"]!["x"] = 979, f => f["highRect"]!["y"] = 99,
            f => f["highRect"]!["x"] = 1091, f => f["lowRect"]!["height"] = 0,
            f => f["highRect"]!["width"] = -1, f => f["lowRect"]!["x"] = 1009.5,
            f => f["panelRect"]!["height"] = int.MaxValue, f => f["highRect"]!["width"] = int.MaxValue,
            f => f["lowRect"]!["x"] = int.MaxValue, f => f["lowRect"]!["y"] = 2147483648L
        ];
        foreach (var change in changes)
            await Assert.That(() => WorkshopBinEvidence.ReadFirst(View(change: change), 0, 1280, 720))
                .Throws<InvalidDataException>();
    }

    [Test]
    public async Task AnOtherwiseValidViewCannotReplaceTheOriginalBinPoseOrLayout()
    {
        var first = WorkshopBinEvidence.ReadFirst(View(), 0, 1280, 720);
        var second = first.ReadSecond(View(true), 1280, 720);
        Action<JsonObject>[] changes =
        [
            f => f["binId"] = 79, f => f["camera"]!["x"] = 81.500001, f => f["camera"]!["zoom"] = 6,
            f => f["panelRect"]!["width"] = 299, f => f["lowRect"]!["y"] = 181, f => f["highRect"]!["x"] = 1093
        ];
        foreach (var change in changes)
        {
            WorkshopBinEvidence.ReadFirst(View(change: change), 0, 1280, 720);
            await Assert.That(() => first.RequireSame(View(change: change), 1280, 720)).Throws<InvalidDataException>();
            await Assert.That(() => first.ReadSecond(View(true, change), 1280, 720)).Throws<InvalidDataException>();
            await Assert.That(() => second.RequireSame(View(true, change), 1280, 720)).Throws<InvalidDataException>();
        }
        await Assert.That(() => first.ReadSecond(View(true, suffix: "\u00BAC"), 1280, 720)).Throws<InvalidDataException>();
        await Assert.That(() => first.ReadSecond(View(true, f => f["viewport"]!["width"] = 1281), 1281, 720))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task StaleOrPartiallyUpdatedRangesCannotSubstituteForEitherHold()
    {
        var first = WorkshopBinEvidence.ReadFirst(View(), 0, 1280, 720);
        await Assert.That(() => first.RequireSame(View(true), 1280, 720)).Throws<InvalidDataException>();
        await Assert.That(() => first.ReadSecond(View(), 1280, 720)).Throws<InvalidDataException>();
        Action<JsonObject>[] stale =
        [
            f => f["lowText"] = "-30", f => f["highText"] = "20", f => f["lowK"] = 243, f => f["highK"] = 293
        ];
        foreach (var change in stale)
            await Assert.That(() => first.ReadSecond(View(true, change), 1280, 720)).Throws<InvalidDataException>();
        var second = first.ReadSecond(View(true), 1280, 720);
        await Assert.That(() => second.RequireSame(View(), 1280, 720)).Throws<InvalidDataException>();
        await Assert.That(() => second.ReadSecond(View(true), 1280, 720)).Throws<InvalidOperationException>();
    }
}
