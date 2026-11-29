using System.Diagnostics;
using System.Text.Json;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.SupportReporting;

public sealed class BoundSupportReportFileTests
{
    [Test]
    public async Task ReportAction_BindsTheBrowserSummaryToTheBytesPromotedByTheGameSerializer()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("This installed game serializer check uses the Windows desktop CLR.");
        var locator = PipelineProvenanceBoundAssemblyLocator.CreateForCurrentPipelineEnvironment();
        var builds = locator.ProbeExactPipelineBuildDataRows();
        if (builds.Count == 0) Skip.Test("A bound merged build is needed for the physical JSON writer.");
        string managed = Environment.GetEnvironmentVariable("ONI_MANAGED_ASSEMBLY_DIRECTORY")
            ?? throw new InvalidOperationException("The installed game serializer must be identified.");
        using var directory = new PipelineTestTemporaryDirectory();
        string dataDirectory = Directory.CreateDirectory(Path.Combine(directory.Path, "дані-測試")).FullName;
        var build = builds.Single();
        // Execute the fixture version recorded by the build, even when the checkout contains local edits.
        string probe = Path.Combine(directory.Path, "WriteBoundSupportReport.ps1");
        await File.WriteAllBytesAsync(probe, CommittedWorkshopInventory.ReadCommittedFile(
            locator.RepositoryRoot, build.SourceCommit, "tests/fixtures/WriteBoundSupportReport.ps1"));
        await File.WriteAllTextAsync(Path.Combine(dataDirectory, "dummy.log"), new string('x', 32 * 1024) + "\n/fixture/home/private-log-detail");
        var session = new SupportReportSession();
        var opened = new List<string>();
        JsonElement observation = default;

        string? Create(SupportReportKind kind)
        {
            // ONI ships a desktop Json.NET binary. Run its real writer outside the net10 test host.
            var launch = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
                probe, "-ModAssembly", build.AssemblyPath, "-ManagedDirectory", managed,
                "-DataDirectory", dataDirectory, "-Kind", kind.ToString() })
                launch.ArgumentList.Add(arg);
            using var process = Process.Start(launch) ?? throw new IOException("Could not start the game serializer fixture.");
            var stderr = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(60_000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The game serializer fixture did not finish.");
            }
            if (process.ExitCode != 0) throw new InvalidDataException(stderr.GetAwaiter().GetResult());
            using var report = JsonDocument.Parse(stdout.GetAwaiter().GetResult());
            observation = report.RootElement.Clone();
            return observation.GetProperty("summary").GetString();
        }

        await Assert.That(session.Create(false, Create, opened.Add)).IsTrue();
        await Assert.That(observation.GetProperty("opens").GetInt32()).IsEqualTo(0);
        await Assert.That(opened).IsEmpty();
        using var standard = JsonDocument.Parse(await File.ReadAllBytesAsync(observation.GetProperty("path").GetString()!));
        await Assert.That(standard.RootElement.TryGetProperty("playerLog", out _)).IsFalse();

        session.IncludeGameLog = true;
        await Assert.That(session.Create(true, Create, opened.Add)).IsTrue();
        string path = observation.GetProperty("path").GetString()!;
        byte[] bytes = await File.ReadAllBytesAsync(path);
        using var saved = JsonDocument.Parse(bytes);
        var log = saved.RootElement.GetProperty("playerLog");
        await Assert.That(observation.GetProperty("opens").GetInt32()).IsEqualTo(1);
        await Assert.That(observation.GetProperty("originalTruncated").GetBoolean()).IsFalse();
        await Assert.That(observation.GetProperty("presentedTruncated").GetBoolean() && log.GetProperty("truncated").GetBoolean()).IsTrue();
        await Assert.That(bytes.Length < 12 * 1024 * 1024).IsTrue();
        await Assert.That(log.GetProperty("content").GetString()!).EndsWith("<USER_PROFILE>/private-log-detail");
        string url = Uri.UnescapeDataString(opened.Single());
        await Assert.That(url).Contains(saved.RootElement.GetProperty("reportId").GetString()!);
        await Assert.That(url).Contains("Player.log excerpt: shortened");
        await Assert.That(url).DoesNotContain("private-log-detail");
        await Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp-*")).IsEmpty();
        Console.WriteLine($"Stored UTF-8 bytes={bytes.Length}, standard log opens=0, extended log opens=1, browser callbacks={opened.Count}.");
    }
}
