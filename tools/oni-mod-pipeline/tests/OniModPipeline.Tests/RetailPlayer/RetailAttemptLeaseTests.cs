using System.Diagnostics;
using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class RetailAttemptLeaseTests
{
    [Test]
    public async Task Arm_OneWriterPublishesAFreshAccountLocalAuthorization()
    {
        using var temp = new TemporaryDirectory();
        var path = temp.GetPath("profile.lock");
        using var lease = new RetailAttemptLease(path);
        using var process = Process.GetCurrentProcess();
        string id = Guid.NewGuid().ToString("N"), nonce = new('f', 64);
        lease.Reconcile(null);
        lease.Arm(id, nonce, process, DateTime.UtcNow.AddMinutes(1), "shared-profile-smoke");
        using var reader = File.OpenRead(temp.GetPath("active-attempt.json"));
        using var record = await JsonDocument.ParseAsync(reader);
        await Assert.That(record.RootElement.GetProperty("attemptId").GetString()).IsEqualTo(id);
        await Assert.That(record.RootElement.GetProperty("nonce").GetString()).IsEqualTo(nonce);
        await Assert.That(record.RootElement.GetProperty("hostProcessId").GetInt32()).IsEqualTo(process.Id);
        await Assert.That(record.RootElement.GetProperty("hostStartedMs").GetInt64()).IsEqualTo(
            new DateTimeOffset(process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds());
        if (OperatingSystem.IsWindows())
            await Assert.That(() => { using var duplicate = new RetailAttemptLease(path); }).Throws<IOException>();
    }

    [Test]
    public async Task Recovery_RemovesAuthorizationAndRequiresTheExactPriorAttempt()
    {
        using var temp = new TemporaryDirectory();
        var path = temp.GetPath("profile.lock");
        var id = Guid.NewGuid().ToString("N");
        using (var first = new RetailAttemptLease(path)) first.RequireRecovery(id);
        using var retry = new RetailAttemptLease(path);
        await Assert.That(() => retry.Reconcile(null)).Throws<InvalidDataException>();
        await Assert.That(() => retry.Reconcile(Guid.NewGuid().ToString("N"))).Throws<InvalidDataException>();
        // A partial next publication must never replace the last durable recovery decision.
        await File.WriteAllTextAsync(temp.GetPath("active-attempt.json.interrupted.partial"), "{");
        using (var file = File.OpenRead(temp.GetPath("active-attempt.json")))
        using (var record = await JsonDocument.ParseAsync(file))
            await Assert.That(record.RootElement.TryGetProperty("nonce", out _)).IsFalse();
        retry.Reconcile(id);
        retry.Reconcile(null);
        await Assert.That(new FileInfo(path).Length).IsEqualTo(0L);
    }
}
