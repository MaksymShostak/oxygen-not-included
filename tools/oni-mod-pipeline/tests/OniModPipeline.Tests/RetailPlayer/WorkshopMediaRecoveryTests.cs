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
