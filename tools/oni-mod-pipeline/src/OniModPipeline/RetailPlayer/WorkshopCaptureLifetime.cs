namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Caller cancellation ends new work. Revocation and the original deadline end even normal exit.</summary>
internal sealed class WorkshopPermitLifetime : IDisposable
{
    private readonly CancellationTokenSource authority;
    private readonly CancellationTokenSource work;
    internal CancellationToken Work => work.Token;
    internal CancellationToken Exit => authority.Token;

    internal WorkshopPermitLifetime(CancellationToken caller, CancellationToken revoked, TimeSpan remaining)
    {
        authority = CancellationTokenSource.CreateLinkedTokenSource(revoked);
        authority.CancelAfter(remaining);
        work = CancellationTokenSource.CreateLinkedTokenSource(caller, authority.Token);
    }

    public void Dispose()
    {
        work.Dispose();
        authority.Dispose();
    }
}

/// <summary>
/// Owns cancellation from load through final confirmation. The window observer also watches process exit.
/// Join the pipe observer before disposing the window or using the independent permit for normal exit.
/// </summary>
internal sealed class WorkshopCaptureLifetime : IAsyncDisposable
{
    // Leave room for recorder drain, observer teardown, authenticated quit and actual player exit.
    private static readonly TimeSpan ExitReserve = TimeSpan.FromSeconds(30);
    private readonly CancellationTokenSource stop;
    private readonly Func<bool> connected;
    private readonly DateTime cutoff;
    private readonly PeriodicTimer timer;
    private readonly Task observer;

    internal CancellationToken Token => stop.Token;

    /// <summary>Respect both UTC authorization and the remaining monotonic permit budget.</summary>
    internal WorkshopCaptureLifetime(CancellationToken permit, CancellationToken windowLost,
        Func<bool> connected, DateTime deadlineUtc, TimeSpan remaining)
    {
        this.connected = connected;
        cutoff = deadlineUtc - ExitReserve;
        TimeSpan budget = remaining - ExitReserve;
        if (budget <= TimeSpan.Zero || DateTime.UtcNow >= cutoff)
            throw new TimeoutException("Insufficient workshop permit time for capture and normal exit.");
        stop = CancellationTokenSource.CreateLinkedTokenSource(permit, windowLost);
        stop.CancelAfter(budget);
        timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        observer = ObserveAsync();
    }

    /// <summary>Sample synchronously at effect boundaries even between observer ticks.</summary>
    internal void Check()
    {
        if (!Token.IsCancellationRequested && (DateTime.UtcNow >= cutoff || !connected()))
            stop.Cancel();
        Token.ThrowIfCancellationRequested();
    }

    private async Task ObserveAsync()
    {
        try
        {
            while (await timer.WaitForNextTickAsync().ConfigureAwait(false)) Check();
        }
        catch (OperationCanceledException) when (Token.IsCancellationRequested) { }
        catch
        {
            stop.Cancel();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        timer.Dispose();
        try { await observer.ConfigureAwait(false); }
        finally { stop.Dispose(); }
    }
}
