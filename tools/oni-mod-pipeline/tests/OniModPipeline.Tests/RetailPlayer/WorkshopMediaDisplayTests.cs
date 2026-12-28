using System.Text;
using System.Text.Json;
using Display = MaksymShostak.OniModPipeline.RetailPlayer.WorkshopMediaDisplay;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopMediaDisplayTests
{
    private const string Attempt = "1234567890abcdef1234567890abcdef";
    private const string Width = "Screenmanager Resolution Width_h123";

    private sealed class Memory
    {
        internal Display.Value[]? Rows = [new(Width, 4, [0, 15, 0, 0]), new("UnitySelectMonitor_h1", 4, [0, 0, 0, 0])];
        internal bool Running;
        internal int Reads;
        internal Display Open() => new(() =>
        {
            if (Running) throw new InvalidOperationException();
        }, () => { Reads++; return Rows; });
    }

    [Test]
    public async Task Restart_RequiresOriginalDigestAndAttemptAndPreservesCanonicalRawData()
    {
        var store = new Memory();
        store.Rows = [.. store.Rows!, new("unitygraphicsquality_h7", 3, [0, 255]), new("OtherPrivateKey", 1, [1])];
        var backup = store.Open().Capture(Attempt);
        await Assert.That(() => store.Open().Capture(Attempt.ToUpperInvariant())).Throws<InvalidDataException>();
        await Assert.That(backup.Sha256).IsEqualTo(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(backup.Bytes)));
        var bytes = backup.Bytes.ToArray();
        using var doc = JsonDocument.Parse(bytes);
        var values = doc.RootElement.GetProperty("Values");
        await Assert.That(values.GetArrayLength()).IsEqualTo(3);
        await Assert.That(values[0].GetProperty("Name").GetString()).IsEqualTo(Width);
        await Assert.That(values[0].GetProperty("Kind").GetUInt32()).IsEqualTo(4u);
        await Assert.That(values[0].GetProperty("Data").GetString()).IsEqualTo("AA8AAA==");
        await Assert.That(Encoding.UTF8.GetString(bytes).Contains("OtherPrivateKey")).IsFalse();
        Array.Reverse(store.Rows!);
        var resumed = store.Open();
        resumed.RequireBaseline(Attempt, bytes, backup.Sha256);
        await Assert.That(resumed.Capture(Attempt).Sha256).IsEqualTo(backup.Sha256);
        await Assert.That(() => resumed.RequireBaseline(new string('f', 32), bytes, backup.Sha256)).Throws<InvalidDataException>();
        bytes[0] ^= 1;
        await Assert.That(() => resumed.RequireBaseline(Attempt, bytes, backup.Sha256)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task ChangedValues_StayConflictsEvenWhenWidthMatchesTheWindowedLaunch()
    {
        var store = new Memory();
        var original = store.Rows!;
        var backup = store.Open().Capture(Attempt);
        var resumed = store.Open();
        foreach (Display.Value[] rows in new Display.Value[][]
        {
            [new(Width, 4, [128, 7, 0, 0]), original[1]],
            [new(Width, 3, [0, 15, 0, 0]), original[1]],
            [new(Width.ToUpperInvariant(), 4, [0, 15, 0, 0]), original[1]],
            [original[0]],
            [.. original, new("UnityGraphicsQuality_h2", 4, [3, 0, 0, 0])],
        })
        {
            store.Rows = rows;
            await Assert.That(() => resumed.RequireBaseline(Attempt, backup.Bytes, backup.Sha256)).Throws<InvalidDataException>();
            await Assert.That(() => resumed.RequireBaseline(Attempt, backup.Bytes, backup.Sha256)).Throws<InvalidDataException>();
        }
        store.Rows = original;
        resumed.RequireBaseline(Attempt, backup.Bytes, backup.Sha256);
    }

    [Test]
    public async Task MissingKey_IsDifferentFromEmptyAndPlayerMustBeClosed()
    {
        var store = new Memory { Rows = null };
        var session = store.Open();
        var backup = session.Capture(Attempt);
        session.RequireBaseline(Attempt, backup.Bytes, backup.Sha256);
        store.Rows = [];
        await Assert.That(() => session.RequireBaseline(Attempt, backup.Bytes, backup.Sha256)).Throws<InvalidDataException>();
        store.Rows = null;
        store.Running = true;
        int reads = store.Reads;
        await Assert.That(() => session.RequireBaseline(Attempt, backup.Bytes, backup.Sha256)).Throws<InvalidOperationException>();
        await Assert.That(store.Reads).IsEqualTo(reads);
    }

    [Test]
    public async Task UnstableOrUnreadableInventory_BlocksBackupWithoutExposingData()
    {
        int calls = 0;
        var unstable = new Display(() => { }, () => ++calls == 1 ? [] : null);
        await Assert.That(() => { unstable.Capture(Attempt); }).Throws<InvalidDataException>();
        var unreadable = new Display(() => { }, () => throw new IOException("privateName"));
        try { unreadable.Capture(Attempt); }
        catch (InvalidDataException failure)
        {
            await Assert.That(failure.ToString().Contains("privateName")).IsFalse();
            return;
        }
        throw new InvalidOperationException("Unreadable inventory unexpectedly succeeded.");
    }
}
