using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.CommandLine;
using LibGit2Sharp;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.Processes;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.SourceControl;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.Cli;

public sealed class RetailReleasePreflightCommandTests
{
    [Test]
    [Arguments("validate", "older-save", "764961")]
    [Arguments("prepare-release", "older-save", "764961")]
    [Arguments("prepare-release", "false-producer", "producer")]
    [Arguments("validate", "wrong-length", "length")]
    [Arguments("prepare-release", "no-native-bounds", "distinct saved")]
    [Arguments("validate", "wrong-native-targets", "qualification bin 8641761 and tile 8214294")]
    [Arguments("prepare-release", "wrong-native-targets", "qualification bin 8641761 and tile 8214294")]
    [Arguments("validate", "duplicate-unconfigured-tile", "qualification bin 8641761 and tile 8214294")]
    [Arguments("prepare-release", "duplicate-unconfigured-tile", "qualification bin 8641761 and tile 8214294")]
    [Arguments("validate", "invalid-disabled-control", "invalid or ambiguous producer-recorded storage roles")]
    [Arguments("prepare-release", "invalid-disabled-control", "invalid or ambiguous producer-recorded storage roles")]
    [Arguments("validate", "duplicate-unconfigured-control", "disabled control bin identity is ambiguous")]
    [Arguments("prepare-release", "duplicate-unconfigured-control", "disabled control bin identity is ambiguous")]
    [Arguments("validate", "short-intervening", "input budget")]
    [Arguments("prepare-release", "short-intervening", "input budget")]
    [Arguments("validate", "false-legacy-producer", "legacy Proto fixture's native producer is 766861")]
    [Arguments("prepare-release", "false-legacy-producer", "legacy Proto fixture's native producer is 766861")]
    [Arguments("validate", "invalid-catalog", "Reference selection failed")]
    [Arguments("prepare-release", "legacy-as-current", "764025")]
    [Arguments("validate", "noncanonical-floor", "sync-build-floor")]
    [Arguments("prepare-release", "duplicate-primary", "primary")]
    [Arguments("validate", "stale-packaged-metadata", "packaged mod_info.yaml")]
    [Arguments("prepare-release", "stale-packaged-metadata", "packaged mod_info.yaml")]
    [Arguments("prepare-release", "different-packaged-identity", "packaged mod.yaml")]
    [Arguments("prepare-release", "unsupported-product", "Supercooled")]
    [Arguments("validate", "missing-manifest", "manifest.json")]
    [Arguments("prepare-release", "deleted-save", "proto-legacy.sav")]
    [Arguments("validate", "dirty-manifest", "manifest.json")]
    public async Task ReleaseCommands_RefuseUnusableFixtureInputsBeforeCandidateWork(string verb, string defect, string detail)
    {
        using var fixture = new PipelineCommandFixture(includeTests: false);
        string manifest = SetUpRetailProfile(fixture, defect);
        if (defect == "deleted-save")
        {
            File.Delete(Path.Combine(Path.GetDirectoryName(manifest)!, "proto-legacy.sav"));
        }
        else if (defect == "dirty-manifest")
        {
            File.AppendAllText(manifest, "\n");
        }

        var command = CreateCommand(fixture);
        var args = verb == "validate" ? fixture.CreateArguments(verb, "--for-release") : fixture.CreateArguments(verb);
        var invocation = await DiagnoseCommandTests.InvokeAsync(command, args);

        await Assert.That(invocation.ExitCode).IsNotEqualTo(0);
        await Assert.That(invocation.StandardError).Contains(detail, StringComparison.OrdinalIgnoreCase);
        await Assert.That(fixture.ProcessRunner.BuildOrTestRequests.Count).IsEqualTo(0);
        await Assert.That(Directory.Exists(Path.Combine(fixture.ArtifactsDirectory, "release-candidates"))).IsFalse();
    }

