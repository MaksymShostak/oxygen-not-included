using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One verified peer and one load. A malformed observation consumes the transition permanently.</summary>
internal sealed class WorkshopMediaScene(WorkshopMediaPermit permit)
{
    private enum Phase { Ready, Loading, Held, Quitting, Detached, Closed }
    private Phase phase;
    private readonly string session = Guid.NewGuid().ToString("N");
    private sealed record Colony(long Generation, int World, int Game, long TimeBits);
    private Colony? held;
    private int firstFrame;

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

    internal object Load()
    {
        Consume(Phase.Ready);
        phase = Phase.Loading;
        return Envelope("media-load", 3);
    }

    internal void AcceptHeld(JsonElement frame)
    {
        Consume(Phase.Loading);
        held = Observe(frame, false, out firstFrame);
        phase = Phase.Held;
    }

    internal object Quit()
    {
        Consume(Phase.Held);
        phase = Phase.Quitting;
        return Envelope("media-quit", 5);
    }

    internal void AcceptDetached(JsonElement frame)
    {
        Consume(Phase.Quitting);
        if (Observe(frame, true, out int end) != held || end <= firstFrame)
            throw new InvalidDataException("The paused media colony changed before detachment.");
        phase = Phase.Detached;
    }

    /// <summary>After actual peer exit, require exactly one native quit callback and no late refusal.</summary>
    internal void VerifyExit(int exitCode, string? outcomeSha256)
    {
        Consume(Phase.Detached);
        if (exitCode != 0 || outcomeSha256 != MediaFileStamp.Hash([1]))
            throw new InvalidDataException("The media peer did not exit cleanly with an intact hold.");
    }

    private Colony Observe(JsonElement frame, bool closing, out int number)
    {
        var expected = JsonSerializer.SerializeToElement(closing ? Envelope("media-detached", 6) : Envelope("media-held", 4));
        static bool Flag(JsonElement f, string name, JsonValueKind value) =>
            f.TryGetProperty(name, out var item) && item.ValueKind == value;
        static long Integer(JsonElement f, string name) =>
            f.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out long value)
                ? value : throw new InvalidDataException("Invalid media observation.");
        if (frame.ValueKind != JsonValueKind.Object || frame.EnumerateObject().Count() != expected.EnumerateObject().Count() + (closing ? 8 : 7) ||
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
