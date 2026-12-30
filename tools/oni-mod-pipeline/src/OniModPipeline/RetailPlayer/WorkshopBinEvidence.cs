using System.Drawing;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>
/// Validated temperature controls for one hold. The scene owns peer, session, step and
/// increasing render checks. Identical view facts alone cannot prove that a new render occurred.
/// </summary>
internal sealed class WorkshopBinEvidence
{
    private readonly bool edited;
    private readonly int cell;
    private readonly WorkshopSubjectEvidence? subject;
    private readonly string suffix;
    private readonly JsonElement camera;
    private readonly Rectangle client, panel;

    internal int World { get; }
    internal int BinId { get; }
    internal Rectangle Minimum { get; }
    internal Rectangle Maximum { get; }

    /// <summary>Bind the first range to the held colony world and the observed window client size.</summary>
    internal static WorkshopBinEvidence ReadFirst(JsonElement view, int world, int width, int height,
        WorkshopColdEvidence? room = null, WorkshopSubjectEvidence? subject = null)
    {
        var first = new WorkshopBinEvidence(view, world, width, height, false,
            subject?.Cell ?? room?.Cell ?? WorkshopColdEvidence.Anchor, subject);
        if (room != null && first.BinId != room.BinId) throw new InvalidDataException("Unexpected cold-room bin.");
        return first;
    }

    /// <summary>Revalidate the current range after capture against fresh view and window observations.</summary>
    internal void RequireSame(JsonElement view, int width, int height) =>
        RequireStable(new(view, World, width, height, edited, cell, subject));

    /// <summary>Accept only the second committed range at the original target, pose and crop locations.</summary>
    internal WorkshopBinEvidence ReadSecond(JsonElement view, int width, int height)
    {
        if (edited) throw new InvalidOperationException("No further Workshop bin edit is expected.");
        var next = new WorkshopBinEvidence(view, World, width, height, true, cell, subject);
        RequireStable(next);
        return next;
    }

    private void RequireStable(WorkshopBinEvidence next)
    {
        if (BinId != next.BinId || suffix != next.suffix || !JsonElement.DeepEquals(camera, next.camera) ||
            client != next.client || panel != next.panel || Minimum != next.Minimum || Maximum != next.Maximum)
            throw new InvalidDataException("The Workshop bin, units, camera or layout changed.");
    }

    private WorkshopBinEvidence(JsonElement view, int world, int width, int height, bool edited, int cell,
        WorkshopSubjectEvidence? subject)
    {
        // Each object has a fixed count and every distinct required member is read, excluding duplicates and extras.
        RequireObject(view, 21);
        this.edited = edited;
        this.cell = cell;
        this.subject = subject;
        World = Integer(view, "world");
        BinId = Integer(view, "binId");
        if (World != world || Integer(view, "cell") != cell || Text(view, "prefab") != (subject?.Prefab ?? "StorageLocker") ||
            (subject == null ? World != 0 || BinId < 0 : BinId != subject.TargetId))
            throw new InvalidDataException("Unexpected Workshop temperature target.");

        suffix = Text(view, "nativeUnitSuffix");
        int high = subject?.Prefab == "InsulationTile" ? (edited ? 20 : 25) : (edited ? 5 : 20);
        if (Text(view, "unit") != "celsius" || suffix is not ("\u00B0C" or "\u00BAC") ||
            Text(view, "lowUnit") != suffix || Text(view, "highUnit") != suffix ||
            Text(view, "lowLabel") != "At least" || Text(view, "highLabel") != "Below" ||
            Text(view, "lowText") != (edited ? "-50" : "-30") || Text(view, "highText") != high.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            Integer(view, "lowK") != (edited ? 223 : 243) || Integer(view, "highK") != high + 273 ||
            Member(view, "focused").ValueKind != JsonValueKind.False ||
            Member(view, "feedbackActive").ValueKind != JsonValueKind.False)
            throw new InvalidDataException("Unexpected Workshop temperature controls or committed range.");

        // Preserve the wire numbers beyond the lifetime of the pipe document without rounding pose changes away.
        camera = Member(view, "camera").Clone();
        RequireObject(camera, 4);
        Coordinate(camera, "x");
        Coordinate(camera, "y");
        Coordinate(camera, "z");
        if (Coordinate(camera, "zoom") <= 0) throw new InvalidDataException("Invalid Workshop zoom.");

        var viewport = Member(view, "viewport");
        RequireObject(viewport, 2);
        if (width <= 0 || height <= 0 || Integer(viewport, "width") != width || Integer(viewport, "height") != height)
            throw new InvalidDataException("Workshop viewport differs from the observed client.");
        client = new(0, 0, width, height);
        panel = ReadRectangle(view, "panelRect", client);
        Minimum = ReadRectangle(view, "lowRect", panel);
        Maximum = ReadRectangle(view, "highRect", panel);
        if (Minimum.IntersectsWith(Maximum)) throw new InvalidDataException("Overlapping Workshop fields.");
    }

    private static Rectangle ReadRectangle(JsonElement view, string name, Rectangle outer)
    {
        var item = Member(view, name);
        RequireObject(item, 4);
        int x = Integer(item, "x"), y = Integer(item, "y");
        int width = Integer(item, "width"), height = Integer(item, "height");
        // Outer edges are already client-bounded. Do not compute untrusted right/bottom edges in Int32.
        if (width <= 0 || height <= 0 || x < outer.X || y < outer.Y ||
            x > outer.Right - width || y > outer.Bottom - height)
            throw new InvalidDataException($"Clipped or empty Workshop {name}.");
        return new(x, y, width, height);
    }

    internal static void RequireObject(JsonElement value, int count)
    {
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() != count)
            throw new InvalidDataException("Unexpected Workshop view object.");
    }

    internal static JsonElement Member(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) ? value : throw new InvalidDataException($"Missing Workshop {name}.");

    internal static int Integer(JsonElement item, string name) =>
        Member(item, name) is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out int value)
            ? value : throw new InvalidDataException($"Invalid Workshop {name}.");

    internal static string Text(JsonElement item, string name) =>
        Member(item, name) is { ValueKind: JsonValueKind.String } text
            ? text.GetString()! : throw new InvalidDataException($"Invalid Workshop {name}.");

    private static float Coordinate(JsonElement item, string name) =>
        Member(item, name) is { ValueKind: JsonValueKind.Number } number && number.TryGetSingle(out float value) &&
            float.IsFinite(value) ? value : throw new InvalidDataException($"Invalid Workshop camera {name}.");
}
