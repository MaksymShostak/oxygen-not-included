using System.Diagnostics;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One verified peer and one load. A malformed observation consumes the transition permanently.</summary>
internal sealed class WorkshopMediaScene(WorkshopMediaPermit permit)
{
    private enum Phase { Ready, Loading, Held, Viewing, Quitting, Detached, Closed }
    private Phase phase;
    private readonly string session = Guid.NewGuid().ToString("N");
    private sealed record Colony(long Generation, int World, int Game, long TimeBits);
    private Colony? held;
    private int lastFrame, lastRender = -1, step = 5;
    private WorkshopBinEvidence? bin;
    private readonly List<Sample> samples = [];

    internal sealed record Sample(string Shot, int Step, int Frame, int Render, long ReceivedTicks, JsonElement View);
    internal sealed record Take(string Session, long Generation, int World, int Game, long TimeBits, Sample[] Views);

    // Cleanup can only send a new command when no request or reply is outstanding.
    internal bool CanQuit => phase == Phase.Held;

    private object Envelope(string kind, int step) => new
    {
        schemaVersion = 1, kind, step, mediaProtocol = permit.MediaProtocol, scenario = permit.Scenario,
        scene = permit.Scene, profileScope = permit.ProfileScope, playerMode = permit.PlayerMode,
        attemptId = permit.AttemptId, nonce = permit.Nonce, fixtureSha256 = permit.FixtureSha256, session
    };

    private void Consume(Phase required)
    {
        var current = phase;
        phase = Phase.Closed;
        if (current != required || DateTime.UtcNow >= permit.DeadlineUtc)
            throw new InvalidOperationException("The workshop scene authorization is spent or out of order.");
    }

    internal object Load(Action? beforeDispatch = null)
    {
        var command = Envelope("media-load", 3);
        beforeDispatch?.Invoke();
        Consume(Phase.Ready);
        phase = Phase.Loading;
        return command;
    }

    internal void AcceptHeld(JsonElement frame)
    {
        Consume(Phase.Loading);
        held = Observe(frame, false, out lastFrame);
        phase = Phase.Held;
    }

    internal object Prepare(Action? beforeDispatch = null) => RequestView(false, beforeDispatch);
    internal object Confirm(Action? beforeDispatch = null) => RequestView(true, beforeDispatch);

    private object RequestView(bool confirm, Action? beforeDispatch)
    {
        var command = JsonSerializer.SerializeToNode(Envelope(confirm ? "media-confirm" : "media-prepare", step))!;
        command["shot"] = step < 9 ? "before" : "after";
        beforeDispatch?.Invoke();
        Consume(Phase.Held);
        if (confirm ? step is not (7 or 11) : step is not (5 or 9))
            throw new InvalidOperationException("Unexpected workshop capture transition.");
        phase = Phase.Viewing;
        return command;
    }

    /// <summary>A fresh end-of-frame sample must preserve the paused colony and the window's client geometry.</summary>
    internal WorkshopBinEvidence AcceptView(JsonElement frame, int width, int height)
    {
        Consume(Phase.Viewing);
        string shot = step < 9 ? "before" : "after";
        if (Observe(frame, false, out int current) != held || current <= lastFrame ||
            SmokeEvidence.Text(frame, "shot") != shot || !frame.TryGetProperty("render", out var counter) ||
            counter.ValueKind != JsonValueKind.Number || !counter.TryGetInt32(out int render) || render <= lastRender ||
            !frame.TryGetProperty("view", out var view))
            throw new InvalidDataException("Stale or foreign workshop view.");
        if (step == 5) bin = WorkshopBinEvidence.ReadFirst(view, held!.World, width, height);
        else if (step == 9) bin = bin!.ReadSecond(view, width, height);
        else bin!.RequireSame(view, width, height);
        samples.Add(new(shot, step + 1, current, render, Stopwatch.GetTimestamp(), view.Clone()));
        lastFrame = current;
        lastRender = render;
        step += 2;
        phase = Phase.Held;
        return bin;
    }

    internal object Quit()
    {
        Consume(Phase.Held);
        phase = Phase.Quitting;
        return Envelope("media-quit", step);
    }

    internal void AcceptDetached(JsonElement frame)
    {
        Consume(Phase.Quitting);
        if (Observe(frame, true, out int end) != held || end <= lastFrame)
            throw new InvalidDataException("The paused media colony changed before detachment.");
        phase = Phase.Detached;
    }

    /// <summary>After actual peer exit, require exactly one native quit callback and no late refusal.</summary>
    internal Take? VerifyExit(int exitCode, string? outcomeSha256)
    {
        Consume(Phase.Detached);
        if (exitCode != 0 || outcomeSha256 != MediaFileStamp.Hash([1]))
            throw new InvalidDataException("The media peer did not exit cleanly with an intact hold.");
        // An early normal exit can settle a failed recording without producing a take.
        return step == 13 ? new(session, held!.Generation, held.World, held.Game, held.TimeBits, [.. samples]) : null;
    }

    private Colony Observe(JsonElement frame, bool closing, out int number)
    {
        bool viewing = !closing && held != null;
        var expected = JsonSerializer.SerializeToElement(closing ? Envelope("media-detached", step + 1) :
            viewing ? Envelope("media-view", step + 1) : Envelope("media-held", 4));
        static bool Flag(JsonElement f, string name, JsonValueKind value) =>
            f.TryGetProperty(name, out var item) && item.ValueKind == value;
        static long Integer(JsonElement f, string name) =>
            f.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out long value)
                ? value : throw new InvalidDataException("Invalid media observation.");
        if (frame.ValueKind != JsonValueKind.Object || frame.EnumerateObject().Count() != expected.EnumerateObject().Count() + (closing ? 8 : viewing ? 10 : 7) ||
            expected.EnumerateObject().Any(p => !frame.TryGetProperty(p.Name, out var actual) ||
                !JsonElement.DeepEquals(actual, p.Value) || actual.ValueKind == JsonValueKind.Number && !actual.TryGetInt32(out _)) ||
            !Flag(frame, "paused", JsonValueKind.True) || !Flag(frame, "modal", JsonValueKind.False) ||
            closing && !Flag(frame, "detached", JsonValueKind.True))
            throw new InvalidDataException("Unexpected media observation.");
        long generation = Integer(frame, "generation"), world = Integer(frame, "world"), game = Integer(frame, "game"),
            time = Integer(frame, "timeBits"), observed = Integer(frame, "frame");
        if (generation <= 0 || world is < 0 or > int.MaxValue || game is 0 or < int.MinValue or > int.MaxValue ||
            time < 0 || !double.IsFinite(BitConverter.Int64BitsToDouble(time)) || observed is < 0 or > int.MaxValue)
            throw new InvalidDataException("Invalid paused colony identity.");
        number = (int)observed;
        return new(generation, (int)world, (int)game, time);
    }
}
