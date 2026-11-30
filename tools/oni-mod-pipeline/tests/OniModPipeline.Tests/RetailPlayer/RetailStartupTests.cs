using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class RetailStartupTests
{
    [Test]
    [Arguments("none", true)]
    [Arguments("ordinary", true)]
    [Arguments("strings", false)]
    [Arguments("ints", false)]
    [Arguments("floats", false)]
    [Arguments("auto", false)]
    [Arguments("scripted", false)]
    [Arguments("generation", false)]
    public async Task Check_DoesNotArmOverAnExistingNativeStartupChoice(string choice, bool allowed)
    {
        using var root = new TemporaryDirectory();
        var game = Directory.CreateDirectory(root.GetPath("game")).FullName;
        var profile = Directory.CreateDirectory(root.GetPath("profile")).FullName;
        var prefs = Path.Combine(profile, "kplayerprefs.yaml");
        var settings = Path.Combine(game, "settings.yml");
        string? values = choice switch
        {
            "strings" or "ints" or "floats" => choice + ": {AutoResumeSaveFile: 0}",
            "ordinary" => "strings: {last: AutoResumeSaveFile}",
            _ => null
        };
        if (values != null) await File.WriteAllTextAsync(prefs, values);
        string? options = choice switch
        {
            "auto" => "autoResumeGame: true",
            "scripted" => "scriptedProfile: {saveGame: other-colony}",
            "generation" => "devAutoWorldGen: true",
            "ordinary" => "autoResumeGame: false\nscriptedProfile: {saveGame: ''}",
            _ => null
        };
        if (options != null) await File.WriteAllTextAsync(settings, options);
        if (allowed) RetailStartup.Verify(game, profile);
        else await Assert.That(() => RetailStartup.Verify(game, profile)).Throws<InvalidDataException>();
        if (values != null) await Assert.That(await File.ReadAllTextAsync(prefs)).IsEqualTo(values);
        if (options != null) await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo(options);
    }
}
