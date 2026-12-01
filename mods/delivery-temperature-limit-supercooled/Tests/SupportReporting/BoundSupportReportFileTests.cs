using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DeliveryTemperatureLimit.Tests.DeliveryTemperatureAssemblyContracts;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.SupportReporting;

public sealed class BoundSupportReportFileTests
{
    [Test]
    [Arguments(SupportReportCase.StandardLocal)]
    [Arguments(SupportReportCase.LongLocal)]
    [Arguments(SupportReportCase.LongHandoff)]
    [Arguments(SupportReportCase.ExtendedHandoff)]
    [Arguments(SupportReportCase.LongExtendedHandoff)]
    public async Task ReportAction_BindsTheBrowserSummaryToTheBytesPromotedByTheGameSerializer(SupportReportCase trial)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("This installed game serializer check uses the Windows desktop CLR.");
        var locator = PipelineProvenanceBoundAssemblyLocator.CreateForCurrentPipelineEnvironment();
        var builds = locator.ProbeExactPipelineBuildDataRows();
        if (builds.Count == 0) Skip.Test("A bound merged build is needed for the physical JSON writer.");
        string compileManaged = Environment.GetEnvironmentVariable("ONI_MANAGED_ASSEMBLY_DIRECTORY")
            ?? throw new InvalidOperationException("The game references must be identified.");
        string? compatibilityManaged = Environment.GetEnvironmentVariable("DELIVERY_TEMPERATURE_LIMIT_REPORT_RUNTIME_MANAGED_DIRECTORY");
        string managed = compatibilityManaged ?? compileManaged;
        using var directory = new PipelineTestTemporaryDirectory();
        string dataDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "дані-測試")).FullName;
        var build = builds.Single();
        using var receipt = JsonDocument.Parse(await File.ReadAllBytesAsync(build.EvidencePath));
        var compileReference = receipt.RootElement.GetProperty("gameReferences").EnumerateArray().Single(r =>
            string.Equals(Path.GetFileName(r.GetProperty("path").GetString()), "Assembly-CSharp.dll", StringComparison.OrdinalIgnoreCase));
        string compileDll = Path.Combine(compileManaged, "Assembly-CSharp.dll");
        await using var referenceStream = File.OpenRead(compileDll);
        string referenceHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(referenceStream));
        await Assert.That(referenceHash).IsEqualTo(compileReference.GetProperty("sha256").GetString());
        int BuildOf(string assembly) => Convert.ToInt32(
            DeliveryTemperatureAssemblyMetadataReader.ReadFieldConstant(assembly, "KleiVersion", "ChangeList"), CultureInfo.InvariantCulture);
        int expectedBuild = BuildOf(Path.Combine(managed, "Assembly-CSharp.dll"));
        if (compatibilityManaged != null) await Assert.That(expectedBuild).IsNotEqualTo(BuildOf(compileDll));
        // Execute the fixture version recorded by the build, even when the checkout contains local edits.
        string probe = Path.Combine(directory.Path, "WriteBoundSupportReport.ps1");
        await File.WriteAllBytesAsync(probe, CommittedWorkshopInventory.ReadCommittedFile(
            locator.RepositoryRoot, build.SourceCommit, "tests/fixtures/WriteBoundSupportReport.ps1"));
        await File.WriteAllTextAsync(Path.Combine(dataDirectory, "dummy.log"), new string('x', 32 * 1024) + "\n/fixture/home/private-log-detail");
        bool extended = trial is SupportReportCase.ExtendedHandoff or SupportReportCase.LongExtendedHandoff;
        bool handoff = trial is not (SupportReportCase.StandardLocal or SupportReportCase.LongLocal);
        bool longSummary = trial is SupportReportCase.LongLocal or SupportReportCase.LongHandoff or SupportReportCase.LongExtendedHandoff;
        var launch = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            probe, "-ModAssembly", build.AssemblyPath, "-ManagedDirectory", managed,
            "-DataDirectory", dataDirectory, "-Kind", extended ? "ExtendedPlayerLog" : "Standard" })
            launch.ArgumentList.Add(arg);
        if (handoff) launch.ArgumentList.Add("-RequestHandoff");
        if (longSummary) launch.ArgumentList.Add("-LongSummary");
        using var process = Process.Start(launch) ?? throw new IOException("Could not start the game serializer fixture.");
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(60_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The game serializer fixture did not finish.");
        }
        if (process.ExitCode != 0) throw new InvalidDataException(await stderr);
        using var output = JsonDocument.Parse(await stdout);
        var observation = output.RootElement;
        string path = observation.GetProperty("path").GetString()!;
        byte[] bytes = await File.ReadAllBytesAsync(path);
        using var saved = JsonDocument.Parse(bytes);
        var report = saved.RootElement;
        string summary = observation.GetProperty("summary").GetString()!;
        string runtimeVersion = expectedBuild.ToString(CultureInfo.InvariantCulture);
        var game = report.GetProperty("game");
        await Assert.That(game.GetProperty("build").GetProperty("value").GetString()).IsEqualTo(runtimeVersion);
        string branch = observation.GetProperty("runtimeBranch").GetString()!;
        await Assert.That(game.GetProperty("branch").GetProperty("value").GetString()).IsEqualTo(branch);
        await Assert.That(summary).Contains($"- ONI build / branch: `{runtimeVersion}` / `{branch}`");
        var mods = report.GetProperty("activeMods");
        await Assert.That(mods[0].GetProperty("title").GetString()).IsEqualTo("Working copy <USER_PROFILE>/local-mod");
        await Assert.That(mods[0].GetProperty("declaredVersion").GetProperty("value").GetString()).IsEqualTo("<USER_PROFILE>/dev");
        await Assert.That(mods[1].GetProperty("title").GetString()).IsEqualTo("Ordinary Mod");
        await Assert.That(report.GetProperty("privacy").GetProperty("redacted")[0].GetString()).IsEqualTo("<USER_PROFILE>");
        await Assert.That(report.GetRawText()).DoesNotContain("/fixture/home");
        await Assert.That(report.TryGetProperty("playerLog", out var log)).IsEqualTo(extended);
        await Assert.That(observation.GetProperty("opens").GetInt32()).IsEqualTo(extended ? 1 : 0);
        if (extended)
        {
            await Assert.That(observation.GetProperty("originalTruncated").GetBoolean()).IsFalse();
            await Assert.That(observation.GetProperty("presentedTruncated").GetBoolean() && log.GetProperty("truncated").GetBoolean()).IsTrue();
            await Assert.That(log.GetProperty("content").GetString()!).EndsWith("<USER_PROFILE>/private-log-detail");
        }
        await Assert.That(bytes.Length < 12 * 1024 * 1024).IsTrue();
        await Assert.That(report.GetProperty("generation").GetProperty("issueSummaryWasShortened").GetBoolean()).IsEqualTo(handoff && longSummary);
        await Assert.That(observation.GetProperty("browserCalls").GetInt32()).IsEqualTo(handoff ? 1 : 0);
        await Assert.That(observation.TryGetProperty("url", out var url)).IsEqualTo(handoff);
        if (handoff)
        {
            string encoded = url.GetString()!;
            const string prefix = "https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-bug.yml&diagnostics=";
            await Assert.That(encoded).StartsWith(prefix);
            await Assert.That(encoded.Length).IsLessThanOrEqualTo(1800);
            string prefill = Uri.UnescapeDataString(encoded[prefix.Length..]);
            await Assert.That(encoded).IsEqualTo(prefix + Uri.EscapeDataString(prefill));
            await Assert.That(prefill).Contains(report.GetProperty("reportId").GetString()!);
            await Assert.That(prefill).DoesNotContain("private-log-detail");
            if (extended) await Assert.That(prefill).Contains("Player.log excerpt: shortened");
            if (longSummary)
            {
                const string marker = "… [summary shortened; full details are in the local report file]";
                await Assert.That(prefill).EndsWith(marker);
                await Assert.That(summary).StartsWith(prefill[..^marker.Length]);
                await Assert.That((prefix + summary).Length).IsLessThanOrEqualTo(1800);
                await Assert.That((prefix + Uri.EscapeDataString(summary)).Length).IsGreaterThan(1800);
            }
            else await Assert.That(prefill).IsEqualTo(summary);
        }
        await Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp-*")).IsEmpty();
        int urlLength = handoff ? url.GetString()!.Length : 0;
        Console.WriteLine($"Reference SHA-256={referenceHash}, runtime build={expectedBuild}, stored bytes={bytes.Length}, captured URL characters={urlLength}.");
    }

    public enum SupportReportCase { StandardLocal, LongLocal, LongHandoff, ExtendedHandoff, LongExtendedHandoff }
}
