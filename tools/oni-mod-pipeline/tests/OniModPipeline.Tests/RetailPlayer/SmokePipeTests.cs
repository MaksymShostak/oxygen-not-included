using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SmokePipeTests
{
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
