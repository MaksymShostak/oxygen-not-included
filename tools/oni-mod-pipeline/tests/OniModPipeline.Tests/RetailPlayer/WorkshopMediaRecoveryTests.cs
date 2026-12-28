using System.Security.Cryptography;
using System.Text.Json;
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

        internal Profile()
        {
            Paths = new(temp.Path, temp.GetPath("Documents"), temp.GetPath("Local"));
            Directory.CreateDirectory(Path.GetDirectoryName(Options)!);
            Directory.CreateDirectory(Paths.PersistentData);
            File.WriteAllText(Registry, "choices");
            File.WriteAllText(Options, "original");
        }

        public void Dispose() => temp.Dispose();
    }

    private static MediaSurfaceChecks Verified(string id) => new(id, LocalTrees: true, UnityPreferences: true,
        SavesAndHistory: true, ProcessesAndSteam: true);

    [Test]
    public async Task Begin_DoesNotAdoptAnAmbiguousIdleRecord()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        Directory.CreateDirectory(p.Paths.LeaseRoot);
        const string ambiguous = """{"schemaVersion":1,"state":"idle","attemptId":"11111111111111111111111111111111"}""";
        File.WriteAllText(p.Record, ambiguous);
        await Assert.That(() => { using var busy = Recovery.Begin(p.Paths, p.CheckClosed); }).Throws<InvalidDataException>();
        await Assert.That(File.ReadAllText(p.Record)).IsEqualTo(ambiguous);
    }

    [Test]
    public async Task MandatoryRecovery_SurvivesRestartAndPartialRestore()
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
        using (var retry = Recovery.Resume(p.Paths, id, () =>
        {
            if (File.ReadAllText(p.Options) == "original") throw new InvalidOperationException();
        }))
            await Assert.That(() => retry.Reconcile(Verified)).Throws<InvalidOperationException>();

        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
        await Assert.That(File.ReadAllText(p.Log)).IsEqualTo("trial");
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

    [Test]
    public async Task InterruptedStage_RechecksThePlayerAfterPublishingIntent()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Recovery requires Windows file identities.");
        using var p = new Profile();
        string? initial = null;
        string id;
        using (var guard = Recovery.Begin(p.Paths, () =>
        {
            if (initial != null && File.ReadAllText(p.Record) != initial) throw new InvalidOperationException();
        }))
        {
            id = guard.AttemptId;
            initial = File.ReadAllText(p.Record);
            await Assert.That(() => guard.Stage(MediaFile.Options, "original"u8.ToArray(), [6])).Throws<InvalidOperationException>();
        }
        await Assert.That(File.ReadAllText(p.Options)).IsEqualTo("original");
        using (var retry = Recovery.Resume(p.Paths, id, p.CheckClosed))
        {
            await Assert.That(() => retry.Stage(MediaFile.Options, "original"u8.ToArray(), [6])).Throws<InvalidOperationException>();
            retry.Reconcile(Verified);
        }
        RetailAttemptLease.RequireIdle(p.Lease);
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