    [Test]
    [Arguments("matching")]
    [Arguments("equal-bin")]
    [Arguments("renamed-legacy")]
    public async Task ReleaseValidation_VerifiesThePinnedSetWhileOrdinaryValidationCanWorkWithoutIt(string fixtureKind)
    {
        using var fixture = new PipelineCommandFixture(includeTests: false);
        string manifest = SetUpRetailProfile(fixture, fixtureKind);
        var command = CreateCommand(fixture);
        var release = await DiagnoseCommandTests.InvokeAsync(command, fixture.CreateArguments("validate", "--for-release"));
        await Assert.That(release.ExitCode).IsEqualTo((int)PipelineExitCode.Success).Because(release.StandardError);

        File.Delete(manifest);
        var ordinary = await DiagnoseCommandTests.InvokeAsync(command, fixture.CreateArguments("validate"));
        await Assert.That(ordinary.ExitCode).IsEqualTo((int)PipelineExitCode.Success).Because(ordinary.StandardError);
        await Assert.That(fixture.ProcessRunner.BuildOrTestRequests.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments("validate")]
    [Arguments("prepare-release")]
    public async Task ReleaseCommands_ReturnStructuredRefusalForInvalidMetadataPackageDestination(string verb)
    {
        using var fixture = new PipelineCommandFixture(includeTests: false);
        SetUpRetailProfile(fixture, "invalid-package-destination");
        var args = verb == "validate"
            ? fixture.CreateArguments(verb, "--for-release", "--format", "json")
            : fixture.CreateArguments(verb, "--format", "json");

        var invocation = await DiagnoseCommandTests.InvokeAsync(CreateCommand(fixture), args);

        await Assert.That(invocation.ExitCode).IsNotEqualTo(0);
        using var refusal = JsonDocument.Parse(invocation.StandardOutput);
        await Assert.That(refusal.RootElement.GetProperty("diagnostics").GetRawText()).Contains("record delimiters");
        await Assert.That(fixture.ProcessRunner.BuildOrTestRequests.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SelectReleaseInputs_DistinguishesActualMetadataSiblingFromCaseAlias(bool aliasDirectory)
    {
        using var fixture = new PipelineCommandFixture(includeTests: false);
        SetUpRetailProfile(fixture, "matching");
        string mapping = aliasDirectory ? "../EXAMPLE/mod_info.yaml" : "MOD_INFO.yaml";
        string alias = Path.GetFullPath(mapping, fixture.ModRoot);
        bool distinct = !File.Exists(alias);
        if (distinct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(alias)!);
            File.WriteAllText(alias, "supportedContent: ALL\nminimumSupportedBuild: 764025\nversion: 1.2.3\nAPIVersion: 2\n");
        }
        string profile = Path.Combine(fixture.ModRoot, "oni-mod-pipeline.toml");
        File.WriteAllText(profile, File.ReadAllText(profile).Replace("source = \"mod_info.yaml\"", $"source = \"{mapping}\"", StringComparison.Ordinal));
        var parsed = fixture.Services.ProfileLoader.Load(profile).Value!;
        var metadata = fixture.Services.MetadataReader.Read(parsed).Value!;
        var result = await RetailReleaseInputs.SelectAsync(parsed, metadata, fixture.WorktreeRoot, CancellationToken.None);

        await Assert.That(result.IsSuccess).IsEqualTo(!distinct);
        if (distinct) await Assert.That(result.Diagnostics.Single().Evidence).Contains("packaged mod_info.yaml");
    }

    [Test]
    [Arguments("example", false, true)]
    [Arguments("EXAMPLE", false, true)]
    [Arguments("EXAMPLE", true, false)]
    public async Task PackageMetadataBinding_UsesActualDirectoryEntriesWithoutListingCheckoutAncestors(
        string packagedDirectory, bool caseDistinct, bool matches)
    {
        using var scratch = new TemporaryDirectory();
        string checkout = scratch.GetPath("restricted-parent", "checkout");
        string mods = Path.Combine(checkout, "mods");
        string mod = Path.Combine(mods, "example");
        var directoryEntries = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [checkout] = ["mods"],
            [mods] = caseDistinct ? ["example", "EXAMPLE"] : ["example"],
            [mod] = ["mod_info.yaml"]
        };
        if (caseDistinct) directoryEntries.Add(Path.Combine(mods, "EXAMPLE"), ["mod_info.yaml"]);
        IEnumerable<string> ListEntries(string path, CancellationToken token) =>
            directoryEntries.TryGetValue(path, out var names) ? names : throw new UnauthorizedAccessException($"Cannot list '{path}'.");

        bool result = RetailReleaseInputs.MetadataPathsMatch(checkout, mod, Path.Combine(mod, "mod_info.yaml"),
            Path.Combine(mods, packagedDirectory, "mod_info.yaml"), CancellationToken.None, ListEntries);

        await Assert.That(result).IsEqualTo(matches);
    }

    [Test]
    public async Task SelectedReleaseScope_RetainsAStagedSaveDeletionDuringTheFinalInspection()
    {
        using var fixture = new PipelineCommandFixture(includeTests: false);
        string manifest = SetUpRetailProfile(fixture, "matching");
        var profile = fixture.Services.ProfileLoader.Load(Path.Combine(fixture.ModRoot, "oni-mod-pipeline.toml")).Value!;
        var metadata = fixture.Services.MetadataReader.Read(profile).Value!;
        var inputs = await RetailReleaseInputs.SelectAsync(profile, metadata, fixture.WorktreeRoot, CancellationToken.None);
        await Assert.That(inputs.IsSuccess).IsTrue();
        var inspector = fixture.Services.GitRepositoryInspector;
        var initial = await inspector.InspectAsync(profile, null, CancellationToken.None, inputs.Value!.Paths);
        await Assert.That(initial.Value!.IsClean).IsTrue();

        const string deleted = "tests/fixtures/retail-player/proto-legacy.sav";
        File.Delete(Path.Combine(Path.GetDirectoryName(manifest)!, "proto-legacy.sav"));
        using (var repository = new Repository(fixture.WorktreeRoot)) Commands.Stage(repository, deleted);
        var final = await inspector.InspectAsync(profile, null, CancellationToken.None, inputs.Value.Paths);

        await Assert.That(final.Value!.ContributingPaths).IsEquivalentTo(initial.Value.ContributingPaths);
        await Assert.That(final.Value.DirtyPaths.ToArray()).IsEquivalentTo(new[] { deleted });
    }

    [Test]
    public async Task ReleaseValidation_RejectsALinkToTheReviewedBytes()
    {
        using var fixture = new PipelineCommandFixture(includeTests: false);
        string manifest = SetUpRetailProfile(fixture, "matching");
        string directory = Path.GetDirectoryName(manifest)!;
        string parent = Path.GetDirectoryName(directory)!;
        Directory.Move(directory, Path.Combine(parent, "moved"));
        string link = await TestDirectoryLink.CreateAsync(parent, "retail-player", "moved");
        try
        {
            var result = await DiagnoseCommandTests.InvokeAsync(CreateCommand(fixture), fixture.CreateArguments("validate", "--for-release"));
            await Assert.That(result.ExitCode).IsNotEqualTo(0);
            await Assert.That(result.StandardError).Contains("link", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    internal static RootCommand CreateCommand(PipelineCommandFixture fixture)
    {
        var runner = new SelectedBuildProcessRunner(fixture.ProcessRunner);
        return CliApplication.CreateRootCommand(fixture.Services with
        {
            ProcessRunner = runner,
            ReleaseCandidatePreparer = ReleaseCandidatePreparer.CreateDefault(runner, fixture.Services.GitRepositoryInspector)
        });
    }

    private sealed class SelectedBuildProcessRunner(PipelineCommandProcessRunner dotnet) : IExternalProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken token)
        {
            // Exercise the real embedded catalog validator while recording any attempted build as a test effect.
            if (request.Arguments.Count == 7 &&
                request.Arguments.Take(6).SequenceEqual(["-I", "-B", "-S", "-", "selected-build", "--catalog"]))
                return new ExternalProcessRunner().RunAsync(request, token);
            return dotnet.RunAsync(request, token);
        }
    }

    private static string SetUpRetailProfile(PipelineCommandFixture fixture, string defect)
    {
        string manifest = RetailAcceptanceEvidenceTests.WriteReleaseInputs(fixture.WorktreeRoot);
        var policy = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
        var current = policy["fixtures"]!.AsArray().Single(row => (string?)row!["id"] == "proto-current")!;
        int selected = defect switch
        {
            "older-save" or "false-producer" => 766861,
            "legacy-as-current" => 744825,
            _ => 764961
        };
        if (defect == "false-producer") current["producerBuild"] = selected;
        if (defect == "wrong-length") current["bytes"] = current["bytes"]!.GetValue<long>() + 1;
        if (defect is "no-native-bounds" or "legacy-as-current" or "wrong-native-targets" or "equal-bin" or
            "duplicate-unconfigured-tile" or "invalid-disabled-control" or "duplicate-unconfigured-control")
        {
            string layout = defect switch
            {
                "no-native-bounds" => "both-disabled",
                "equal-bin" or "duplicate-unconfigured-tile" or "invalid-disabled-control" or "duplicate-unconfigured-control" => defect,
                _ => "distinct"
            };
            var save = defect == "wrong-native-targets"
                ? SaveFixtureInspectorTests.Save(layout, producerBuild: selected)
                : SaveFixtureInspectorTests.Save(layout, selected, 8641761, 8214294);
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(manifest)!, "Proto-current.sav"), save);
            current["bytes"] = save.Length;
            current["sha256"] = Convert.ToHexStringLower(SHA256.HashData(save));
            current["producerBuild"] = selected;
        }
        if (defect == "false-legacy-producer")
        {
            var legacy = policy["fixtures"]!.AsArray().Single(row => (string?)row!["id"] == "proto-legacy")!;
            string savePath = Path.Combine(Path.GetDirectoryName(manifest)!, "proto-legacy.sav");
            var save = File.ReadAllBytes(savePath);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(save, 766861);
            File.WriteAllBytes(savePath, save);
            legacy["sha256"] = Convert.ToHexStringLower(SHA256.HashData(save));
        }
        if (defect == "short-intervening")
        {
            var intervening = policy["fixtures"]!.AsArray().Single(row => (string?)row!["id"] == "blueprints-intervening")!;
            var save = "bad save"u8.ToArray();
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(manifest)!, "blueprints-intervening.sav"), save);
            intervening["bytes"] = save.Length;
            intervening["sha256"] = Convert.ToHexStringLower(SHA256.HashData(save));
        }
        if (defect == "renamed-legacy")
        {
            var legacy = policy["fixtures"]!.AsArray().Single(row => (string?)row!["id"] == "proto-legacy")!;
            string directory = Path.GetDirectoryName(manifest)!;
            File.Move(Path.Combine(directory, "proto-legacy.sav"), Path.Combine(directory, "legacy-copied.sav"));
            legacy["file"] = "legacy-copied.sav";
        }
        File.WriteAllText(manifest, policy.ToJsonString());

        string catalog = Path.Combine(fixture.WorktreeRoot, "tools", "ci", "oni-references.json");
        var reference = JsonNode.Parse(File.ReadAllText(catalog))!;
        reference["package"]!["version"] = $"{selected}.{(defect == "invalid-catalog" ? 1 : 0)}.0";
        File.WriteAllText(catalog, reference.ToJsonString());
        string pin = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(manifest)));
        WriteRetailProfile(fixture, selected, pin, defect);
        if (defect == "missing-manifest") File.Delete(manifest);
        TestGitRepository.CommitAll(fixture.WorktreeRoot);
        return manifest;
    }

    internal static void WriteRetailProfile(PipelineCommandFixture fixture, int selected, string pin, string defect = "matching")
    {
        File.WriteAllText(Path.Combine(fixture.ModRoot, "mod.yaml"),
            $"title: Example Mod\ndescription: Example\nstaticID: {(defect == "unsupported-product" ? "Example.Mod" : "MaksymShostak.DeliveryTemperatureLimit")}\n");
        string declaredFloor = defect == "noncanonical-floor" ? $"'0{selected}'" : selected.ToString(System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(Path.Combine(fixture.ModRoot, "mod_info.yaml"),
            $"supportedContent: ALL\nminimumSupportedBuild: {declaredFloor}\nversion: 1.2.3\nAPIVersion: 2\n");
        File.WriteAllText(Path.Combine(fixture.ModRoot, "Example.csproj"), "<Project />\n");
        File.WriteAllBytes(Path.Combine(fixture.ModRoot, "preview.png"), [137, 80, 78, 71, 13, 10, 26, 10]);
        string profile = Path.Combine(fixture.ModRoot, "oni-mod-pipeline.toml");
        string definition = File.ReadAllText(profile)
            .Replace("schema-version = 1", $"schema-version = 1\nretail-fixture-manifest-sha256 = \"{pin}\"", StringComparison.Ordinal)
            .Replace("ExampleMod", "DeliveryTemperatureLimit", StringComparison.Ordinal)
            .Replace("[workshop-listing]", """
                [[package-files]]
                source = "{build-output}/DeliveryTemperatureLimit.dll"
                destination = "DeliveryTemperatureLimit.dll"

                [workshop-listing]
                """, StringComparison.Ordinal);
        if (defect == "duplicate-primary")
            definition = definition.Replace("[workshop-listing]", """
                [[package-files]]
                source = "{build-output}/DeliveryTemperatureLimit.dll"
                destination = "another.dll"

                [workshop-listing]
                """, StringComparison.Ordinal);
        if (defect == "stale-packaged-metadata")
        {
            File.WriteAllText(Path.Combine(fixture.ModRoot, "older_info.yaml"),
                $"supportedContent: ALL\nminimumSupportedBuild: {selected - 1}\nversion: 1.2.3\nAPIVersion: 2\n");
            definition = definition.Replace("source = \"mod_info.yaml\"", "source = \"older_info.yaml\"", StringComparison.Ordinal);
        }
        if (defect == "different-packaged-identity")
        {
            File.WriteAllText(Path.Combine(fixture.ModRoot, "other_mod.yaml"), "title: Other Mod\nstaticID: Example.Other\n");
            definition = definition.Replace("source = \"mod.yaml\"", "source = \"other_mod.yaml\"", StringComparison.Ordinal);
        }
        if (defect == "invalid-package-destination")
            definition = definition.Replace("[workshop-listing]", """
                [[package-files]]
                source = "mod_info.yaml"
                destination = "extra\nfile.yaml"

                [workshop-listing]
                """, StringComparison.Ordinal);
        string checks = string.Join("\n", AcceptanceEvidencePolicy.RetailCheckIds.Select(id => $"""
            [[acceptance-checks]]
            id = "{id}"
            title = "{id}"
            required = true
            evidence-source = "retail-player"
            """));
        File.WriteAllText(profile, definition + "\n" + """
            [build]
            entry-point = "Example.csproj"
            configuration = "Release"
            game-managed-directory-property = "OniManagedAssemblyDirectory"
            primary-output = "{build-output}/DeliveryTemperatureLimit.dll"
            """ + "\n" + checks);
    }
}
