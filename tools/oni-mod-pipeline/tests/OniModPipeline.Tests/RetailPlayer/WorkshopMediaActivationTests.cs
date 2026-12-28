using System.Text;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopMediaActivationTests
{
    private const string Registry = """
        {"version":1,"mod_load_in_progress":false,"extra":[{"enabledForDlc":["EXPANSION1_ID"]}],"mods":[
         {"label":{"distribution_platform":0,"id":"DeliveryTemperatureLimit"},"status":1,"staticID":"MaksymShostak.DeliveryTemperatureLimit","enabledForDlc":[""]},
         {"label":{"distribution_platform":0,"id":"OniPlayerTests"},"status":1,"staticID":"MaksymShostak.OniPlayerTests","enabledForDlc":[]},
         {"label":{"distribution_platform":1,"id":"42"},"status":1,"staticID":"MaksymShostak.DeliveryTemperatureLimit","enabledForDlc":[""]},
         {"label":{"distribution_platform":1,"id":"43"},"status":1,"staticID":"Other","enabled":false,"x":1.230e+4,"enabledForDlc":["","EXPANSION1_ID","\u0041"]}
        ]}
        """;

    [Test]
    public async Task ChangesOnlyTheActiveExpansionAndPreservesOriginalBytes()
    {
        string source = "\uFEFF" + Registry;
        byte[] original = Encoding.UTF8.GetBytes(source);
        var plan = WorkshopMediaActivation.Create(original);
        string expected = source
            .Replace("0,\"id\":\"DeliveryTemperatureLimit\"},\"status\":1,\"staticID\":\"MaksymShostak.DeliveryTemperatureLimit\",\"enabledForDlc\":[\"\"]",
                "0,\"id\":\"DeliveryTemperatureLimit\"},\"status\":1,\"staticID\":\"MaksymShostak.DeliveryTemperatureLimit\",\"enabledForDlc\":[\"\",\"EXPANSION1_ID\"]", StringComparison.Ordinal)
            .Replace("[]", "[\"EXPANSION1_ID\"]", StringComparison.Ordinal)
            .Replace(",\"EXPANSION1_ID\",\"\\u0041\"", ",\"\\u0041\"", StringComparison.Ordinal);
        await Assert.That(Encoding.UTF8.GetString(plan.After)).IsEqualTo(expected);
        await Assert.That(Encoding.UTF8.GetString(original)).IsEqualTo(source);
        original[0] = 0;
        await Assert.That(Encoding.UTF8.GetString(plan.Before)).IsEqualTo(source);
        await Assert.That(WorkshopMediaActivation.Create(plan.After).Changed).IsFalse();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ValidatesPreservedStringsEvenWhenActivationIsUnchanged(bool requiresEdit)
    {
        string source = requiresEdit ? Registry : Encoding.UTF8.GetString(
            WorkshopMediaActivation.Create(Encoding.UTF8.GetBytes(Registry)).After);
        const string note = "\"note\":\"\\uD800\\uDC00\"";
        string valid = source.Insert(1, note + ",");
        var plan = WorkshopMediaActivation.Create(Encoding.UTF8.GetBytes(valid));
        await Assert.That(plan.Changed).IsEqualTo(requiresEdit);
        await Assert.That(Encoding.UTF8.GetString(plan.After)).Contains(note);

        string invalid = valid.Replace("\\uDC00", "", StringComparison.Ordinal);
        await Assert.That(() => WorkshopMediaActivation.Create(Encoding.UTF8.GetBytes(invalid)))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task InspectionCountsEnabledEntriesWithoutRequiringReadyOrCompleteRegistrations()
    {
        using var stream = new MemoryStream("""
            {"version":1,"mod_load_in_progress":false,"mods":[{"enabledForDlc":[]},
            {"label":{"distribution_platform":0,"id":"DeliveryTemperatureLimit"},"staticID":"MaksymShostak.DeliveryTemperatureLimit","enabledForDlc":["EXPANSION1_ID"]},
            {"label":{"distribution_platform":1,"id":"42"},"enabledForDlc":["EXPANSION1_ID"]}]}
            """u8.ToArray());
        var counts = WorkshopMediaActivation.Inspect(stream);
        await Assert.That(counts).IsEqualTo(new WorkshopMediaActivation.Registrations(1, 0, 1));
        await Assert.That(() => WorkshopMediaActivation.Create(stream.ToArray())).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("\"version\":1", "\"version\":2")]
    [Arguments("\"version\":1", "\"version\":1,\"version\":1")]
    [Arguments("false", "true")]
    [Arguments("\"status\":1", "\"status\":0")]
    [Arguments("\"status\":1,\"staticID\":\"Other\"", "\"status\":0,\"staticID\":\"Other\"")]
    [Arguments("\"id\":\"OniPlayerTests\"", "\"id\":\"Wrong\"")]
    [Arguments("MaksymShostak.OniPlayerTests", "Mismatch")]
    [Arguments("\"id\":\"43\"", "\"id\":\"42\"")]
    [Arguments("[]", "[null]")]
    [Arguments("[]", "[\"EXPANSION1_ID\",\"EXPANSION1_ID\"]")]
    public async Task RejectsUnsafeRegistries(string from, string to)
    {
        var bytes = Encoding.UTF8.GetBytes(Registry.Replace(from, to, StringComparison.Ordinal));
        await Assert.That(() => WorkshopMediaActivation.Create(bytes)).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("[\"EXPANSION1_ID\"]", "[]")]
    [Arguments("[\"EXPANSION1_ID\",\"\"]", "[\"\"]")]
    [Arguments("[\"\",\"EXPANSION1_ID\"]", "[\"\"]")]
    [Arguments("[\r\n    \"EXPANSION1_ID\"\r\n  ]", "[]")]
    [Arguments("[\r\n    \"EXPANSION1_ID\",\r\n    \"\\u0041\"\r\n  ]", "[\r\n    \"\\u0041\"\r\n  ]")]
    [Arguments("[\r\n    \"\",\r\n    \"EXPANSION1_ID\"\r\n  ]", "[\r\n    \"\"\r\n  ]")]
    public async Task IsolatesAlreadyEnabledPairFromSeventeenOtherMods(string choices, string expected)
    {
        const string product = """
            {"label":{"distribution_platform":0,"id":"DeliveryTemperatureLimit"},"status":1,"staticID":"MaksymShostak.DeliveryTemperatureLimit","enabledForDlc":["EXPANSION1_ID"]}
            """;
        const string companion = """
            {"label":{"distribution_platform":0,"id":"OniPlayerTests"},"status":1,"staticID":"MaksymShostak.OniPlayerTests","enabledForDlc":["EXPANSION1_ID"]}
            """;
        static string Loadout(string pair, string dlc)
        {
            var others = Enumerable.Range(1, 17).Select(i => $$$"""
                {"label":{"distribution_platform":1,"id":"{{{i}}}"},"status":1,"staticID":"Other{{{i}}}","enabledForDlc":{{{dlc}}}}
                """);
            return $$$"""
                {"version":1,"mod_load_in_progress":false,"mods":[{{{pair}}},{{{string.Join(",", others)}}}]}
                """;
        }
        string pair = product + "," + companion;
        byte[] source = Encoding.UTF8.GetBytes(Loadout(pair, choices));
        var plan = WorkshopMediaActivation.Create(source);
        await Assert.That(plan.Changed).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(plan.After)).IsEqualTo(Loadout(pair, expected));
        await Assert.That(Encoding.UTF8.GetString(source)).IsEqualTo(Loadout(pair, choices));
        await Assert.That(Encoding.UTF8.GetString(plan.Before)).IsEqualTo(Loadout(pair, choices));
        foreach (var invalid in new[] { product, companion, pair + "," + product })
            await Assert.That(() => WorkshopMediaActivation.Create(Encoding.UTF8.GetBytes(Loadout(invalid, choices))))
                .Throws<InvalidDataException>();
    }
}
