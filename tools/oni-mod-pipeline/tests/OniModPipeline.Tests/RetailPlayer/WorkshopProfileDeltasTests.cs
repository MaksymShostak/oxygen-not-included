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
