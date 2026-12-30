namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One take's irreversible binding. Only the observer thread feeds snapshots and events.</summary>
internal sealed class WorkshopWindowLifetime(WorkshopWindowLifetime.Peer authenticated, bool proofOfConcept = false) : IDisposable
{
    /// <summary>Windows PID, creation FILETIME and interactive session of the live peer.</summary>
    internal readonly record struct Peer(uint ProcessId, long Started, uint Session);

    /// <summary>One visible top-level peer window with physical client dimensions.</summary>
    internal readonly record struct Client(nint Handle, uint ProcessId, uint ThreadId, int Width, int Height,
        bool Enabled, bool Minimized, bool Cloaked, bool Owned);

    private readonly CancellationTokenSource lost = new();
    private Client? bound;
    private Task? cancellation;
    internal CancellationToken Lost => lost.Token;
    internal string? LossReason { get; private set; }

    /// <summary>Accept exactly one stable, usable player window. No size filtering before the ambiguity check.</summary>
    internal Client Observe(Peer peer, IReadOnlyList<Client> visible)
    {
        string? reason = null;
        if (!Lost.IsCancellationRequested && peer == authenticated && visible.Count == 1)
        {
            var client = visible[0];
            if (client.ProcessId == authenticated.ProcessId && client.Handle != 0 && client.ThreadId != 0 &&
                client.Enabled && !client.Minimized && !client.Cloaked && !client.Owned &&
                client.Width > 0 && client.Height > 0 &&
                (proofOfConcept || (client.Width >= 1920 && client.Height >= 1080 && 9L * client.Width == 16L * client.Height)) &&
                (bound is null || bound == client))
            {
                bound = client;
                return client;
            }
            reason = !client.Enabled ? "window-disabled" :
                client.Minimized || client.Cloaked || client.Owned ? "window-unusable" :
                client.ProcessId != authenticated.ProcessId || client.Handle == 0 || client.ThreadId == 0 ||
                bound is { } prior && (prior.Handle != client.Handle || prior.ThreadId != client.ThreadId)
                    ? "window-identity" : "window-size";
        }
        Invalidate(reason ?? (Lost.IsCancellationRequested ? null : peer != authenticated ? "player-identity" :
            visible.Count == 0 ? "window-missing" : "window-ambiguous"));
        throw new InvalidDataException(proofOfConcept
            ? "A single stable player client with positive dimensions is required."
            : "A single stable 16:9 player client of at least 1920x1080 is required.");
    }

    /// <summary>Process-scoped WinEvents can invalidate a binding even between identical observations.</summary>
    internal void OnEvent(uint code, nint handle, int objectId, int childId)
    {
        const uint dialogStart = 0x0010, minimizeStart = 0x0016;
        const uint create = 0x8000, destroy = 0x8001, hide = 0x8003, cloaked = 0x8017;
        if (code == dialogStart || (bound?.Handle == handle &&
            (code == minimizeStart || (objectId == 0 && childId == 0 && code is create or destroy or hide or cloaked))))
            Invalidate(code switch
            {
                dialogStart => "native-dialog", minimizeStart => "window-minimized", create => "window-created",
                destroy => "window-destroyed", hide => "window-hidden", _ => "window-cloaked"
            });
    }

    /// <summary>Signal immediately, without running recorder callbacks on the native message pump.</summary>
    internal void Invalidate(string? reason = null)
    {
        lock (lost)
        {
            LossReason ??= reason;
            cancellation ??= lost.CancelAsync();
        }
    }

    /// <summary>Release after the observer joins and cancellation callbacks finish.</summary>
    public void Dispose()
    {
        Invalidate();
        try
        {
            cancellation!.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
        }
        finally
        {
            if (cancellation!.IsCompleted) lost.Dispose();
        }
    }
}
