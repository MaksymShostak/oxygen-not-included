using System.Text;
using Display = MaksymShostak.OniModPipeline.RetailPlayer.WorkshopMediaDisplay;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopWindowPreferencesTests
{
    private const string Attempt = "1234567890abcdef1234567890abcdef";
    private const string Width = "Screenmanager Resolution Width_h182942802";
    private const string Height = "Screenmanager Resolution Height_h2627697771";

    private static Display.Value Dword(string name, int number) => new(name, 4, BitConverter.GetBytes(number));

    [Test]
    public async Task Restore_OnlySixKnownChangesAndVerifyExactBackup()
    {
        (string Name, int Prior, int Current)[] known =
        [
            (Width, 3840, 1920),
            (Height, 2160, 1080),
            ("Screenmanager Resolution Window Width_h2524650974", 3840, 1920),
            ("Screenmanager Resolution Window Height_h1684712807", 2160, 1080),
            ("Screenmanager Native RefreshRate Numerator_h4243137005", 60, 32),
            ("Screenmanager Resolution Use Native_h1405027254", 0, 1),
            ("UnitySelectMonitor_h1", 3, 3)
        ];
        var rows = known.Select(item => Dword(item.Name, item.Prior)).ToArray();
        int writes = 0;
        var display = new Display(() => { }, () => rows, (expected, original) =>
        {
            int index = Array.FindIndex(rows, row => row.Name == expected.Name);
            if (!rows[index].Data.SequenceEqual(expected.Data)) throw new InvalidOperationException();
            rows[index] = original;
            writes++;
        });
        var backup = display.Capture(Attempt);
        rows = known.Select(item => Dword(item.Name, item.Current)).ToArray();
        await Assert.That(() => display.RequireBaseline(Attempt, backup.Bytes, backup.Sha256)).Throws<InvalidDataException>();
        display.RestoreWindowed1080p(Attempt, backup.Bytes, backup.Sha256);
        display.RequireBaseline(Attempt, backup.Bytes, backup.Sha256);
        display.RestoreWindowed1080p(Attempt, backup.Bytes, backup.Sha256);
        await Assert.That(writes).IsEqualTo(6);
    }

    [Test]
    public async Task Restore_RejectsAnyUnexpectedChangeBeforeFirstWrite()
    {
        int writes = 0;
        bool running = false;
        Display.Value[] rows = [Dword(Height, 2160), Dword(Width, 3840)];
        var display = new Display(() =>
        {
            if (running) throw new InvalidOperationException();
        }, () => rows, (_, _) => writes++);
        var backup = display.Capture(Attempt);
        void Restore() => display.RestoreWindowed1080p(Attempt, backup.Bytes, backup.Sha256);
        rows = [Dword(Height, 1080), Dword(Width, 1920)];
        await Assert.That(() => display.RestoreWindowed1080p(new string('f', 32), backup.Bytes, backup.Sha256))
            .Throws<InvalidDataException>();
        await Assert.That(() => display.RestoreWindowed1080p(Attempt, backup.Bytes, "wrong")).Throws<InvalidDataException>();
        running = true;
        await Assert.That(() => Restore()).Throws<InvalidOperationException>();
        running = false;
        foreach (var other in new[] { Dword(Width, 1600), Dword(Width.ToUpperInvariant(), 1920),
            Dword(Width, 1920) with { Kind = 3 }, new Display.Value(Width, 4, [0]) })
        {
            rows = [Dword(Height, 1080), other];
            await Assert.That(() => Restore()).Throws<InvalidDataException>();
        }
        rows = [Dword(Height, 1080)];
        await Assert.That(() => Restore()).Throws<InvalidDataException>();
        await Assert.That(writes).IsEqualTo(0);
    }

    [Test]
    public async Task Restore_StopsIfAnotherValueChangesDuringWrite()
    {
        int writes = 0;
        Display.Value[] rows = [Dword(Height, 2160), Dword(Width, 3840)];
        var display = new Display(() => { }, () => rows, (_, original) =>
        {
            writes++;
            rows = [original, Dword(Width, 1600)];
        });
        var backup = display.Capture(Attempt);
        rows = [Dword(Height, 1080), Dword(Width, 1920)];
        await Assert.That(() => display.RestoreWindowed1080p(Attempt, backup.Bytes, backup.Sha256))
            .Throws<InvalidDataException>();
        await Assert.That(writes).IsEqualTo(1);
    }

    [Test]
    public async Task Exit_OnlySessionIncrementAndOptionalObservedRefreshChange()
    {
        const string staged = "\uFEFFstrings:\r\n  other: 9\r\nints:\r\n  SESSION_ID: 9\r\n  RefreshRateNumerator: 60\r\n" +
            "  FullScreen: 0\r\n  ResolutionWidth: 1920\r\n  ResolutionHeight: 1080\r\nfloats: {}\r\n";
        string next = staged.Replace("SESSION_ID: 9", "SESSION_ID: 10");
        bool Matches(string current) => WorkshopWindowPreferences.MatchesExit(
            Encoding.UTF8.GetBytes(staged), Encoding.UTF8.GetBytes(current));
        await Assert.That(Matches(next)).IsTrue();
        await Assert.That(Matches(next.Replace(": 60", ": 32"))).IsTrue();
        await Assert.That(Matches(next.Replace(": 60", ": 30"))).IsFalse();
        await Assert.That(Matches(next.Replace("SESSION_ID: 10", "SESSION_ID: 11"))).IsFalse();
        await Assert.That(Matches(next.Replace("other: 9", "other: 10"))).IsFalse();
        await Assert.That(Matches(next.Replace("1920", "1919"))).IsFalse();
        await Assert.That(Matches(next.ReplaceLineEndings("\n"))).IsFalse();
        await Assert.That(Matches(staged)).IsFalse();
    }
}
