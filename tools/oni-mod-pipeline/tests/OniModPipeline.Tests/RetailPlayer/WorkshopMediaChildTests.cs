using MaksymShostak.OniModPipeline.RetailPlayer;
using Child = MaksymShostak.OniModPipeline.RetailPlayer.WorkshopMediaChild;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopMediaChildTests
{
    [Test]
    public async Task PrivateProgressIdentifiesEveryUnconfirmedChildWithoutOtherFailureDetails()
    {
        var recorder = new Child.UnresolvedException("ffmpeg.exe PID 31 created 122", new IOException("private cause"));
        var probe = new Child.UnresolvedException(new Peer().Identity, new IOException("private cause"));
        var failure = new AggregateException(recorder, new AggregateException(new IOException("private cleanup"), probe));
        using var progress = new StringWriter();
        bool pending = false;

        RetailAttemptLease.MediaRecovery.ReportUnresolvedChildren(failure, progress, ref pending);

        await Assert.That(pending).IsTrue();
        await Assert.That(progress.ToString()).IsEqualTo(
            $"{recorder.Message}{progress.NewLine}{probe.Message}{progress.NewLine}");
    }

    [Test]
    public async Task PipeFaultStopsTheProducerEvenWithNoOutputReady()
    {
        var peer = new Peer { OnErrorRead = () => throw new EndOfStreamException(), ExitOnStop = true };
        using var output = new MemoryStream();
        using var status = new MemoryStream();
        await Assert.That(async () => await Child.DrainAsync(peer, output, 1, status, 1, CancellationToken.None, new()))
            .Throws<EndOfStreamException>();
        await Assert.That(peer.Stops).IsEqualTo(1);
        await Assert.That(peer.Reads).IsEqualTo(2);
    }

    [Test]
    public async Task OverflowAndFailedStopLeaveAnIdentifiedChildAndNoPendingRead()
    {
        var peer = new Peer { Error = [1, 2], RefuseStop = true };
        using var output = new MemoryStream();
        using var status = new MemoryStream();
        try
        {
            await Child.DrainAsync(peer, output, 3, status, 1, CancellationToken.None, new());
            Assert.Fail("Unsettled recorder was accepted.");
        }
        catch (Child.UnresolvedException failure)
        {
            await Assert.That(failure.Message).Contains(peer.Identity);
            await Assert.That(failure.InnerException!.ToString()).Contains("Excessive");
            await Assert.That(failure.InnerException.ToString()).Contains("stop refused");
        }
        await Assert.That(peer.Stops).IsEqualTo(1);
        await Assert.That(peer.ExitBudget).IsEqualTo(2000);
        await Assert.That(peer.Reads).IsEqualTo(2);
        await Assert.That(status.Length).IsEqualTo(0L);
    }

    [Test]
    public async Task CancellationAndUnconfirmedStopCannotAcceptACompletedPayload()
    {
        using var cancellation = new CancellationTokenSource();
        var peer = new Peer { Output = [8], OnErrorRead = cancellation.Cancel };
        using var output = new MemoryStream();
        using var status = new MemoryStream();
        await Assert.That(async () => await Child.DrainAsync(peer, output, 1, status, 1, cancellation.Token, new()))
            .Throws<Child.UnresolvedException>();
        await Assert.That(output.Length).IsEqualTo(1L);
        await Assert.That(peer.Stops).IsEqualTo(1);
        await Assert.That(peer.ExitBudget).IsEqualTo(2000);
    }

    [Test]
    public async Task OutputFailureStopsOnceWithoutWaitingForIdlePeer()
    {
        var peer = new Peer { Output = [8], ExitOnStop = true };
        using var output = new MemoryStream([], writable: false);
        using var status = new MemoryStream();
        await Assert.That(async () => await Child.DrainAsync(peer, output, 1, status, 1, CancellationToken.None, new()))
            .Throws<NotSupportedException>();
        await Assert.That(peer.Stops).IsEqualTo(1);
        await Assert.That(peer.Reads).IsEqualTo(1);
    }

    [Test]
    public async Task ExitStillDrainsBothPipesAtTheirExactLimits()
    {
        var peer = new Peer { Output = [8], Error = [9, 10], Exited = true };
        using var output = new MemoryStream();
        using var status = new MemoryStream();
        await Child.DrainAsync(peer, output, 1, status, 2, CancellationToken.None, new());
        await Assert.That(output.ToArray()).IsEquivalentTo(new byte[] { 8 });
        await Assert.That(status.ToArray()).IsEquivalentTo(new byte[] { 9, 10 });
        await Assert.That(peer.Stops).IsEqualTo(0);
        await Assert.That(peer.Reads).IsEqualTo(4);
    }

    internal sealed class Peer : Child.IPeer
    {
        public string Identity => "ffprobe.exe PID 32 created 123";
        public int ExitCode => 0;
        internal byte[] Output = [], Error = [];
        internal bool RefuseStop, ExitOnStop, Exited;
        internal int Stops, ExitBudget, Reads;
        internal Action? OnErrorRead;

        public int ReadAvailable(bool error, byte[] buffer)
        {
            Reads++;
            if (error) OnErrorRead?.Invoke();
            ref byte[] bytes = ref (error ? ref Error : ref Output);
            if (bytes.Length == 0) return Exited ? -1 : 0;
            bytes.CopyTo(buffer, 0);
            int length = bytes.Length;
            bytes = [];
            return length;
        }

        public void Kill()
        {
            Stops++;
            if (RefuseStop) throw new IOException("stop refused");
            Exited = ExitOnStop;
        }

        public bool WaitForExit(int milliseconds)
        {
            ExitBudget = milliseconds;
            return Exited;
        }
    }
}
