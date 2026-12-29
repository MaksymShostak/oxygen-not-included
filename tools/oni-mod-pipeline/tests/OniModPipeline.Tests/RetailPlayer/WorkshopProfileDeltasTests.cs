using System.Text;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopProfileDeltasTests
{
    private const string Registry = """{"version":1,"mods":[{"id":"a/b","enabled":true,"rank":2},null],"mod_load_in_progress":false}""";
    private static string Save => OperatingSystem.IsWindows() ? @"C:\trial\colony.sav" : "/trial/colony.sav";
    private const string Preferences = """
        strings:
          SaveFilenameKey/: old.sav
          name: '5'
        ints: {level: 1}
        floats: {volume: 0.1}
        """;

    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    private const string Attempt = "11111111222233334444abcdefabcdef";
    private static readonly RetailProfilePaths Paths = new("", "",
        OperatingSystem.IsWindows() ? @"C:\Users\O'Brien #1\AppData\Local" : "/trial/O'Brien #1");
    private static string Attempts => Path.Combine(Paths.LeaseRoot, "attempts");
    private static string Selected => Path.Combine(Attempts, Attempt, "colony.sav");
    private static string Quoted => "'" + Selected.Replace("'", "''", StringComparison.Ordinal) + "'";

    [Test]
    [Arguments("Other: 1")]
    [Arguments("NextUniqueID: '9'")]
    [Arguments("'NextUniqueID': 9")]
    [Arguments("NextUniqueID: 09")]
    [Arguments("NextUniqueID: 9\n  NextUniqueID: 10")]
    public async Task CounterRequiresOnePlainInteger(string entry)
    {
        var bytes = Bytes($"strings: {{}}\nints:\n  {entry}\nfloats: {{}}\n");
        await Assert.That(() => WorkshopProfileDeltas.CounterDigest(bytes, 10)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task WindowedCapturePreservesOtherNativeBytesAndPrivateSelection()
    {
        const string prefix = "\uFEFFstrings:\r\n  title: 'ResolutionWidth: 3840'\r\n  SaveFilenameKey/: old.sav\r\n";
        const string suffix = "  unrelated: 3840\r\nfloats:\r\n  volume: 0.1000\r\n";
        string Native(int width, int height) => prefix +
            $"ints:\r\n  ResolutionHeight: {height}\r\n  FullScreen: 0\r\n  ResolutionWidth: {width}\r\n" + suffix;
        var staged = WorkshopProfileDeltas.PlanPrivateSave(Bytes(Native(800, 600)), Paths, Attempt);
        var proposed = WorkshopProfileDeltas.PlanWindowed1080p(staged);
        await Assert.That(Encoding.UTF8.GetString(proposed)).IsEqualTo(Native(1920, 1080).Replace("old.sav", Quoted, StringComparison.Ordinal));
        await Assert.That(Encoding.UTF8.GetString(staged)).IsEqualTo(Native(800, 600).Replace("old.sav", Quoted, StringComparison.Ordinal));
    }

    [Test]
    [Arguments(" {FullScreen: 0, ResolutionWidth: 3840, ResolutionHeight: 2160}")]
    [Arguments("\n  FullScreen: 1\n  ResolutionWidth: 3840\n  ResolutionHeight: 2160")]
    [Arguments("\n  ResolutionWidth: 3840\n  ResolutionHeight: 2160")]
    [Arguments("\n  FullScreen: 0\n  ResolutionWidth: 3840")]
    [Arguments("\n  FullScreen: 0\n  ResolutionWidth: '3840'\n  ResolutionHeight: 2160")]
    [Arguments("\n  FullScreen: 0\n  'ResolutionWidth': 3840\n  ResolutionHeight: 2160")]
    [Arguments("\n  FullScreen: 0\n  ResolutionWidth: 3840\n  ResolutionHeight: 2.0")]
    [Arguments("\n  FullScreen: 0\n  ResolutionWidth: 3840\n  ResolutionHeight: 2160\n  ResolutionHeight: 1080")]
    public async Task WindowedCaptureRequiresExistingPlainWindowedDimensions(string ints)
    {
        var bytes = Bytes($"strings:\n  SaveFilenameKey/: old.sav\nints:{ints}\nfloats: {{}}");
        await Assert.That(() => WorkshopProfileDeltas.PlanWindowed1080p(bytes)).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task NativeWindowsSelectionIsPlainAndUsesCrlf(bool present)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Drive-rooted profile paths are Windows-specific.");
        var paths = Paths with { AppData = @"C:\Users\Sample User\AppData\Local" };
        const string prefix = "strings:\r\n  unrelated: old.sav\r\n";
        const string suffix = "ints:\r\n  count: 1\r\nfloats:\r\n  rate: 1.0\r\n";
        string source = prefix + (present ? "  SaveFilenameKey/: C:\\Saves\\old.sav\r\n" : "") + suffix;
        var proposed = WorkshopProfileDeltas.PlanPrivateSave(Bytes(source), paths, Attempt);
        string target = $@"C:\Users\Sample User\AppData\Local\MaksymShostak\OniPlayerTests\attempts\{Attempt}\colony.sav";
        await Assert.That(Encoding.UTF8.GetString(proposed)).IsEqualTo(prefix + $"  SaveFilenameKey/: {target}\r\n" + suffix);
    }

    [Test]
    [Arguments("strings: {name: old.sav, SaveFilenameKey/: old.sav}", "strings: {name: old.sav, SaveFilenameKey/: VALUE}")]
    [Arguments("strings:\n  'SaveFilenameKey/': 'old.sav'", "strings:\n  'SaveFilenameKey/': VALUE")]
    public async Task SafelyQuotesFlowOrQuotedSelections(string original, string expected)
    {
        const string suffix = "\nints: {}\nfloats: {}";
        var proposed = WorkshopProfileDeltas.PlanPrivateSave(Bytes(original + suffix), Paths, Attempt);
        await Assert.That(Encoding.UTF8.GetString(proposed)).IsEqualTo(expected.Replace("VALUE", Quoted, StringComparison.Ordinal) + suffix);
    }

    [Test]
    [Arguments("\n", "old.sav")]
    [Arguments("\r\n", @"'D:\Saves\Colony One.sav'")]
    [Arguments("\r\n", "\"D:/Saves/Colony One.sav\"")]
    [Arguments("\n", null)]
    [Arguments("\r\n", null)]
    public async Task PlansOnlyTheActiveStringAndPreservesNativeBytes(string newline, string? current)
    {
        string prefix = "\uFEFFints:\n  difficulty: 2\nstrings:\n  title: '雪 SaveFilenameKey/: old.sav'\n";
        const string other = "  SaveFilenameKey/other: old.sav\n";
        const string suffix = "floats:\n  volume: 0.1000\n";
        string Layout(string? value) => (prefix + (current == null ? other : "") +
            (value == null ? "" : $"  SaveFilenameKey/: {value}\n") +
            (current == null ? "" : other) + suffix).ReplaceLineEndings(newline);
        string source = Layout(current);
        byte[] bytes = Bytes(source);
        WorkshopProfileDeltas.RequireActiveSave(bytes, Attempts);
        var proposed = WorkshopProfileDeltas.PlanPrivateSave(bytes, Paths, Attempt);
        await Assert.That(Encoding.UTF8.GetString(proposed)).IsEqualTo(Layout(Quoted));
        await Assert.That(Encoding.UTF8.GetString(bytes)).IsEqualTo(source);
        await Assert.That(WorkshopProfileDeltas.MatchesPlayerPreferences(bytes, proposed, Selected)).IsEqualTo(current != null);
    }

    [Test]
    [Arguments("strings: {}", "strings: {SaveFilenameKey/: VALUE}")]
    [Arguments("strings: { }", "strings: {SaveFilenameKey/: VALUE }")]
    [Arguments("strings: {name: old.sav}", "strings: {SaveFilenameKey/: VALUE, name: old.sav}")]
    [Arguments("strings: {name: old.sav,}", "strings: {SaveFilenameKey/: VALUE, name: old.sav,}")]
    [Arguments("strings:\n    last: 't'", "strings:\n    last: 't'\n    SaveFilenameKey/: VALUE")]
    public async Task InsertsIntoFinalMapWithoutAddingTerminalNewline(string original, string expected)
    {
        const string prefix = "ints: {}\nfloats: {}\n";
        var proposed = WorkshopProfileDeltas.PlanPrivateSave(Bytes(prefix + original), Paths, Attempt);
        await Assert.That(Encoding.UTF8.GetString(proposed)).IsEqualTo(prefix + expected.Replace("VALUE", Quoted, StringComparison.Ordinal));
    }

    [Test]
    [Arguments("")]
    [Arguments("null")]
    [Arguments("7")]
    [Arguments("old.sav\n  'SaveFilenameKey/': other.sav")]
    [Arguments("old.sav\n  other: [x]")]
    [Arguments("\"old\\nname.sav\"")]
    [Arguments("attempts/old/colony.sav")]
    [Arguments("STALE")]
    public async Task RefusesAmbiguousOrSpentSelection(string value)
    {
        if (value == "STALE") value = Quoted.Replace(Attempt, new string('a', 32), StringComparison.Ordinal);
        string source = Preferences.Replace("old.sav", value, StringComparison.Ordinal);
        var bytes = Bytes(source);
        await Assert.That(() => WorkshopProfileDeltas.RequireActiveSave(bytes, Attempts)).Throws<InvalidDataException>();
        await Assert.That(() => WorkshopProfileDeltas.PlanPrivateSave(bytes, Paths, Attempt)).Throws<InvalidDataException>();
        await Assert.That(Encoding.UTF8.GetString(bytes)).IsEqualTo(source);
    }

    [Test]
    [Arguments("../colony.sav")]
    [Arguments("11111111222233334444ABCDEFABCDEF")]
    [Arguments("11111111-2222-3333-4444-abcdefabcdef")]
    public async Task OnlyCanonicalAttemptsCanBeSelected(string attempt)
    {
        await Assert.That(() => WorkshopProfileDeltas.PlanPrivateSave(Bytes(Preferences), Paths, attempt))
            .Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("relative")]
    [Arguments("..\n  key: value")]
    [Arguments("..")]
    public async Task RejectsUnsafeRoots(string part)
    {
        var paths = Paths with { AppData = part == "relative" ? part : Path.Combine(Paths.AppData, part) };
        await Assert.That(() => WorkshopProfileDeltas.PlanPrivateSave(Bytes(Preferences), paths, Attempt))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task RegistryAcceptsWhitespaceAndEquivalentStringEscapes()
    {
        const string formatted = """
            {
                "version": 1, "mods": [ { "\u0069d": "a\/b", "enabled": true, "rank": 2 }, null ],
                "mod_load_in_progress": false
            }
            """;
        await Assert.That(WorkshopProfileDeltas.MatchesStagedRegistry(Bytes(Registry), Bytes(formatted))).IsTrue();
        await Assert.That(WorkshopProfileDeltas.MatchesStagedRegistry(Bytes("\uFEFF" + Registry), Bytes(formatted))).IsTrue();
    }

    [Test]
    [Arguments("1", "1.0")]
    [Arguments("2", "2.0")]
    [Arguments("[{\"id\":\"a/b\",\"enabled\":true,\"rank\":2},null]", "[null,{\"id\":\"a/b\",\"enabled\":true,\"rank\":2}]")]
    [Arguments("true", "1")]
    [Arguments("null", "false")]
    [Arguments("\"id\":\"a/b\",\"enabled\":true", "\"enabled\":true,\"id\":\"a/b\"")]
    [Arguments("[{", "[null,{")]
    [Arguments("},null]", "}]")]
    [Arguments("\"a/b\"", "\"A/b\"")]
    public async Task RegistryRefusesTokenDrift(string oldText, string newText)
    {
        var changed = Registry.Replace(oldText, newText, StringComparison.Ordinal);
        await Assert.That(WorkshopProfileDeltas.MatchesStagedRegistry(Bytes(Registry), Bytes(changed))).IsFalse();
    }

    [Test]
    [Arguments("{\"version\":1,\"mods\":[{\"id\":1,\"\\u0069d\":1}],\"mod_load_in_progress\":false}")]
    [Arguments("{\"mods\":[]}")]
    [Arguments("[]")]
    [Arguments("{")]
    public async Task EvenIdenticalInvalidRegistriesFail(string data)
    {
        await Assert.That(WorkshopProfileDeltas.MatchesStagedRegistry(Bytes(data), Bytes(data))).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AcceptsOnlyOriginalOrAttemptSaveAcrossFormatting(bool changed)
    {
        string selected = changed ? Save : "old.sav";
        string after = $"strings: {{SaveFilenameKey/: '{selected}', name: \"5\"}}\r\nints:\r\n  level: 1\r\nfloats: {{volume: 0.1}}\r\n";
        await Assert.That(WorkshopProfileDeltas.MatchesPlayerPreferences(Bytes(Preferences), Bytes(after), Save)).IsTrue();
    }

    [Test]
    [Arguments("old.sav", @"C:\other\colony.sav")]
    [Arguments("old.sav", @"C:\trial\COLONY.sav")]
    [Arguments("name: '5'", "name: 5")]
    [Arguments("name: '5'", "name: '6'")]
    [Arguments("name: '5'", "Name: '5'")]
    [Arguments("level: 1", "level: '1'")]
    [Arguments("volume: 0.1", "volume: 0.2")]
    [Arguments("SaveFilenameKey/", "SaveFilenameKey")]
    [Arguments("level: 1", "level: 1, added: 2")]
    public async Task RejectsWrongSaveOrAdditionalPreferenceChange(string oldText, string newText)
    {
        var after = Preferences.Replace(oldText, newText, StringComparison.Ordinal).Replace("old.sav", Save, StringComparison.Ordinal);
        await Assert.That(WorkshopProfileDeltas.MatchesPlayerPreferences(Bytes(Preferences), Bytes(after), Save)).IsFalse();
    }

    [Test]
    [Arguments("name: '5'", "name: '5'\n  'name': '5'")]
    [Arguments("name: '5'", "name: !!str '5'")]
    [Arguments("name: '5'", "name: &value '5'\n  other: *value")]
    [Arguments("name: '5'", "name: [5]")]
    [Arguments("name: '5'", "null: '5'")]
    [Arguments("level: 1", "SaveFilenameKey/: 1")]
    [Arguments("SaveFilenameKey/", "last")]
    [Arguments("old.sav", "null")]
    [Arguments("old.sav", "1")]
    [Arguments("old.sav", "old.sav\n  SaveFilenameKey/: other.sav")]
    [Arguments("ints:", "unknown: {}\nints:")]
    [Arguments("ints:", "ints: {}\nints:")]
    [Arguments("ints:", "ints: !custom")]
    [Arguments("ints:", "---\nints:")]
    [Arguments("ints:", "# private comment\nints:")]
    public async Task EvenIdenticalAmbiguousPreferencesFail(string oldText, string newText)
    {
        var data = Bytes(Preferences.Replace(oldText, newText, StringComparison.Ordinal));
        await Assert.That(WorkshopProfileDeltas.MatchesPlayerPreferences(data, data, Save)).IsFalse();
        if (newText != "last")
            await Assert.That(() => WorkshopProfileDeltas.PlanPrivateSave(data, Paths, Attempt)).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("colony.sav")]
    [Arguments(@"C:\trial\other.sav")]
    [Arguments(@"C:\trial\..\other\colony.sav")]
    [Arguments(@"\\server\share\colony.sav")]
    [Arguments(@"C:\trial.\colony.sav")]
    [Arguments(@"C:\trial:alias\colony.sav")]
    public async Task CannotSupplyRelativeWrongOrUnresolvedSave(string path)
    {
        var after = Preferences.Replace("old.sav", path, StringComparison.Ordinal);
        await Assert.That(WorkshopProfileDeltas.MatchesPlayerPreferences(Bytes(Preferences), Bytes(after), path)).IsFalse();
    }
}
