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
    public async Task Exit_OnlyPinnedProtoMayReplaceTheExactBaselineCounter()
    {
        var proto = new RetailFixtureManifest.Fixture("proto-current",
            "955aee3a2f5a25ec238d02b2c0431cc963ff0abb43c540e352ff48bc5f1e5357", 766861, 9245122);
        const string staged = "ints:\r\n  SESSION_ID: 99\r\n  NextUniqueID: 9294923\r\n" +
            "  RefreshRateNumerator: 60\r\n  RefreshRateDenominator: 1\r\n  FullScreen: 0\r\n";
        string session = staged.Replace("SESSION_ID: 99", "SESSION_ID: 100");
        string loaded = session.Replace("9294923", "9368453");
        string fractional = loaded.Replace("Numerator: 60", "Numerator: 532717282")
            .Replace("Denominator: 1", "Denominator: 8888000");
        bool Matches(string current, RetailFixtureManifest.Fixture? fixture, string baseline = staged) =>
            WorkshopWindowPreferences.MatchesExit(Encoding.UTF8.GetBytes(baseline), Encoding.UTF8.GetBytes(current), fixture);
        await Assert.That(Matches(session, proto)).IsTrue();
        await Assert.That(Matches(loaded, proto)).IsTrue();
        await Assert.That(Matches(loaded.Replace(": 60", ": 32"), proto)).IsTrue();
        await Assert.That(Matches(fractional, proto)).IsTrue();
        await Assert.That(Matches(loaded, null)).IsFalse();
        await Assert.That(Matches(loaded, proto with { Id = "blueprints-delivery" })).IsFalse();
        await Assert.That(Matches(loaded, proto with { Sha256 = "0" + proto.Sha256[1..] })).IsFalse();
        await Assert.That(Matches(loaded, proto with { ProducerBuild = 766860 })).IsFalse();
        await Assert.That(Matches(loaded, proto, staged.Replace("9294923", "9294924"))).IsFalse();
        await Assert.That(Matches(loaded.Replace("9368453", "9368454"), proto)).IsFalse();
        await Assert.That(Matches(loaded.Replace("100", "99"), proto)).IsFalse();
        await Assert.That(Matches(fractional.Replace("8888000", "1"), proto)).IsFalse();
        await Assert.That(Matches(fractional.Replace("FullScreen: 0", "FullScreen: 1"), proto)).IsFalse();
    }

    [Test]
    public async Task Exit_FractionRequiresBothExactFieldsAndSessionIncrement()
    {
        const string staged = "ints:\r\n  RefreshRateDenominator: 1\r\n  SESSION_ID: 99\r\n" +
            "  RefreshRateNumerator: 60\r\n  FullScreen: 0\r\n";
        string exit = staged.Replace("99", "100").Replace("Denominator: 1", "Denominator: 8888000")
            .Replace("Numerator: 60", "Numerator: 532717282");
        bool Matches(string current) => WorkshopWindowPreferences.MatchesExit(
            Encoding.UTF8.GetBytes(staged), Encoding.UTF8.GetBytes(current));
        await Assert.That(Matches(exit)).IsTrue();
        await Assert.That(Matches(exit.Replace("532717282", "532717283"))).IsFalse();
        await Assert.That(Matches(exit.Replace("8888000", "1"))).IsFalse();
        await Assert.That(Matches(exit.Replace("532717282", "32"))).IsFalse();
        await Assert.That(Matches(exit.Replace("100", "99"))).IsFalse();
        await Assert.That(Matches(exit.Replace("FullScreen: 0", "FullScreen: 1"))).IsFalse();
    }

    [Test]
    public async Task Restore_FractionRequiresBothExactDwordChangesBeforeWriting()
    {
        const string numerator = "Screenmanager Native RefreshRate Numerator_h4243137005";
        const string denominator = "Screenmanager Native RefreshRate Denominator_h3121420550";
        Display.Value[] Pair(int n, int d) => [Dword(numerator, n), Dword(denominator, d)];
        var rows = Pair(60, 1);
        int writes = 0;
        var display = new Display(() => { }, () => rows, (_, original) =>
        {
            rows[Array.FindIndex(rows, row => row.Name == original.Name)] = original;
            writes++;
        });
        var backup = display.Capture(Attempt);
        void Restore() => display.RestoreWindowed1080p(Attempt, backup.Bytes, backup.Sha256, checkpoint: _ => { });
        foreach (var invalid in new[] { Pair(532717282, 1), Pair(32, 8888000), Pair(532717282, 8888001) })
        {
            rows = invalid;
            await Assert.That(() => Restore()).Throws<InvalidDataException>();
        }
        await Assert.That(writes).IsEqualTo(0);
        rows = Pair(532717282, 8888000);
        await Assert.That(() => display.RestoreWindowed1080p(Attempt, backup.Bytes, backup.Sha256)).Throws<InvalidDataException>();
        await Assert.That(writes).IsEqualTo(0);
        Restore();
        display.RequireBaseline(Attempt, backup.Bytes, backup.Sha256);
        await Assert.That(writes).IsEqualTo(2);
    }

    [Test]
    public async Task Restore_InterruptedFractionRequiresTheExactCheckpointBeforeContinuing()
    {
        const string numerator = "Screenmanager Native RefreshRate Numerator_h4243137005";
        const string denominator = "Screenmanager Native RefreshRate Denominator_h3121420550";
        Display.Value[] rows = [Dword(numerator, 60), Dword(denominator, 1), Dword(Width, 3840)];
        string? progress = null;
        int writes = 0;
        var display = new Display(() => { }, () => rows, (_, original) =>
        {
            if (progress == null) throw new InvalidOperationException();
            rows[Array.FindIndex(rows, row => row.Name == original.Name)] = original;
            if (++writes == 1) throw new IOException();
        });
        var backup = display.Capture(Attempt);
        void Recover(string? evidence) =>
            display.RestoreWindowed1080p(Attempt, backup.Bytes, backup.Sha256, evidence, next => progress = next);
        rows[0] = Dword(numerator, 532717282);
        rows[1] = Dword(denominator, 8888000);
        await Assert.That(() => Recover(null)).Throws<IOException>();
        await Assert.That(progress).IsEqualTo(display.Capture(Attempt).Sha256);
        await Assert.That(() => Recover(null)).Throws<InvalidDataException>();
        await Assert.That(() => Recover(display.Capture(new string('f', 32)).Sha256)).Throws<InvalidDataException>();
        rows[2] = Dword(Width, 1920);
        await Assert.That(() => Recover(progress)).Throws<InvalidDataException>();
        await Assert.That(writes).IsEqualTo(1);
        rows[2] = Dword(Width, 3840);
        Recover(progress);
        await Assert.That(writes).IsEqualTo(2);
        await Assert.That(progress).IsNull();
        display.RequireBaseline(Attempt, backup.Bytes, backup.Sha256);
    }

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
