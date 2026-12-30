using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using Recovery = MaksymShostak.OniModPipeline.RetailPlayer.RetailAttemptLease.MediaRecovery;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopMediaRecoveryTests
{
    private sealed class Profile : IDisposable
    {
        private readonly TemporaryDirectory temp = new();
        internal RetailProfilePaths Paths { get; }
        internal string Registry => Path.Combine(Paths.KleiRoot, "mods", "mods.json");
        internal string Options => Path.Combine(Paths.KleiRoot, "mods", "config", "DeliveryTemperatureLimit", "config.json");
        internal string Log => Path.Combine(Paths.PersistentData, "Player.log");
        internal string Lease => Path.Combine(Paths.LeaseRoot, "profile.lock");
        internal string Record => Path.Combine(Paths.LeaseRoot, "active-attempt.json");
        internal string Root(string id) => Path.Combine(Paths.LeaseRoot, "attempts", id, "media");
        internal bool Running;
        internal void CheckClosed() { if (Running) throw new InvalidOperationException(); }

        internal Profile(bool withOptions = true)
        {
            Paths = new(temp.Path, temp.GetPath("Documents"), temp.GetPath("Local"));
            Directory.CreateDirectory(Path.GetDirectoryName(withOptions ? Options : Registry)!);
            Directory.CreateDirectory(Paths.PersistentData);
            File.WriteAllText(Registry, "choices");
            if (withOptions) File.WriteAllText(Options, "original");
        }

        public void Dispose() => temp.Dispose();
    }

    private static MediaSurfaceChecks Verified(string id) => new(id, LocalTrees: true, UnityPreferences: true,
        SavesAndHistory: true, ProcessesAndSteam: true);

    private static readonly RetailFixtureManifest.Fixture Delivery = new("blueprints-delivery", new string('a', 64), 764961, 4);

    private const int Anchor = 137495, Width = 256, ColdCell = Anchor + 7 * Width;

    private static JsonNode Room(bool enabled) => JsonSerializer.SerializeToNode(new
    {
        world = 0, anchorCell = Anchor, cell = ColdCell, binId = 78, prefab = "StorageLocker",
        priority = 9, capacityKg = 1000, storedKg = 0, dirtEnabled = enabled, filterCount = enabled ? 1 : 0,
        floorCells = Enumerable.Range(ColdCell - Width - 6, 15),
        ladderCells = Enumerable.Range(0, 8).Select(y => Anchor - 7 + y * Width),
        wheatCells = Enumerable.Range(ColdCell - 5, 3),
        cold = new { id = 80, cell = ColdCell - 2, massKg = 200, temperatureK = 253.15, element = "Dirt" },
        hot = new { id = 81, cell = ColdCell + 2, massKg = 200, temperatureK = 368.15, element = "Dirt" }
    })!;

    private static JsonObject HaulFrame(JsonObject held, int step)
    {
        bool cleared = step == 18;
        double endTime = cleared ? 35 : 25;
        int[] sources = cleared ? [80, 81] : [80];
        var frame = held.DeepClone().AsObject();
        frame.Remove("room");
        frame["kind"] = "media-haul-view";
        frame["step"] = step;
        frame["frame"] = 100 + step;
        frame["render"] = 50 + step;
        frame["timeBits"] = BitConverter.DoubleToInt64Bits(endTime);
        frame["hover"] = cleared ? null : JsonSerializer.SerializeToNode(new
        {
            id = 81, cell = ColdCell + 2, element = "Dirt", temperatureK = 368.15, text = "<b>Dirt</b> 95 °C"
        });
        frame["delivery"] = JsonSerializer.SerializeToNode(new
        {
            world = 0, binId = 78, cell = ColdCell, priority = 9, capacityKg = 1000,
            storedKg = cleared ? 400 : 200, freeKg = cleared ? 600 : 800, filterCount = 1, dirtEnabled = true,
            lowK = 223, highK = cleared ? 0 : 278, startTime = 12.75, endTime, clearTime = cleared ? 25 : (int?)null,
            hot = cleared ? null : new
            {
                id = 81, cell = ColdCell + 2, massKg = 200, temperatureK = 368.15, element = "Dirt",
                worker = 90, pileReachable = true, binReachable = true, reservedKg = 0, unreservedKg = 200, freeKg = 800
            },
            decisions = new[] { new
            {
                world = 0, binId = 78, cell = ColdCell, source = 81, item = 81, pickupCell = ColdCell + 2,
                kg = 200, kelvin = 368.15, time = 13, originalRan = true, beforeProduct = true, afterProduct = false, allowed = false
            } },
            takes = sources.Select((source, i) => new
            {
                source, item = source, takenItem = source, pickupCell = ColdCell + (i == 0 ? -2 : 2),
                inputKg = 200, takenKg = 200, remainingKg = 0, kelvin = i == 0 ? 253.15 : 368.15,
                time = 17 + 10 * i, originalRan = true, delivery = true, worker = 90, chore = 91 + i
            }),
            transfers = sources.Select((source, i) => new
            {
                world = 0, binId = 78, cell = ColdCell, phase = i == 0 ? "bounded" : "relaxed",
                assignmentPhase = i == 0 ? "bounded" : "relaxed", nativeTakeStore = true, element = "Dirt",
                assignmentWorld = 0, workerWorldAtDeposit = 0, source, item = source, worker = 90, chore = 91 + i,
                choreStart = 16 + 10 * i, time = 20 + 10 * i, kelvin = i == 0 ? 253.15 : 368.15,
                kg = 200, beforeKg = 200 * i, afterKg = 200 * (i + 1)
            })
        });
        return frame;
    }

    [Test]
    [Arguments(3, "blueprints-delivery")]
    [Arguments(4, "blueprints-cold")]
    [Arguments(5, "blueprints-haul")]
    public async Task MediaIdentity_RequiresTheExactPermitAndOnlyTheTwoEnabledLocalModules(int protocol, string sceneId)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        bool coldRoom = protocol >= 4, haul = protocol == 5;
        var permit = owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2), coldRoom, haul);
        var assembly = typeof(WorkshopMediaRecoveryTests).Assembly;
        string hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(assembly.Location)));
        JsonObject Module(string path, string name, bool executing)
        {
            Directory.CreateDirectory(path);
            string file = Path.Combine(path, name + ".dll");
            File.Copy(assembly.Location, file);
            return new JsonObject { ["id"] = "MaksymShostak." + name, ["name"] = name, ["path"] = file,
                ["moduleId"] = assembly.ManifestModule.ModuleVersionId.ToString("D"), ["sha256"] = hash,
                ["local"] = true, ["executing"] = executing };
        }
        string log = Path.Combine(p.Root(owner.AttemptId), "Player.log");
        var runtime = new SmokeRuntimeIdentity(hash, p.Paths.KleiRoot, p.Paths.PersistentData, log, false,
            p.Paths.ProductDirectory, hash, p.Paths.CompanionDirectory, hash);
        var request = JsonSerializer.SerializeToNode(permit.Identify())!;
        await Assert.That(request["step"]!.GetValue<int>()).IsEqualTo(1);
        await Assert.That(request["kind"]!.GetValue<string>()).IsEqualTo("media-identify");
        await Assert.That(request["mediaProtocol"]!.GetValue<int>()).IsEqualTo(protocol);
        await Assert.That(request["scene"]!.GetValue<string>()).IsEqualTo(sceneId);
        var reply = new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "media-identity", ["mediaProtocol"] = protocol, ["step"] = 2,
            ["attemptId"] = owner.AttemptId, ["nonce"] = permit.Nonce, ["scene"] = sceneId,
            ["scenario"] = "workshop-media", ["profileScope"] = "shared-profile-workshop-media", ["playerMode"] = "windowed",
            ["fixtureSha256"] = Delivery.Sha256, ["processId"] = 77, ["gameBuild"] = 766861, ["gameSha256"] = hash,
            ["privateHistoryProtocol"] = 1, ["kleiRoot"] = p.Paths.KleiRoot, ["modsRoot"] = Path.Combine(p.Paths.KleiRoot, "mods"),
            ["persistentData"] = p.Paths.PersistentData, ["logPath"] = log, ["batch"] = false, ["batchSwitch"] = false,
            ["noGraphicsSwitch"] = false, ["displayMode"] = "Windowed", ["graphicsDevice"] = "Direct3D11",
            ["activeMods"] = new JsonArray("MaksymShostak.DeliveryTemperatureLimit", "MaksymShostak.OniPlayerTests"),
            ["activeDlc"] = new JsonArray("COSMETIC1_ID", "DLC4_ID", "DLC3_ID", "DLC2_ID", "DLC5_ID", "EXPANSION1_ID", "COSMETIC2_ID"),
            ["modules"] = new JsonArray(Module(p.Paths.ProductDirectory, "DeliveryTemperatureLimit", false),
                Module(p.Paths.CompanionDirectory, "OniPlayerTests", true)), ["steamCloudEnabled"] = null
        };
        void Check(JsonObject frame) => permit.VerifyIdentity(JsonSerializer.SerializeToElement(frame), runtime, 77);
        Check(reply);
        reply["activeDlc"]!.AsArray().RemoveAt(6);
        reply["activeDlc"]!.AsArray().RemoveAt(0);
        Check(reply);
        Action<JsonObject>[] changes =
        [
            f => f["step"] = 1, f => f["mediaProtocol"] = 2, f => f["mediaProtocol"] = 1, f => f["nonce"] = "stale",
            f => f.Remove("mediaProtocol"), f => f["mediaProtocol"] = "1", f => f["step"] = 3,
            f => f["attemptId"] = "stale", f => f["scene"] = "other", f => f["scenario"] = "smoke",
            f => f["kind"] = "identity", f => f["fixtureSha256"] = new string('b', 64), f => f["processId"] = 76,
            f => f["profileScope"] = "isolated", f => f["playerMode"] = "batch", f => f["displayMode"] = "FullScreenWindow",
            f => f["batchSwitch"] = true, f => f["graphicsDevice"] = "Null", f => f["gameSha256"] = new string('b', 64),
            f => f["modules"]![0]!["local"] = false, f => f["modules"]![1]!["executing"] = false,
            f => f["modules"]![0]!["sha256"] = new string('c', 64), f => f["activeMods"]!.AsArray().Add("unrelated"),
            f => f["activeDlc"]!.AsArray().Add("DLC6_ID"), f => f["activeDlc"]!.AsArray().RemoveAt(0),
            f => f["activeDlc"]!.AsArray().Add("DLC2_ID"), f => f["savePlan"] = new JsonObject()
        ];
        foreach (var change in changes)
        {
            var invalid = reply.DeepClone().AsObject();
            change(invalid);
            await Assert.That(() => Check(invalid)).Throws<InvalidDataException>();
        }
        WorkshopMediaScene Start() => permit.VerifyIdentity(JsonSerializer.SerializeToElement(reply), runtime, 77);
        var scene = Start();
        var load = JsonSerializer.SerializeToNode(scene.Load())!.AsObject();
        await Assert.That(load["kind"]!.GetValue<string>()).IsEqualTo("media-load");
        await Assert.That(load["step"]!.GetValue<int>()).IsEqualTo(3);
        await Assert.That(load["session"]!.GetValue<string>()).IsNotEqualTo(
            JsonSerializer.SerializeToNode(Start().Load())!["session"]!.GetValue<string>());
        var held = load.DeepClone().AsObject();
        held["kind"] = "media-held";
        held["step"] = 4;
        held["generation"] = 1;
        held["world"] = 0;
        held["game"] = -42;
        held["timeBits"] = BitConverter.DoubleToInt64Bits(12.75);
        held["frame"] = 100;
        held["paused"] = true;
        held["modal"] = false;
        if (coldRoom) held["room"] = Room(false);
        void Accept(JsonObject sample) => scene.AcceptHeld(JsonSerializer.SerializeToElement(sample));
        Accept(held);
        var quit = JsonSerializer.SerializeToNode(scene.Quit())!;
        await Assert.That(quit["kind"]!.GetValue<string>()).IsEqualTo("media-quit");
        await Assert.That(quit["step"]!.GetValue<int>()).IsEqualTo(5);
        await Assert.That(quit["session"]!.GetValue<string>()).IsEqualTo(load["session"]!.GetValue<string>());
        var detached = held.DeepClone().AsObject();
        detached.Remove("room");
        detached["kind"] = "media-detached";
        detached["step"] = 6;
        detached["frame"] = 102;
        detached["detached"] = true;
        scene.AcceptDetached(JsonSerializer.SerializeToElement(detached));
        scene.VerifyExit(0, Convert.ToHexString(SHA256.HashData(new byte[] { 1 })));
        await Assert.That(() => scene.Quit()).Throws<InvalidOperationException>();
        await Assert.That(() => Start().Quit()).Throws<InvalidOperationException>();
        Action<JsonObject>[] drift =
        [
            f => f["step"] = 4, f => f["session"] = Guid.NewGuid().ToString("N"), f => f["world"] = 1,
            f => f["game"] = -43, f => f["generation"] = 2, f => f["timeBits"] = BitConverter.DoubleToInt64Bits(12.76),
            f => f["frame"] = 100, f => f["paused"] = false, f => f["modal"] = true, f => f["detached"] = false,
            f => f["nonce"] = "changed", f => f["scene"] = "other", f => f["mediaProtocol"] = 1, f => f["extra"] = true
        ];
        foreach (var change in drift)
        {
            scene = Start();
            var session = JsonSerializer.SerializeToNode(scene.Load())!["session"]!.GetValue<string>();
            held["session"] = session;
            detached["session"] = session;
            Accept(held);
            _ = scene.Quit();
            var invalid = detached.DeepClone().AsObject();
            change(invalid);
            await Assert.That(() => scene.AcceptDetached(JsonSerializer.SerializeToElement(invalid))).Throws<InvalidDataException>();
            await Assert.That(() => scene.AcceptDetached(JsonSerializer.SerializeToElement(detached))).Throws<InvalidOperationException>();
        }
        scene = Start();
        _ = scene.Load();
        await Assert.That(() => Accept(held)).Throws<InvalidDataException>();
        await Assert.That(() => scene.Quit()).Throws<InvalidOperationException>();
        foreach (var (code, outcome) in new (int, byte[]?)[]
            { (1, [1]), (0, null), (0, []), (0, [0]), (0, [1, 0]), (0, [1, 1]) })
        {
            scene = Start();
            var session = JsonSerializer.SerializeToNode(scene.Load())!["session"]!.GetValue<string>();
            held["session"] = session;
            detached["session"] = session;
            Accept(held);
            _ = scene.Quit();
            scene.AcceptDetached(JsonSerializer.SerializeToElement(detached));
            string? digest = outcome == null ? null : Convert.ToHexString(SHA256.HashData(outcome));
            await Assert.That(() => scene.VerifyExit(code, digest)).Throws<InvalidDataException>();
        }
        // Each render and confirmation belongs to one session, shot and exact transition.
        JsonObject Sample(int step)
        {
            var sample = held.DeepClone().AsObject();
            sample["kind"] = "media-view";
            sample["step"] = step;
            sample["frame"] = 100 + step;
            sample["render"] = 50 + step;
            sample["shot"] = step < 10 ? "before" : "after";
            sample["view"] = JsonSerializer.SerializeToNode(WorkshopBinEvidenceTests.View(step >= 10));
            if (coldRoom)
            {
                sample["room"] = Room(true);
                sample["view"]!["cell"] = ColdCell;
            }
            return sample;
        }
        void Begin()
        {
            scene = Start();
            held["session"] = JsonSerializer.SerializeToNode(scene.Load())!["session"]!.GetValue<string>();
            Accept(held);
        }
        void View(JsonObject sample) => scene.AcceptView(JsonSerializer.SerializeToElement(sample), 1280, 720);
        if (coldRoom)
        {
            foreach (var change in new Action<JsonObject>[] { f => f.Remove("room"), f => f["room"] = Room(true) })
            {
                scene = Start();
                var invalid = held.DeepClone().AsObject();
                invalid["session"] = JsonSerializer.SerializeToNode(scene.Load())!["session"]!.DeepClone();
                change(invalid);
                await Assert.That(() => Accept(invalid)).Throws<InvalidDataException>();
            }
            foreach (var change in new Action<JsonObject>[]
            {
                f => f.Remove("room"), f => f["room"] = Room(false), f => f["room"]!["filterCount"] = 2,
                f => f["room"]!["cold"]!["temperatureK"] = 368.15, f => f["room"]!["hot"]!["id"] = 82,
                f => f["room"]!["binId"] = 79, f => f["view"]!["binId"] = 79, f => f["view"]!["cell"] = Anchor
            })
            {
                Begin();
                _ = scene.Prepare();
                var invalid = Sample(6);
                change(invalid);
                await Assert.That(() => View(invalid)).Throws<InvalidDataException>();
            }
        }
        foreach (var change in new Action<JsonObject>[]
        {
            f => f["frame"] = 106, f => f["render"] = 56, f => f["shot"] = "after",
            f => f["session"] = "foreign", f => f["step"] = 6, f => f["game"] = -43,
            f => f["view"]!["binId"] = 79, f => f["view"]!["viewport"]!["width"] = 1279,
            f => f["modal"] = true, f => f["paused"] = false, f => f["nonce"] = "foreign"
        })
        {
            Begin();
            _ = scene.Prepare();
            View(Sample(6));
            _ = scene.Confirm();
            var invalid = Sample(8);
            change(invalid);
            await Assert.That(() => View(invalid)).Throws<InvalidDataException>();
            await Assert.That(() => scene.Prepare()).Throws<InvalidOperationException>();
        }
        Begin();
        _ = scene.Prepare();
        View(Sample(6));
        await Assert.That(() => scene.Prepare()).Throws<InvalidOperationException>();
        async Task CaptureBin()
        {
            Begin();
            foreach (int step in new[] { 5, 7, 9, 11 })
            {
                bool confirm = step is 7 or 11;
                var command = JsonSerializer.SerializeToNode(confirm ? scene.Confirm() : scene.Prepare())!;
                await Assert.That(command["step"]!.GetValue<int>()).IsEqualTo(step);
                await Assert.That(command["kind"]!.GetValue<string>()).IsEqualTo(confirm ? "media-confirm" : "media-prepare");
                await Assert.That(command["shot"]!.GetValue<string>()).IsEqualTo(step < 9 ? "before" : "after");
                View(Sample(step + 1));
            }
        }
        void ObserveHaul(JsonObject frame) => scene.AcceptHaul(JsonSerializer.SerializeToElement(frame));
        if (haul)
        {
            foreach (var (step, change) in new (int, Action<JsonObject>)[]
            {
                (14, f => f["paused"] = false),
                (14, f => f["delivery"]!["takes"]![0]!["source"] = 81),
                (14, f => f["delivery"]!["decisions"]![0]!["beforeProduct"] = false),
                (14, f => f["delivery"]!["decisions"]![0]!["allowed"] = true),
                (14, f => f["delivery"]!["hot"]!["massKg"] = 199),
                (14, f => f["delivery"]!["hot"]!["reservedKg"] = 1),
                (14, f => f["delivery"]!["hot"]!["unreservedKg"] = 199),
                (14, f => f["delivery"]!["hot"]!["pileReachable"] = false),
                (14, f => f["delivery"]!["hot"]!["binReachable"] = false),
                (14, f => f["delivery"]!["hot"]!["worker"] = 99),
                (14, f => f["delivery"]!["hot"]!["freeKg"] = 199),
                (14, f => f["hover"]!["id"] = 80),
                (14, f => f["hover"]!["text"] = "Dirt"),
                (16, f => f["timeBits"] = BitConverter.DoubleToInt64Bits(26)),
                (16, f => f["hover"]!["text"] = "Dirt 94 °C"),
                (16, f => f["delivery"]!["hot"]!["reservedKg"] = 1),
                (16, f => f["delivery"]!["hot"]!["pileReachable"] = false),
                (18, f => f["delivery"]!["transfers"]![1]!["source"] = 80),
                (18, f => f["delivery"]!["transfers"]![1]!["nativeTakeStore"] = false),
                (18, f => f["delivery"]!["takes"]!.AsArray().RemoveAt(0)),
                (18, f => f["delivery"]!["transfers"]![0]!["worker"] = 99)
            })
            {
                await CaptureBin();
                for (int replyStep = 14; replyStep < step; replyStep += 2)
                {
                    _ = scene.AdvanceHaul();
                    ObserveHaul(HaulFrame(held, replyStep));
                }
                _ = scene.AdvanceHaul();
                var invalid = HaulFrame(held, step);
                change(invalid);
                await Assert.That(() => ObserveHaul(invalid)).Throws<InvalidDataException>();
                await Assert.That(scene.CanQuit).IsFalse();
            }
        }
        async Task CompleteCapture()
        {
            await CaptureBin();
            if (haul)
            {
                foreach (var (step, kind) in new[] { (13, "media-haul"), (15, "media-check-haul"), (17, "media-clear") })
                {
                    var command = JsonSerializer.SerializeToElement(scene.AdvanceHaul());
                    await Assert.That(command.GetProperty("step").GetInt32()).IsEqualTo(step);
                    await Assert.That(command.GetProperty("kind").GetString()).IsEqualTo(kind);
                    ObserveHaul(HaulFrame(held, step + 1));
                }
            }
            int quitStep = haul ? 19 : 13;
            var close = JsonSerializer.SerializeToElement(scene.Quit());
            await Assert.That(close.GetProperty("step").GetInt32()).IsEqualTo(quitStep);
            await Assert.That(close.GetProperty("kind").GetString()).IsEqualTo("media-quit");
            detached["session"] = held["session"]!.DeepClone();
            detached["step"] = quitStep + 1;
            detached["frame"] = 101 + quitStep;
            detached["timeBits"] = haul ? BitConverter.DoubleToInt64Bits(35) : held["timeBits"]!.DeepClone();
            scene.AcceptDetached(JsonSerializer.SerializeToElement(detached));
        }
        await CompleteCapture();
        var take = scene.VerifyExit(0, Convert.ToHexString(SHA256.HashData(new byte[] { 1 })));
        await Assert.That(take!.Views.Length).IsEqualTo(4);
        if (haul)
        {
            await Assert.That(take.Hauls!.Select(h => h.Delivery.GetProperty("storedKg").GetInt32())
                .SequenceEqual([200, 200, 400])).IsTrue();
            await Assert.That(take.ImageRoles!["02-delivery.png"]).IsEqualTo("02");
        }
        else await Assert.That(take.Hauls).IsNull();
        await Assert.That(take.CoverRoom.HasValue).IsEqualTo(coldRoom);
        await Assert.That(take.Views.All(v => v.Room.HasValue == coldRoom)).IsTrue();
        if (coldRoom)
        {
            await Assert.That(take.CoverRoom!.Value.GetProperty("dirtEnabled").GetBoolean()).IsFalse();
            await Assert.That(take.Views.All(v => v.Room!.Value.GetProperty("dirtEnabled").GetBoolean())).IsTrue();
        }
        await Assert.That(take.Session).IsEqualTo(held["session"]!.GetValue<string>());
        await Assert.That(take.Views[3].Frame).IsEqualTo(112);
        await Assert.That(take.Views[3].Render).IsEqualTo(62);
        var facts = JsonSerializer.Serialize(take);
        await Assert.That(facts.Contains(permit.Nonce, StringComparison.Ordinal)).IsFalse();
        await Assert.That(facts.Contains("kleiRoot", StringComparison.OrdinalIgnoreCase)).IsFalse();

        var started = DateTimeOffset.UtcNow.AddMinutes(-2);
        var shutdown = new WorkshopMediaScene.MediaQuit(77, started, 766861,
            "cba727d58fbf6deb267bae45fa79f00f1138c24b594902308da1ee90794ef9e5", started.AddSeconds(110), started.AddSeconds(119));
        var fault = new UnityShutdownFault(100, Guid.NewGuid(), 77, started, started.AddSeconds(115),
            "UnityPlayer.dll", "6000.3.17.850", "6a16aa52", "c0000005", "0000000000b1b0a1");
        const int crash = UnityShutdownFault.AccessViolation;
        string callback = MediaFileStamp.Hash([1]);
        await CompleteCapture();
        var crashed = scene.VerifyExit(crash, callback, shutdown, fault);
        await Assert.That(crashed!.ExitCode).IsEqualTo(crash);
        await Assert.That(crashed.ShutdownFault).IsEqualTo(fault);
        foreach (var other in new UnityShutdownFault?[]
        {
            null, fault with { FaultingOffset = "0000000000b1b0a2" }, fault with { ProcessId = 78 },
            fault with { ProcessStartedUtc = started.AddTicks(1) },
            fault with { OccurredUtc = shutdown.RequestedUtc.AddTicks(-1) },
            fault with { OccurredUtc = shutdown.ExitedUtc.AddTicks(1) }
        })
        {
            await CompleteCapture();
            await Assert.That(() => scene.VerifyExit(crash, callback, shutdown, other)).Throws<InvalidDataException>();
        }
        await CompleteCapture();
        await Assert.That(() => scene.VerifyExit(crash, MediaFileStamp.Hash([1, 0]), shutdown, fault)).Throws<InvalidDataException>();
        await CompleteCapture();
        await Assert.That(() => scene.VerifyExit(crash, callback, shutdown with { GameBuild = 766862 }, fault))
            .Throws<InvalidDataException>();
        await CompleteCapture();
        await Assert.That(() => scene.VerifyExit(crash, callback)).Throws<InvalidDataException>();

        // A failed recorder can still settle the owned peer, but cannot yield a take.
        Begin();
        _ = scene.Prepare();
        View(Sample(6));
        await Assert.That(scene.CanQuit).IsTrue();
        await Assert.That(JsonSerializer.SerializeToNode(scene.Quit())!["step"]!.GetValue<int>()).IsEqualTo(7);
        detached["session"] = held["session"]!.DeepClone();
        detached["step"] = 8;
        detached["timeBits"] = held["timeBits"]!.DeepClone();
        scene.AcceptDetached(JsonSerializer.SerializeToElement(detached));
        await Assert.That(scene.VerifyExit(0, Convert.ToHexString(SHA256.HashData(new byte[] { 1 })))).IsNull();
        owner.RevokeMedia();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task RecorderEffects_OnlyCommitWhileAuthorized(bool reserve, bool cancelDuringCheck)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        var permit = owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2));
        using var caller = new CancellationTokenSource();
        using var lifetime = new WorkshopPermitLifetime(caller.Token, default, TimeSpan.FromMinutes(2));
        await using var capture = new WorkshopCaptureLifetime(lifetime.Work, default, () => true,
            permit.DeadlineUtc, TimeSpan.FromMinutes(2));
        using var ready = new Barrier(2);
        void Meet()
        {
            if (!ready.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
        }
        bool invalid = false, cancel = false;
        var commands = new Recovery.CaptureCommands(owner, permit, lifetime, capture, new(),
            () =>
            {
                if (invalid) throw new InvalidDataException("lost window");
                if (cancel) caller.Cancel();
            }, () => { }, (_, _) =>
            {
                Meet();
                // Dispatch holds the real permit gate. Revoke before returning it to the waiting recorder.
                owner.RevokeMedia();
                return Task.CompletedTask;
            });
        int starts = 0;
        using var output = new TemporaryDirectory();
        string path = output.GetPath("before.png");
        void Effect()
        {
            if (reserve) commands.ReserveOutput(path).Dispose();
            else commands.StartRecorder(() => { starts++; return true; });
        }
        invalid = true;
        await Assert.That(Effect).Throws<InvalidDataException>();
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(starts).IsEqualTo(0);
        invalid = false;
        Effect();
        await Assert.That(File.Exists(path)).IsEqualTo(reserve);
        await Assert.That(starts).IsEqualTo(reserve ? 0 : 1);
        path = output.GetPath("after.png");
        if (cancelDuringCheck)
        {
            cancel = true;
            await Assert.That(Effect).Throws<OperationCanceledException>();
        }
        else
        {
            var queued = Task.Run(() => { Meet(); Effect(); });
            await commands.Dispatch(_ => new object());
            await Assert.That(async () => await queued).Throws<InvalidDataException>();
        }
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(starts).IsEqualTo(reserve ? 0 : 1);
    }

    [Test]
    public async Task RecorderCustody_ObserverQuitAndBlockedRevocationRetainTheUnresolvedChild()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2));
        var peer = new WorkshopMediaChildTests.Peer { Error = [1, 2], RefuseStop = true };
        var stream = new IOException("stream disposal failed");
        var observer = new TimeoutException("observer failed");
        var window = new IOException("window failed");
        var quit = new IOException("quit failed");
        using (File.Open(p.Record, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try
            {
                await owner.WithRevocationAsync(async custody =>
                {
                    try
                    {
                        async Task<int> RecordAsync()
                        {
                            using var output = new MemoryStream();
                            using var status = new MemoryStream();
                            try { await WorkshopMediaChild.DrainAsync(peer, output, 1, status, 1, default, custody); }
                            catch (WorkshopMediaChild.UnresolvedException) { throw stream; }
                            return 1;
                        }
                        return await custody.WithCleanupAsync(
                            () => custody.WithCleanupAsync(RecordAsync, () => ValueTask.FromException(observer)),
                            () => throw window);
                    }
                    catch (Exception failure) { throw new AggregateException(failure, quit); }
                });
                Assert.Fail("Unsettled capture was accepted.");
            }
            catch (AggregateException failure)
            {
                var errors = failure.Flatten().InnerExceptions;
                await Assert.That(errors.Count).IsEqualTo(6);
                var child = errors.OfType<WorkshopMediaChild.UnresolvedException>().Single();
                await Assert.That(child.Identity).IsEqualTo(peer.Identity);
                await Assert.That(child.InnerException!.ToString()).Contains("stop refused");
                foreach (Exception expected in new Exception[] { stream, observer, window, quit })
                    await Assert.That(errors.Contains(expected)).IsTrue();
                await Assert.That(errors.Any(e => e.HResult is AccessDenied or SharingViolation)).IsTrue();
            }
        }
        owner.RevokeMedia();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MediaCommands_OnlyIdlePeersCanQuitAfterInterruptedCapture(bool view)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        var permit = owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2));
        foreach (string interruption in new[] { "none", "window-check", "write", "caller", "lost", "malformed", "revoked" })
        {
            using var caller = new CancellationTokenSource();
            using var lost = new CancellationTokenSource();
            using var revoked = new CancellationTokenSource();
            using var lifetime = new WorkshopPermitLifetime(caller.Token, revoked.Token, TimeSpan.FromMinutes(2));
            await using var capture = new WorkshopCaptureLifetime(lifetime.Work, lost.Token, () => true,
                permit.DeadlineUtc, TimeSpan.FromMinutes(2));
            var scene = new WorkshopMediaScene(permit);
            JsonElement Reply(object request, bool viewing)
            {
                var frame = JsonSerializer.SerializeToNode(request)!.AsObject();
                frame["kind"] = viewing ? "media-view" : "media-held";
                frame["step"] = viewing ? 6 : 4;
                frame["generation"] = 1;
                frame["world"] = 0;
                frame["game"] = -42;
                frame["timeBits"] = BitConverter.DoubleToInt64Bits(12.75);
                frame["frame"] = viewing ? 106 : 100;
                frame["paused"] = true;
                frame["modal"] = false;
                if (viewing)
                {
                    frame["render"] = 56;
                    frame["view"] = JsonSerializer.SerializeToNode(WorkshopBinEvidenceTests.View(false));
                }
                return JsonSerializer.SerializeToElement(frame);
            }
            if (view) scene.AcceptHeld(Reply(scene.Load(), false));
            var sent = new List<object>();
            var commands = new Recovery.CaptureCommands(owner, permit, lifetime, capture, new(),
                () => { if (interruption == "window-check") caller.Cancel(); }, () => { }, (message, _) =>
                {
                    sent.Add(message);
                    return interruption == "write" ? Task.FromException(new IOException()) : Task.CompletedTask;
                });
            async Task Dispatch() => await commands.Dispatch(view ? scene.Prepare : scene.Load);
            if (interruption == "window-check")
            {
                await Assert.That(Dispatch).Throws<OperationCanceledException>();
                await Assert.That(sent.Count).IsEqualTo(0);
                await Assert.That(scene.CanQuit).IsEqualTo(view);
                if (view) await Assert.That(JsonSerializer.SerializeToNode(scene.Quit())!["step"]!.GetValue<int>()).IsEqualTo(5);
                continue;
            }
            if (interruption == "write")
            {
                await Assert.That(Dispatch).Throws<IOException>();
                await Assert.That(scene.CanQuit).IsFalse();
                await Assert.That(Dispatch).Throws<InvalidOperationException>();
                await Assert.That(sent.Count).IsEqualTo(1);
                continue;
            }
            await Dispatch();
            await Assert.That(scene.CanQuit).IsFalse();
            var reply = Reply(sent.Single(), view);
            if (interruption == "caller") caller.Cancel();
            if (interruption == "lost") lost.Cancel();
            if (interruption == "revoked") revoked.Cancel();
            if (interruption == "malformed") reply = JsonSerializer.SerializeToElement(new { });
            bool Settle() => commands.Settle(() =>
            {
                if (view) scene.AcceptView(reply, 1280, 720);
                else scene.AcceptHeld(reply);
                return true;
            });
            if (interruption == "malformed")
            {
                await Assert.That(Settle).Throws<InvalidDataException>();
                await Assert.That(scene.CanQuit).IsFalse();
                await Assert.That(Dispatch).Throws<InvalidOperationException>();
                await Assert.That(sent.Count).IsEqualTo(1);
                continue;
            }
            if (interruption == "none") await Assert.That(Settle()).IsTrue();
            else await Assert.That(Settle).Throws<OperationCanceledException>();
            if (interruption == "revoked")
            {
                await Assert.That(scene.CanQuit).IsFalse();
                await Assert.That(Dispatch).Throws<OperationCanceledException>();
                await Assert.That(sent.Count).IsEqualTo(1);
                continue;
            }
            await Assert.That(scene.CanQuit).IsTrue();
            await Assert.That(JsonSerializer.SerializeToNode(scene.Quit())!["step"]!.GetValue<int>()).IsEqualTo(view ? 7 : 5);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MediaPermit_FinalCheckCannotDamageBackupsOrIntroduceAbsentOnes(bool introduceBackup)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        Action check = p.CheckClosed;
        using var owner = Recovery.Begin(p.Paths, () => check());
        var inert = File.ReadAllText(p.Record);
        string backup = Path.Combine(p.Root(owner.AttemptId), "Registry.bak");
        string absent = Path.Combine(p.Root(owner.AttemptId), "PlayerLog.bak");
        check = () => File.WriteAllText(introduceBackup ? absent : backup, "foreign");
        void Arm() => owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2));
        if (introduceBackup) await Assert.That(Arm).Throws<InvalidDataException>();
        else await Assert.That(Arm).Throws<IOException>();
        await Assert.That(File.ReadAllText(backup)).IsEqualTo("choices");
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        await Assert.That(SharingDenied(backup, FileAccess.Write)).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MediaPermit_PinsOnlyBackupsUntilRevocationOrDisposal(bool dispose)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        var inert = File.ReadAllText(p.Record);
        string backup = Path.Combine(p.Root(owner.AttemptId), "Registry.bak");
        string options = Path.Combine(p.Root(owner.AttemptId), "Options.bak");
        owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2));
        await Assert.That(SharingDenied(backup, FileAccess.Write)).IsTrue();
        await Assert.That(SharingDenied(options, FileAccess.Write)).IsTrue();
        await Assert.That(() => File.Move(backup, backup + ".moved")).Throws<IOException>();
        await Assert.That(SharingDenied(p.Registry, FileAccess.Write)).IsFalse();
        await Assert.That(SharingDenied(p.Options, FileAccess.Write)).IsFalse();
        if (dispose) owner.Dispose();
        else owner.RevokeMedia();
        await Assert.That(SharingDenied(backup, FileAccess.Write)).IsFalse();
        await Assert.That(SharingDenied(options, FileAccess.Write)).IsFalse();
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
    }

    [Test]
    [Arguments("explicit")]
    [Arguments("finally")]
    [Arguments("dispose")]
    public async Task MediaPermit_FailedRevocationSpendsAuthorityButKeepsCustodyUntilRetry(string path)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        string inert = File.ReadAllText(p.Record);
        string root = p.Root(owner.AttemptId);
        string backup = Path.Combine(root, "Registry.bak");
        string source = Path.Combine(root, "fixture.sav");
        string copy = Path.Combine(Path.GetDirectoryName(root)!, "colony.sav");
        File.WriteAllText(source, "save");
        var fixture = Delivery with { Sha256 = Convert.ToHexStringLower(SHA256.HashData("save"u8)) };
        var inputs = new WorkshopMediaInputs(new(null!, new(source, 4, fixture.Sha256)), null!, fixture, "", "", "", []);
        var deadline = DateTime.UtcNow.AddMinutes(2);
        var permit = owner.ArmMedia(fixture, inputs.Sources.Fixture, deadline);
        string inventory = Path.Combine(root, permit.InventorySha256 + ".json");
        string armed = File.ReadAllText(p.Record);
        using (File.Open(p.Record, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (path == "finally")
                await ExpectBlockedRegistrationRenameAsync(() => owner.RehearseMediaAsync(inputs, "", "", new CancellationToken(true)));
            else ExpectBlockedRegistrationRename(path == "dispose" ? owner.Dispose : owner.RevokeMedia);
            await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(armed);
            await Assert.That(SharingDenied(backup, FileAccess.Write)).IsTrue();
            await Assert.That(SharingDenied(inventory, FileAccess.Write)).IsTrue();
            await Assert.That(SharingDenied(p.Lease, FileAccess.Write)).IsTrue();
            await Assert.That(() => owner.ArmMedia(fixture, inputs.Sources.Fixture, deadline)).Throws<InvalidOperationException>();
            await Assert.That(() => owner.Reconcile(Verified)).Throws<InvalidOperationException>();
            await Assert.That(async () => { await owner.RehearseMediaAsync(inputs, "", "", CancellationToken.None); })
                .Throws<InvalidOperationException>();
            await Assert.That(File.Exists(copy)).IsFalse();
        }
        if (path == "dispose") owner.Dispose();
        else owner.RevokeMedia();
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        await Assert.That(SharingDenied(backup, FileAccess.Write)).IsFalse();
        await Assert.That(SharingDenied(inventory, FileAccess.Write)).IsFalse();
        owner.Dispose();
        await Assert.That(SharingDenied(p.Lease, FileAccess.Write)).IsFalse();
    }

    [Test]
    public async Task MediaPermit_RetryRejectsAChangedRegistrationAndKeepsTheOriginalPins()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        string inert = File.ReadAllText(p.Record);
        var permit = owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2));
        string armed = File.ReadAllText(p.Record);
        string backup = Path.Combine(p.Root(owner.AttemptId), "Registry.bak");
        try
        {
            foreach (string value in new[] { permit.AttemptId, permit.InventorySha256 })
            {
                string changed = armed.Replace(value, new string('0', value.Length), StringComparison.Ordinal);
                File.WriteAllText(p.Record, changed);
                await Assert.That(owner.RevokeMedia).Throws<InvalidDataException>();
                await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(changed);
                await Assert.That(SharingDenied(backup, FileAccess.Write)).IsTrue();
            }
        }
        finally { File.WriteAllText(p.Record, armed); }
        owner.RevokeMedia();
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        await Assert.That(SharingDenied(backup, FileAccess.Write)).IsFalse();
    }

    [Test]
    public async Task MediaPermit_FailedDisposalAtExpiryLeavesOnlyCrashRecovery()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        string inert = File.ReadAllText(p.Record);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var permit = owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), deadline);
        string armed = File.ReadAllText(p.Record);
        string backup = Path.Combine(p.Root(owner.AttemptId), "Registry.bak");
        using (File.OpenRead(p.Record))
        {
            ExpectBlockedRegistrationRename(owner.Dispose);
            await Assert.That(SharingDenied(backup, FileAccess.Write)).IsTrue();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (SharingDenied(p.Lease, FileAccess.Write)) await Task.Delay(50, timeout.Token);
            await Assert.That(DateTime.UtcNow >= permit.DeadlineUtc).IsTrue();
            await Assert.That(SharingDenied(backup, FileAccess.Write)).IsFalse();
            await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(armed);
        }
        using var resumed = Recovery.Resume(p.Paths, permit.AttemptId, p.CheckClosed);
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
    }

    [Test]
    public async Task MediaPermit_FailedDisposalKeepsAbandonedOwnerAliveForRetry()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        var (weak, id, inert) = FailDisposal(p);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        if (!weak.TryGetTarget(out var owner)) throw new InvalidOperationException("Lost custody of an armed permit.");
        using (owner)
            await Assert.That(SharingDenied(Path.Combine(p.Root(id), "Registry.bak"), FileAccess.Write)).IsTrue();
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        await Assert.That(SharingDenied(p.Lease, FileAccess.Write)).IsFalse();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static (WeakReference<Recovery>, string, string) FailDisposal(Profile profile)
        {
            var guard = Recovery.Begin(profile.Paths, profile.CheckClosed);
            bool transferred = false;
            try
            {
                string inert = File.ReadAllText(profile.Record);
                guard.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2));
                using (File.OpenRead(profile.Record)) ExpectBlockedRegistrationRename(guard.Dispose);
                var result = (new WeakReference<Recovery>(guard), guard.AttemptId, inert);
                transferred = true;
                return result;
            }
            finally
            {
                if (!transferred) guard.Dispose();
            }
        }
    }

    // Windows can deny replacement of the open destination with either Win32 error.
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int SharingViolation = unchecked((int)0x80070020);

    private static void ExpectBlockedRegistrationRename(Action operation)
    {
        try { operation(); }
        catch (UnauthorizedAccessException ex) when (ex.HResult == AccessDenied) { return; }
        catch (IOException ex) when (ex.HResult == SharingViolation) { return; }
        throw new InvalidOperationException("Expected a blocked registration rename.");
    }

    private static async Task ExpectBlockedRegistrationRenameAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (UnauthorizedAccessException ex) when (ex.HResult == AccessDenied) { return; }
        catch (IOException ex) when (ex.HResult == SharingViolation) { return; }
        throw new InvalidOperationException("Expected a blocked registration rename.");
    }

    [Test]
    public async Task MediaPermit_ResumeRevokesEvenWhenAnAppliedBackupWasDamaged()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        string id, armed, inert;
        using (var owner = Recovery.Begin(p.Paths, p.CheckClosed))
        {
            id = owner.AttemptId;
            owner.Stage(MediaFile.Registry, "choices"u8.ToArray(), "temporary"u8.ToArray());
            inert = File.ReadAllText(p.Record);
            owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow.AddMinutes(2));
            armed = File.ReadAllText(p.Record);
        }
        File.WriteAllText(p.Record, armed);
        File.WriteAllText(Path.Combine(p.Root(id), "Registry.bak"), "damaged");
        using var resumed = Recovery.Resume(p.Paths, id, p.CheckClosed);
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        await Assert.That(() => resumed.Reconcile(Verified)).Throws<InvalidDataException>();
        await Assert.That(File.ReadAllText(p.Registry)).IsEqualTo("temporary");
        await Assert.That(JsonNode.Parse(File.ReadAllText(p.Record))!["state"]!.GetValue<string>()).IsEqualTo("media-recovery");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Rehearsal_CancellationRetainsOnlyAnAlreadyCreatedSaveAndRevokes(bool preCancelled)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        var inert = File.ReadAllText(p.Record);
        string root = p.Root(owner.AttemptId);
        string source = Path.Combine(root, "fixture.sav");
        string copy = Path.Combine(Path.GetDirectoryName(root)!, "colony.sav");
        File.WriteAllText(source, "save");
        var fixture = Delivery with { Sha256 = Convert.ToHexStringLower(SHA256.HashData("save"u8)) };
        // The unconnected pipe never reaches candidate or companion verification.
        var inputs = new WorkshopMediaInputs(new(null!, new(source, 4, fixture.Sha256)), null!, fixture, "", "", "", []);
        owner.ArmMedia(fixture, inputs.Sources.Fixture, DateTime.UtcNow.AddMinutes(2));
        using var cancellation = new CancellationTokenSource();
        if (preCancelled) cancellation.Cancel();
        var pending = owner.RehearseMediaAsync(inputs, "", "", cancellation.Token);
        // The first asynchronous wait is the connection from the player.
        cancellation.Cancel();
        await Assert.That(async () => { await pending; }).Throws<OperationCanceledException>();
        await Assert.That(File.Exists(copy)).IsEqualTo(!preCancelled);
        if (!preCancelled) await Assert.That(File.ReadAllText(copy)).IsEqualTo("save");
        await Assert.That(File.ReadAllText(source)).IsEqualTo("save");
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        await Assert.That(SharingDenied(Path.Combine(root, "Registry.bak"), FileAccess.Write)).IsFalse();
    }

    [Test]
    public async Task MediaPermit_OnlyTheOriginalWriterCanArmAndRevokeWithoutClearingRecovery()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var owner = Recovery.Begin(p.Paths, p.CheckClosed);
        var inert = File.ReadAllText(p.Record);
        var deadline = DateTime.UtcNow.AddMinutes(2);
        await Assert.That(() => owner.ArmMedia(Delivery, new("copy", 4, new string('b', 64)), deadline)).Throws<InvalidDataException>();
        await Assert.That(() => owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), DateTime.UtcNow)).Throws<InvalidDataException>();
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        var permit = owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), deadline);
        var record = JsonNode.Parse(File.ReadAllText(p.Record))!;
        await Assert.That(record["schemaVersion"]!.GetValue<int>()).IsEqualTo(2);
        await Assert.That(record["state"]!.GetValue<string>()).IsEqualTo("media-recovery");
        await Assert.That(record["mediaPermit"]!["attemptId"]!.GetValue<string>()).IsEqualTo(owner.AttemptId);
        await Assert.That(permit.Nonce.Length).IsEqualTo(64);
        await Assert.That(() => owner.Reconcile(Verified)).Throws<InvalidOperationException>();
        p.Running = true;
        owner.RevokeMedia();
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        p.Running = false;
        await Assert.That(() => owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), deadline)).Throws<InvalidOperationException>();
        owner.Reconcile(Verified);
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task MediaPermit_ArmedCrashBlocksLegacyReadersAndResumeOnlyRevokesTheBoundPermit(int protocol)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        var deadline = DateTime.UtcNow.AddMinutes(2);
        string id, inert, armed;
        using (var owner = Recovery.Begin(p.Paths, p.CheckClosed))
        {
            id = owner.AttemptId;
            inert = File.ReadAllText(p.Record);
            owner.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), deadline);
            armed = File.ReadAllText(p.Record);
        }
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        // Simulate process loss before Dispose by restoring the exact armed bytes under the disposable profile.
        File.WriteAllText(p.Record, armed);
        using (var qa = new RetailAttemptLease(p.Lease))
        {
            await Assert.That(() => qa.Reconcile(id)).Throws<InvalidDataException>();
            await Assert.That(qa.Clear).Throws<InvalidDataException>();
        }
        await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
        var changed = JsonNode.Parse(armed)!;
        changed["mediaPermit"]!["attemptId"] = Guid.NewGuid().ToString("N");
        File.WriteAllText(p.Record, changed.ToJsonString());
        await Assert.That(() => Recovery.Resume(p.Paths, id, p.CheckClosed)).Throws<InvalidDataException>();
        // Older permits remain readable exclusively for recovery.
        File.WriteAllText(p.Record, armed.Replace("\"mediaProtocol\":3", $"\"mediaProtocol\":{protocol}", StringComparison.Ordinal));
        using var resumed = Recovery.Resume(p.Paths, id, p.CheckClosed);
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(inert);
        await Assert.That(() => resumed.ArmMedia(Delivery, new("copy", 4, Delivery.Sha256), deadline)).Throws<InvalidOperationException>();
        resumed.Reconcile(Verified);
    }

    private sealed class InterruptedCopy(byte[] prefix) : MemoryStream(prefix)
    {
        public override void CopyTo(Stream destination, int bufferSize)
        {
            base.CopyTo(destination, bufferSize);
            throw new IOException("Interrupted after writing a prefix.");
        }
    }

    [Test]
    public async Task InventoryPublication_PreservesPartialEvidenceAndRetriesOnlyWithVerifiedBytes()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var temp = new TemporaryDirectory();
        byte[] bytes = """{"revision":1}"""u8.ToArray();
        string sha = Convert.ToHexString(SHA256.HashData(bytes));
        string path = temp.GetPath(sha + ".json");
        using var interrupted = new InterruptedCopy(bytes[..4]);
        await Assert.That(() => Recovery.PublishInventory(path, sha, interrupted)).Throws<IOException>();
        await Assert.That(File.Exists(path)).IsFalse();
        string partial = Directory.GetFiles(temp.Path).Single();

        using var prefix = new MemoryStream(bytes[..4]);
        await Assert.That(() => Recovery.PublishInventory(path, sha, prefix)).Throws<InvalidDataException>();
        await Assert.That(File.Exists(path)).IsFalse();
        using var complete = new MemoryStream(bytes);
        Recovery.PublishInventory(path, sha, complete);
        await Assert.That(File.ReadAllBytes(path).SequenceEqual(bytes)).IsTrue();
        await Assert.That(File.ReadAllBytes(partial).SequenceEqual(bytes[..4])).IsTrue();
        // A crash after rename but before registration leaves a reusable, immutable revision.
        using (var locked = File.OpenRead(path))
            Recovery.PublishInventory(path, sha, Stream.Null);

        File.WriteAllText(path, "foreign");
        complete.Position = 0;
        await Assert.That(() => Recovery.PublishInventory(path, sha, complete)).Throws<InvalidDataException>();
        await Assert.That(File.ReadAllText(path)).IsEqualTo("foreign");
    }

    [Test]
    public async Task LegacyIdle_SurvivesStagingAndRecoveryAcrossRestart()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        Directory.CreateDirectory(p.Paths.LeaseRoot);
        byte[] idle = """{"schemaVersion":1,"state":"idle"}"""u8.ToArray();
        File.WriteAllBytes(p.Lease, idle);
        using (var ordinary = new RetailAttemptLease(p.Lease)) ordinary.Reconcile(null);
        RetailAttemptLease.RequireIdle(p.Lease);
        await Assert.That(File.Exists(p.Record)).IsFalse();
        await Assert.That(File.ReadAllBytes(p.Lease).SequenceEqual(idle)).IsTrue();

        string id;
        using (var first = Recovery.Begin(p.Paths, p.CheckClosed))
        {
            id = first.AttemptId;
            first.Stage(MediaFile.Options, "original"u8.ToArray(), "temporary"u8.ToArray());
        }
        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("temporary");
        await Assert.That(File.ReadAllBytes(p.Lease).SequenceEqual(idle)).IsTrue();
        await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
        using (var retry = Recovery.Resume(p.Paths, id, p.CheckClosed)) retry.Reconcile(Verified);
        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
        await Assert.That(File.ReadAllBytes(p.Lease).SequenceEqual(idle)).IsTrue();
        RetailAttemptLease.RequireIdle(p.Lease);
    }

    [Test]
    [Arguments("""{"schemaVersion":1,"state":"idle","attemptId":"11111111111111111111111111111111"}""")]
    [Arguments("""{"schemaVersion":1,"state":"recovery","attemptId":"11111111111111111111111111111111"}""")]
    [Arguments("""{"schemaVersion":3,"state":"idle"}""")]
    public async Task MediaRecovery_RejectsConflictingRecordsBeforeBeginAndOnResume(string conflict)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        Directory.CreateDirectory(p.Paths.LeaseRoot);
        const string idle = """{"schemaVersion":1,"state":"idle"}""";
        foreach (bool legacy in new[] { false, true })
        {
            File.WriteAllText(p.Lease, legacy ? conflict : idle);
            File.WriteAllText(p.Record, legacy ? idle : conflict);
            await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
            await Assert.That(() => { using var busy = Recovery.Begin(p.Paths, p.CheckClosed); }).Throws<InvalidDataException>();
            await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(legacy ? idle : conflict);
            await Assert.That(File.ReadAllText(p.Lease)).IsEqualTo(legacy ? conflict : idle);
        }

        File.WriteAllText(p.Lease, idle);
        File.WriteAllText(p.Record, idle);
        string id;
        using (var first = Recovery.Begin(p.Paths, p.CheckClosed)) id = first.AttemptId;
        var obligation = File.ReadAllBytes(p.Record);
        File.WriteAllText(p.Lease, conflict);
        await Assert.That(() => { using var busy = Recovery.Resume(p.Paths, id, p.CheckClosed); }).Throws<InvalidDataException>();
        await Assert.That(File.ReadAllBytes(p.Record).SequenceEqual(obligation)).IsTrue();
        await Assert.That(File.ReadAllText(p.Lease)).IsEqualTo(conflict);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MandatoryRecovery_SurvivesRestartAndPartialRestore(bool foreignEdit)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        p.Running = true;
        await Assert.That(() => { using var busy = Recovery.Begin(p.Paths, p.CheckClosed); }).Throws<InvalidOperationException>();
        p.Running = false;
        var first = Recovery.Begin(p.Paths, p.CheckClosed);
        string id = first.AttemptId;
        using (first)
        {
            await Assert.That(() => { using var other = new RetailAttemptLease(p.Lease); }).Throws<IOException>();
            using var record = JsonDocument.Parse(File.ReadAllBytes(p.Record));
            var root = record.RootElement;
            await Assert.That(root.GetProperty("schemaVersion").GetInt32()).IsEqualTo(2);
            await Assert.That(root.TryGetProperty("nonce", out _)).IsFalse();
            var digest = root.GetProperty("inventorySha256").GetString();
            var bytes = File.ReadAllBytes(Path.Combine(p.Root(id), digest + ".json"));
            await Assert.That(Convert.ToHexString(SHA256.HashData(bytes))).IsEqualTo(digest);
            await Assert.That(File.ReadAllText(Path.Combine(p.Root(id), "Options.bak"))).IsEqualTo("original");
            first.Stage(MediaFile.Options, "original"u8.ToArray(), "temporary"u8.ToArray());
            first.Stage(MediaFile.PlayerLog, null, "trial"u8.ToArray());
        }
        await Assert.That(() => first.Stage(MediaFile.Registry, "choices"u8.ToArray(), [42])).Throws<ObjectDisposedException>();
        await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
        using (var ordinary = new RetailAttemptLease(p.Lease))
        {
            await Assert.That(() => ordinary.Reconcile(id)).Throws<InvalidDataException>();
            await Assert.That(ordinary.Clear).Throws<InvalidDataException>();
            await Assert.That(() => ordinary.RequireRecovery(id)).Throws<InvalidDataException>();
        }
        await Assert.That(() => { using var wrong = Recovery.Resume(p.Paths, Guid.NewGuid().ToString("N"), p.CheckClosed); })
            .Throws<InvalidDataException>();
        p.Running = true;
        await Assert.That(() => { using var active = Recovery.Resume(p.Paths, id, p.CheckClosed); }).Throws<InvalidOperationException>();
        p.Running = false;
        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("temporary");
        string applied = File.ReadAllText(p.Record);
        using (var retry = Recovery.Resume(p.Paths, id, () =>
        {
            // Interrupt publication of the final checkpoint while the target remains exclusive.
            if (File.ReadAllText(p.Record) != applied && SharingDenied(p.Options, FileAccess.Read))
                throw new InvalidOperationException();
        }))
            await Assert.That(() => retry.Reconcile(Verified)).Throws<InvalidOperationException>();

        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
        await Assert.That(File.ReadAllText(p.Log)).IsEqualTo("trial");
        if (foreignEdit)
        {
            File.WriteAllText(p.Options, "temporary");
            using (var interrupted = Recovery.Resume(p.Paths, id, p.CheckClosed))
                await Assert.That(() => interrupted.Reconcile(Verified)).Throws<InvalidDataException>();
            await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("temporary");
            await Assert.That(File.Exists(p.Log)).IsFalse();
            await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
            return;
        }
        using (var retry = Recovery.Resume(p.Paths, id, p.CheckClosed))
        using (var locked = File.OpenRead(p.Options)) // Already restored. Even opening for write would fail.
        {
            await Assert.That(() => retry.Reconcile(key => Verified(key) with { SavesAndHistory = false })).Throws<InvalidDataException>();
            await Assert.That(File.Exists(p.Log)).IsFalse();
            await Assert.That(() => retry.Reconcile(_ => Verified("wrong"))).Throws<InvalidDataException>();
            retry.Reconcile(Verified);
        }
        RetailAttemptLease.RequireIdle(p.Lease);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Reconcile_ProtectsRestoredFilesAndRechecksAbsenceAtIdlePublication(bool createLog)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        string id;
        using (var first = Recovery.Begin(p.Paths, p.CheckClosed))
        {
            id = first.AttemptId;
            first.Stage(MediaFile.Options, "original"u8.ToArray(), "temporary"u8.ToArray());
        }
        string backup = Path.Combine(p.Root(id), "Options.bak");
        int checks = 0;
        bool surfacesChecked = false, optionsProtected = false, backupProtected = false;
        string? obligation = null;
        using (var retry = Recovery.Resume(p.Paths, id, () =>
        {
            if (!surfacesChecked || ++checks != 2) return;
            obligation = File.ReadAllText(p.Record);
            optionsProtected = WriteDenied(p.Options);
            backupProtected = WriteDenied(backup);
            if (createLog) File.WriteAllText(p.Log, "foreign");
        }))
        {
            MediaSurfaceChecks CheckSurfaces(string key)
            {
                surfacesChecked = true;
                return Verified(key);
            }
            if (createLog)
                await Assert.That(() => retry.Reconcile(CheckSurfaces)).Throws<InvalidDataException>();
            else retry.Reconcile(CheckSurfaces);
        }
        await Assert.That(optionsProtected).IsTrue();
        await Assert.That(backupProtected).IsTrue();
        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
        await Assert.That(File.ReadAllText(backup)).IsEqualTo("original");
        if (createLog)
        {
            await Assert.That(File.ReadAllText(p.Log)).IsEqualTo("foreign");
            await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(obligation);
            await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
            File.Delete(p.Log);
            using var retry = Recovery.Resume(p.Paths, id, p.CheckClosed);
            retry.Reconcile(Verified);
        }
        RetailAttemptLease.RequireIdle(p.Lease);

        static bool WriteDenied(string path)
        {
            try { File.WriteAllText(path, "foreign"); return false; }
            catch (IOException ex) when ((ex.HResult & 0xffff) == 32) { return true; }
        }
    }

    [Test]
    public async Task Conflicts_KeepForeignFilesAndRecoverIndependentRows()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        string id;
        using (var first = Recovery.Begin(p.Paths, p.CheckClosed))
        {
            id = first.AttemptId;
            first.Stage(MediaFile.Registry, "choices"u8.ToArray(), [1]);
            first.Stage(MediaFile.Options, "original"u8.ToArray(), [2]);
            first.Stage(MediaFile.PlayerLog, null, [3]);
        }
        File.WriteAllBytes(p.Registry, [4]);
        File.Move(p.Options, p.Options + ".other");
        File.WriteAllBytes(p.Options, [2]);
        using (var retry = Recovery.Resume(p.Paths, id, p.CheckClosed))
            await Assert.That(() => retry.Reconcile(Verified)).Throws<InvalidDataException>();
        await Assert.That(File.ReadAllBytes(p.Registry)).IsEquivalentTo(new byte[] { 4 });
        await Assert.That(File.ReadAllBytes(p.Options)).IsEquivalentTo(new byte[] { 2 });
        await Assert.That(File.Exists(p.Log)).IsFalse();
        await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
    }

    private static bool SharingDenied(string path, FileAccess access)
    {
        try
        {
            using var probe = File.Open(path, FileMode.Open, access, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (IOException ex) when ((ex.HResult & 0xffff) == 32) { return true; } // ERROR_SHARING_VIOLATION
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task InterruptedStage_RechecksThePlayerAfterPublishingIntent(bool afterWrite, bool foreignEdit)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        string? initial = null;
        string? backup = null;
        bool backupProtected = false;
        string id;
        using (var guard = Recovery.Begin(p.Paths, () =>
        {
            if (initial == null || File.ReadAllText(p.Record) == initial) return;
            if (afterWrite)
            {
                if (!SharingDenied(p.Options, FileAccess.Read)) return;
                backupProtected = SharingDenied(backup!, FileAccess.Write);
            }
            throw new InvalidOperationException();
        }))
        {
            id = guard.AttemptId;
            guard.Stage(MediaFile.PlayerLog, null, [3]);
            backup = Path.Combine(p.Root(id), "Options.bak");
            initial = File.ReadAllText(p.Record);
            await Assert.That(() => guard.Stage(MediaFile.Options, "original"u8.ToArray(), [6])).Throws<InvalidOperationException>();
        }
        if (afterWrite)
        {
            await Assert.That(backupProtected).IsTrue();
            await Assert.That(File.ReadAllBytes(p.Options)).IsEquivalentTo(new byte[] { 6 });
        }
        else await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
        if (foreignEdit) File.WriteAllBytes(p.Options, [6]);
        using (var retry = Recovery.Resume(p.Paths, id, p.CheckClosed))
        {
            await Assert.That(() => retry.Stage(MediaFile.Options, "original"u8.ToArray(), [6])).Throws<InvalidOperationException>();
            if (foreignEdit)
                await Assert.That(() => retry.Reconcile(Verified)).Throws<InvalidDataException>();
            else retry.Reconcile(Verified);
        }
        if (foreignEdit)
        {
            await Assert.That(File.ReadAllBytes(p.Options)).IsEquivalentTo(new byte[] { 6 });
            await Assert.That(File.Exists(p.Log)).IsFalse();
            await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
            return;
        }
        RetailAttemptLease.RequireIdle(p.Lease);
    }

    [Test]
    public async Task Stage_MissingOptionsParentRefusesBeforePreparingOrRegisteringIntent()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile(withOptions: false);
        string config = Path.Combine(p.Paths.KleiRoot, "mods", "config");
        using var guard = Recovery.Begin(p.Paths, p.CheckClosed);
        await Assert.That(Directory.Exists(config)).IsFalse();
        byte[] record = File.ReadAllBytes(p.Record);

        var error = await Assert.That(() => guard.Stage(MediaFile.Options, null, [1])).Throws<DirectoryNotFoundException>();
        await Assert.That(error!.Message).Contains("Options");
        await Assert.That(error.Message).Contains("parent directory");
        await Assert.That(File.Exists(Path.Combine(p.Root(guard.AttemptId), "Options.new"))).IsFalse();
        await Assert.That(File.ReadAllBytes(p.Record).SequenceEqual(record)).IsTrue();
        await Assert.That(Directory.Exists(config)).IsFalse();

        guard.Stage(MediaFile.PlayerLog, null, [2]);
        await Assert.That(File.ReadAllBytes(p.Log)).IsEquivalentTo(new byte[] { 2 });
        guard.Reconcile(Verified);
        await Assert.That(File.Exists(p.Log)).IsFalse();
        await Assert.That(Directory.Exists(config)).IsFalse();
    }

    [Test]
    public async Task Stage_AbsentOptionsInExistingDirectoryRestoresOnlyTheCreatedFile()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile(withOptions: false);
        string parent = Path.GetDirectoryName(p.Options)!;
        Directory.CreateDirectory(parent);
        string sibling = Path.Combine(parent, "sibling.txt");
        File.WriteAllText(sibling, "keep");
        using var guard = Recovery.Begin(p.Paths, p.CheckClosed);
        await Assert.That(File.Exists(p.Options)).IsFalse();
        guard.Stage(MediaFile.Options, null, [1]);
        await Assert.That(File.ReadAllBytes(p.Options)).IsEquivalentTo(new byte[] { 1 });
        guard.Reconcile(Verified);
        await Assert.That(File.Exists(p.Options)).IsFalse();
        await Assert.That(Directory.Exists(parent)).IsTrue();
        await Assert.That(File.ReadAllText(sibling)).IsEqualTo("keep");
    }

    [Test]
    public async Task Stage_RevalidatesBackupAfterTheLastProfileCheck()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        string? initial = null;
        string? backup = null;
        int checksAfterIntent = 0;
        using var guard = Recovery.Begin(p.Paths, () =>
        {
            if (initial != null && File.ReadAllText(p.Record) != initial && ++checksAfterIntent == 2)
                File.WriteAllText(backup!, "damaged");
        });
        initial = File.ReadAllText(p.Record);
        backup = Path.Combine(p.Root(guard.AttemptId), "Options.bak");
        await Assert.That(() => guard.Stage(MediaFile.Options, "original"u8.ToArray(), [1])).Throws<InvalidDataException>();
        await Assert.That(File.ReadAllText(backup)).IsEqualTo("damaged");
        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
    }

    [Test]
    public async Task Restart_RejectsCopiedProfileAndDoesNotReapplyCustodyAfterRestoration()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        using var copy = new Profile();
        string id;
        using (var guard = Recovery.Begin(p.Paths, p.CheckClosed))
        {
            id = guard.AttemptId;
            guard.Stage(MediaFile.Options, "original"u8.ToArray(), [5]);
            await Assert.That(() => guard.Reconcile(key => Verified(key) with { UnityPreferences = false }))
                .Throws<InvalidDataException>();
        }
        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
        Directory.CreateDirectory(copy.Root(id));
        File.Copy(p.Record, copy.Record);
        foreach (var file in Directory.GetFiles(p.Root(id)))
            File.Copy(file, Path.Combine(copy.Root(id), Path.GetFileName(file)));
        await Assert.That(() => { using var wrong = Recovery.Resume(copy.Paths, id, copy.CheckClosed); })
            .Throws<InvalidDataException>();
        File.WriteAllBytes(p.Options, [5]); // Same file and temporary bytes, but our ownership ended.
        using (var retry = Recovery.Resume(p.Paths, id, p.CheckClosed))
            await Assert.That(() => retry.Reconcile(Verified)).Throws<InvalidDataException>();
        await Assert.That(File.ReadAllBytes(p.Options)).IsEquivalentTo(new byte[] { 5 });
    }

    [Test]
    public async Task Stage_RequiresUnchangedProfileAndVerifiedBackups()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        string id;
        using (var guard = Recovery.Begin(p.Paths, p.CheckClosed))
        {
            id = guard.AttemptId;
            await Assert.That(() => guard.Stage(MediaFile.Options, null, [1])).Throws<InvalidDataException>();
            File.WriteAllText(p.Log, "foreign");
            await Assert.That(() => guard.Stage(MediaFile.Options, "original"u8.ToArray(), [1])).Throws<InvalidDataException>();
            await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
            await Assert.That(File.ReadAllText(p.Log)).IsEqualTo("foreign");
        }
        File.Delete(p.Log);
        File.WriteAllText(Path.Combine(p.Root(id), "Options.bak"), "damaged");
        using (var retry = Recovery.Resume(p.Paths, id, p.CheckClosed))
            await Assert.That(() => retry.Reconcile(Verified)).Throws<InvalidDataException>();
        await Assert.That(() => RetailAttemptLease.RequireIdle(p.Lease)).Throws<InvalidDataException>();
    }
}
