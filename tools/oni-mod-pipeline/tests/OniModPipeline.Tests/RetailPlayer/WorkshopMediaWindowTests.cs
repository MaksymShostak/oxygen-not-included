using MaksymShostak.OniModPipeline.RetailPlayer;
using static MaksymShostak.OniModPipeline.RetailPlayer.WorkshopWindowLifetime;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

/// <summary>Controlled peer observations, without a desktop, recorder or game.</summary>
public sealed class WorkshopMediaWindowTests
{
    private static readonly Peer Player = new(40188, 123456789, 1);
    private static readonly Client Original = new(33165688, 40188, 34396, 1920, 1080, true, false, false, false);

    [Test]
    public async Task SameWindowSurvivesUnrelatedObjectNotifications()
    {
        using var lifetime = new WorkshopWindowLifetime(Player);
        var large = Original with { Width = 2560, Height = 1440 };
        await Assert.That(lifetime.Observe(Player, [large])).IsEqualTo(large);
        lifetime.OnEvent(0x8001, 33231224, 0, 0);
        lifetime.OnEvent(0x8001, Original.Handle, -4, 0);
        lifetime.OnEvent(0x8001, Original.Handle, 0, 1);
        await Assert.That(lifetime.Observe(Player, [large])).IsEqualTo(large);
        await Assert.That(lifetime.Lost.IsCancellationRequested).IsFalse();
    }

    [Test]
    [Arguments(1280, 720)]
    [Arguments(2256, 1504)]
    public async Task OnlyProofOfConceptAcceptsStableNativeSize(int width, int height)
    {
        var client = Original with { Width = width, Height = height };
        using var strict = new WorkshopWindowLifetime(Player);
        await Assert.That(() => strict.Observe(Player, [client])).Throws<InvalidDataException>();
        using var proof = new WorkshopWindowLifetime(Player, proofOfConcept: true);
        await Assert.That(proof.Observe(Player, [client])).IsEqualTo(client);
        await Assert.That(proof.Observe(Player, [client])).IsEqualTo(client);
        await Assert.That(() => proof.Observe(Player, [Original])).Throws<InvalidDataException>();
        await Assert.That(() => proof.Observe(Player, [client])).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RejectsAbsentAmbiguousOrUnusableClients(bool proofOfConcept)
    {
        async Task Reject(params Client[] clients)
        {
            using var lifetime = new WorkshopWindowLifetime(Player, proofOfConcept);
            await Assert.That(() => lifetime.Observe(Player, clients)).Throws<InvalidDataException>();
            await Assert.That(lifetime.Lost.IsCancellationRequested).IsTrue();
        }

        await Reject();
        await Reject(Original, Original with { Handle = 33231224, Width = 400, Height = 200, Owned = true });
        await Reject(Original with { Handle = 0 });
        await Reject(Original with { ThreadId = 0 });
        await Reject(Original with { ProcessId = 40189 });
        await Reject(Original with { Width = 0 });
        await Reject(Original with { Height = 0 });
        await Reject(Original with { Enabled = false });
        await Reject(Original with { Minimized = true });
        await Reject(Original with { Cloaked = true });
        await Reject(Original with { Owned = true });
    }

    [Test]
    public async Task ProofBindingReportsFirstRefusalOnceEvenWhenCleanupFails()
    {
        var reports = new List<string>();
        WorkshopMediaWindow Bind(WorkshopMediaWindow.BindingDiagnostic diagnostic)
        {
            using var lifetime = new WorkshopWindowLifetime(Player, proofOfConcept: true);
            try { lifetime.Observe(Player, [Original, Original with { Handle = 33231224 }]); }
            catch (InvalidDataException)
            {
                lifetime.Invalidate("desktop-visibility");
                diagnostic.Capture(lifetime);
                throw new TimeoutException("Private cleanup detail");
            }
            throw new InvalidOperationException("Accepted ambiguous windows.");
        }

        await Assert.That(() => WorkshopMediaWindow.BindingDiagnostic.Bind(Bind, reports.Add)).Throws<TimeoutException>();
        await Assert.That(reports.Single()).IsEqualTo("Workshop window binding failed (window-ambiguous).");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SnapshotDriftEndsTakePermanently(bool proofOfConcept)
    {
        async Task Drift(Peer peer, Client client)
        {
            using var lifetime = new WorkshopWindowLifetime(Player, proofOfConcept);
            lifetime.Observe(Player, [Original]);
            await Assert.That(() => lifetime.Observe(peer, [client])).Throws<InvalidDataException>();
            await Assert.That(lifetime.Lost.IsCancellationRequested).IsTrue();
            await Assert.That(() => lifetime.Observe(Player, [Original])).Throws<InvalidDataException>();
        }

        await Drift(Player with { Started = 123456790 }, Original);
        await Drift(Player with { Session = 2 }, Original);
        await Drift(Player with { ProcessId = 40189 }, Original with { ProcessId = 40189 });
        await Drift(Player, Original with { Handle = 33231224 });
        await Drift(Player, Original with { ThreadId = 34397 });
        await Drift(Player, Original with { Width = 3840, Height = 2160 });
    }

    [Test]
    [Arguments(0x8001)] // destroyed, then same numeric handle reused
    [Arguments(0x8000)] // recreated
    [Arguments(0x8003)] // hidden
    [Arguments(0x8017)] // cloaked
    [Arguments(0x0016)] // minimized
    public async Task LostLifetimeCannotBeRevivedByAnIdenticalSnapshot(int code)
    {
        using var lifetime = new WorkshopWindowLifetime(Player);
        lifetime.Observe(Player, [Original]);
        lifetime.OnEvent((uint)code, Original.Handle, 0, 0);
        await Assert.That(lifetime.Lost.IsCancellationRequested).IsTrue();
        await Assert.That(() => lifetime.Observe(Player, [Original])).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task HideThenDestroyPreservesFirstLossReasonAfterRetry(bool proofOfConcept)
    {
        using var lifetime = new WorkshopWindowLifetime(Player, proofOfConcept);
        lifetime.Observe(Player, [Original]);
        lifetime.OnEvent(0x8003, Original.Handle, 0, 0); // hidden
        lifetime.OnEvent(0x8001, Original.Handle, 0, 0); // destroyed
        await Assert.That(() => lifetime.Observe(Player, [Original])).Throws<InvalidDataException>();
        await Assert.That(lifetime.Lost.IsCancellationRequested).IsTrue();
        await Assert.That(lifetime.LossReason).IsEqualTo("window-hidden");
    }

    [Test]
    public async Task TransientPeerDialogInvalidatesEvenAfterDismissal()
    {
        using var lifetime = new WorkshopWindowLifetime(Player);
        lifetime.Observe(Player, [Original]);
        lifetime.OnEvent(0x0010, 33231224, 0, 0);
        await Assert.That(lifetime.Lost.IsCancellationRequested).IsTrue();
        await Assert.That(() => lifetime.Observe(Player, [Original])).Throws<InvalidDataException>();
    }
}
