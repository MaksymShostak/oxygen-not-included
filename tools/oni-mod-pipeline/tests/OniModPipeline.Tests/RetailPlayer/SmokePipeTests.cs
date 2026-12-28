using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SmokePipeTests
{
    [Test]
    [Arguments("media-held")]
    [Arguments("media-view")]
    [Arguments("blocked-send")]
    [Arguments("disconnect")]
    public async Task HeldSceneObservesLossWithoutStealingReplies(string trial)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("The hold observes an asynchronous Windows pipe.");
        using var self = Process.GetCurrentProcess();
        var name = "oni-hold-test-" + Guid.NewGuid().ToString("N");
        using var server = new SmokePipe(name);
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var permit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var lost = new CancellationTokenSource();
        var checking = server.AcceptPlayerAsync(Environment.ProcessPath!, self.SessionId,
            self.StartTime.ToUniversalTime().AddSeconds(-1), permit.Token);
        await client.ConnectAsync(permit.Token);
        using var peer = await checking;
        await using var hold = new WorkshopCaptureLifetime(permit.Token, lost.Token, server.IsPeerConnected,
            DateTime.UtcNow.AddMinutes(2), TimeSpan.FromMinutes(2));
        var body = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, kind = "media-held",
            attemptId = "current", nonce = "challenge" });
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        async Task FinishReplyAsync(ValueTask headerWrite)
        {
            await headerWrite;
            await client.WriteAsync(body, permit.Token);
        }
        async Task<JsonElement> CheckAndReceiveAsync()
        {
            hold.Check();
            return await server.ReceiveAsync("current", "challenge", "media-held", hold.Token);
        }

        // With zero input quota the header write can wait for a reader. Probe the queued
        // header first, then join both sides under the permit even if the probe throws.
        var headerWrite = client.WriteAsync(header, permit.Token);
        var read = CheckAndReceiveAsync();
        await Task.WhenAll(read, FinishReplyAsync(headerWrite));
        var reply = await read;
        await Assert.That(reply.GetProperty("kind").GetString()).IsEqualTo("media-held");
        if (trial == "disconnect")
        {
            // A refused hold has no outstanding read and the player itself is still alive.
            var recording = Task.Delay(Timeout.Infinite, hold.Token);
            client.Close();
            await Assert.That(server.IsPeerConnected()).IsFalse();
            await Task.WhenAny(recording, Task.Delay(Timeout.Infinite, permit.Token));
            await Assert.That(recording.IsCanceled).IsTrue();
            await Assert.That(peer.HasExited).IsFalse();
        }
        else if (trial == "blocked-send")
        {
            // The client deliberately stops reading. Fill the pipe until a write is outstanding.
            var message = new { payload = new string('x', 60000) };
            async Task SendUntilBlocked()
            {
                for (int i = 0; i < 16; ++i)
                    await server.SendAsync(message, hold.Token);
            }
            var pending = SendUntilBlocked();
            lost.Cancel();
            try { await pending; }
            catch (OperationCanceledException) { }
            await Assert.That(pending.IsCanceled).IsTrue();
        }
        else
        {
            var pending = server.ReceiveAsync("current", "challenge", trial, hold.Token);
            lost.Cancel();
            try { await pending; }
            catch (OperationCanceledException) { }
            await Assert.That(pending.IsCanceled).IsTrue();
        }
        await Assert.That(permit.IsCancellationRequested).IsFalse();
    }

    [Test]
    [Arguments("valid")]
    [Arguments("oversize")]
    [Arguments("stale")]
    [Arguments("truncated")]
    public async Task Receive_BindsFramedObservationsToTheActualWindowsPeer(string trial)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("The retail peer-identity check uses the Windows pipe API.");
        using var self = Process.GetCurrentProcess();
        // This private endpoint never listens on the retail mod's well-known session pipe.
        var name = "oni-pipe-test-" + Guid.NewGuid().ToString("N");
        using var server = new SmokePipe(name);
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var checking = server.AcceptPlayerAsync(Environment.ProcessPath!, self.SessionId,
            self.StartTime.ToUniversalTime().AddSeconds(-1), timeout.Token);
        await client.ConnectAsync(timeout.Token);
        using var peer = await checking;
        await Assert.That(peer.Id).IsEqualTo(self.Id);
        string id = trial == "stale" ? "previous" : "current";
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, kind = "identity", attemptId = id, nonce = "test-challenge" });
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, trial == "oversize" ? int.MaxValue : body.Length);
        var read = server.ReceiveAsync("current", "test-challenge", "identity", timeout.Token);
        await client.WriteAsync(header, timeout.Token);
        if (trial == "truncated") client.Close();
        else if (trial != "oversize") await client.WriteAsync(body, timeout.Token);
        if (trial == "valid") await Assert.That((await read).GetProperty("attemptId").GetString()).IsEqualTo("current");
        else if (trial == "truncated") await Assert.That(async () => await read).Throws<EndOfStreamException>();
        else await Assert.That(async () => await read).Throws<InvalidDataException>();
    }
}
