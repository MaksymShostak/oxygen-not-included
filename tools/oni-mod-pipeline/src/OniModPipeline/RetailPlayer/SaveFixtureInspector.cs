using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO.Compression;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Producer-side storage facts for admission. This reader skips simulation data and never instantiates a game object.</summary>
internal static class SaveFixtureInspector
{
    internal sealed record StoredTarget(string Prefab, float X, float Y, int? SavedId, int? LowK, int? HighK, bool HasStoredLimit);
    internal sealed record Inventory(int Build, int Major, int Minor, long Bytes, string Sha256, string ColonyIdentitySha256, string[] Dlc,
        int PrefabGroups, List<StoredTarget> Targets, string PersistenceFixture);
    private sealed record SaveHeader(int Build, int Major, int Minor, int Compression, Guid Colony, string[] Dlc);
    private sealed record Member(string Name, byte Type);
    private const int MaxBytes = 256 * 1024 * 1024;
    private const string Limit = "DeliveryTemperatureLimit.TemperatureLimit";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static void ValidateByteLength(long length)
    {
        if (length is < 16 or > MaxBytes)
            throw new InvalidDataException("Fixture is outside the 256 MiB input budget.");
    }

    /// <summary>Verify file identity and read native producer metadata without expanding the save body.</summary>
    internal static (int Build, long Bytes) ReadProducer(string path, string expectedHash)
    {
        using var stream = OpenVerifiedFixture(path, expectedHash, out _);
        using var reader = new BinaryReader(stream, Utf8, true);
        return (ReadHeader(reader).Build, stream.Length);
    }

    private static FileStream OpenVerifiedFixture(string path, string expectedHash, out string sha)
    {
        if (!string.Equals(Path.GetExtension(path), ".sav", StringComparison.OrdinalIgnoreCase) || expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Select an explicit .sav file and its 64-digit SHA-256.");
        SmokeWorkspace.CheckPath(path);
        var stream = new FileStream(Path.GetFullPath(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            ValidateByteLength(stream.Length);
            sha = Convert.ToHexStringLower(SHA256.HashData(stream));
            if (!string.Equals(sha, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Fixture SHA-256 mismatch. Expected {expectedHash}, observed {sha}.");
            stream.Position = 0;
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    private static SaveHeader ReadHeader(BinaryReader reader)
    {
        int build = reader.ReadInt32(), headerBytes = Count(reader, 65536), headerVersion = reader.ReadInt32(), compression = reader.ReadInt32();
        if (build <= 0 || headerVersion != 1 || compression is not (0 or 1)) throw new InvalidDataException("Unsupported native save header.");
        using var header = JsonDocument.Parse(Exactly(reader, headerBytes, reader.BaseStream.Length));
        var h = header.RootElement;
        int major = h.GetProperty("saveMajorVersion").GetInt32(), minor = h.GetProperty("saveMinorVersion").GetInt32();
        if (major != 7 || minor is not (36 or 38 or 39)) throw new InvalidDataException("The read-only prefab inventory supports save formats 7.36, 7.38 and 7.39.");
        if (!Guid.TryParse(h.GetProperty("colonyGuid").GetString(), out var colony) || colony == Guid.Empty) throw new InvalidDataException("Missing colony identity.");
        var dlc = h.GetProperty("dlcIds").EnumerateArray().Select(i => i.GetString() ?? throw new InvalidDataException("Invalid DLC ID.")).ToArray();
        return new(build, major, minor, compression, colony, dlc);
    }

    internal static Inventory Read(string path, string expectedHash, CancellationToken token)
    {
        using var stream = OpenVerifiedFixture(path, expectedHash, out string sha);
        using var reader = new BinaryReader(stream, Utf8, true);
        var (build, major, minor, compression, colony, dlc) = ReadHeader(reader);
        var schemas = ReadSchemas(reader, token);

        using var payload = new MemoryStream();
        using var compressed = compression == 1 ? new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true) : null;
        Stream source = compressed ?? (Stream)stream;
        byte[] buffer = new byte[65536];
        int n;
        while ((n = source.Read(buffer)) != 0)
        {
            token.ThrowIfCancellationRequested();
            if (payload.Length + n > MaxBytes) throw new InvalidDataException("Expanded save exceeds 256 MiB.");
            payload.Write(buffer, 0, n);
        }
        // SaveManager.Load reads the four ASCII KSAV bytes and the two exact version integers at the prefab directory.
        Span<byte> marker = stackalloc byte[12];
        "KSAV"u8.CopyTo(marker); BinaryPrimitives.WriteInt32LittleEndian(marker[4..], major); BinaryPrimitives.WriteInt32LittleEndian(marker[8..], minor);
        var bytes = payload.GetBuffer().AsSpan(0, (int)payload.Length);
        int offset = bytes.IndexOf(marker);
        if (offset < 0 || bytes[(offset + 1)..].IndexOf(marker) >= 0) throw new InvalidDataException("Missing or ambiguous versioned prefab directory.");
        payload.Position = offset + marker.Length;
        using var body = new BinaryReader(payload, Utf8, true);
        int groups = Count(body, 16384);
        var names = new HashSet<string>(StringComparer.Ordinal); var targets = new List<StoredTarget>();
        for (int i = 0; i < groups; i++)
        {
            token.ThrowIfCancellationRequested();
            string prefab = String(body, payload.Length); int count = Count(body, 1_000_000), size = Count(body, MaxBytes);
            long end = payload.Position + size;
            if (count == 0 || end > payload.Length || !names.Add(prefab)) throw new InvalidDataException("Invalid native prefab group.");
            if (prefab is "StorageLocker" or "StorageLockerSmart" or "StorageTile")
            {
                if (targets.Count + count > 4096) throw new InvalidDataException("Storage target inventory exceeds 4,096 objects.");
                for (int j = 0; j < count; j++) targets.Add(ReadTarget(body, end, prefab, schemas));
                if (payload.Position != end) throw new InvalidDataException("Storage prefab length disagrees with its component records.");
            }
            else payload.Position = end;
        }
        var known = targets.Where(t => t.SavedId >= 0 && HasStoredBounds(t)).ToArray();
        if (known.GroupBy(t => t.SavedId).Any(g => g.Count() > 1)) throw new InvalidDataException("Duplicate saved building identity.");
        bool usable = known.Any(bin => bin.Prefab == "StorageLocker" &&
            known.Any(tile => tile.Prefab == "StorageTile" && HaveDistinctBounds(bin, tile)));
        return new(build, major, minor, stream.Length, sha, Convert.ToHexStringLower(SHA256.HashData(colony.ToByteArray())), dlc,
            groups, targets, usable ? "distinct-producer-bounds-present" :
                known.Any(t => t.Prefab == "StorageLocker" && t.HighK > 0) && targets.Any(t => t.Prefab == "StorageTile" && t.SavedId >= 0 && !t.HasStoredLimit)
                    ? "saved-bin-and-unconfigured-tile" : "unavailable");
    }

    internal static bool HasStoredBounds(StoredTarget target) =>
        target.HasStoredLimit && target.LowK is >= 0 and <= 10000 && target.HighK is >= 0 and <= 10000;

    // The player looks up the selected prefab and ID even if one of the matching buildings has no limit.
    internal static StoredTarget? FindUniqueTarget(Inventory save, string prefab, int id) =>
        save.Targets.Where(target => target.Prefab == prefab && target.SavedId == id).Take(2).ToArray() is [var target]
            ? target : null;

    // A stored maximum of zero disables the limit regardless of the stored minimum.
    internal static bool HaveDistinctBounds(StoredTarget first, StoredTarget second) =>
        first.HighK != second.HighK || (first.HighK != 0 && first.LowK != second.LowK);

    private static Dictionary<string, List<Member>> ReadSchemas(BinaryReader r, CancellationToken token)
    {
        var selected = new Dictionary<string, List<Member>>(StringComparer.Ordinal);
        int types = Count(r, 16384);
        for (int i = 0; i < types; i++)
        {
            token.ThrowIfCancellationRequested();
            string name = String(r, r.BaseStream.Length);
            int members = Count(r, 4096) + Count(r, 4096);
            List<Member>? retained = name is Limit or "KPrefabID" ? [] : null;
            for (int j = 0; j < members; j++)
            {
                string field = String(r, r.BaseStream.Length); byte info = SkipType(r, 0); retained?.Add(new(field, info));
            }
            if (retained != null && !selected.TryAdd(name, retained)) throw new InvalidDataException("Duplicate storage serialization schema.");
        }
        return selected;
    }

    // KSerialization's descriptor records a named user/enum type, an array child, or counted generic arguments.
    private static byte SkipType(BinaryReader r, int depth)
    {
        if (depth > 24) throw new InvalidDataException("Excessive serialization type depth.");
        byte info = r.ReadByte(); int type = info & 63;
        if ((info & 128) != 0)
        {
            if (type == 0) String(r, r.BaseStream.Length);
            else if (type is < 18 or > 22) throw new InvalidDataException("Unknown generic type descriptor.");
            int args = r.ReadByte();
            if (args is 0 or > 32) throw new InvalidDataException("Invalid generic argument count.");
            for (int i = 0; i < args; i++) SkipType(r, depth + 1);
        }
        else if (type is 0 or 13) String(r, r.BaseStream.Length);
        else if (type == 17) SkipType(r, depth + 1);
        else if (type is > 23 or >= 18 and <= 22) throw new InvalidDataException("Unknown scalar type descriptor.");
        return info;
    }

    private static StoredTarget ReadTarget(BinaryReader r, long end, string prefab, Dictionary<string, List<Member>> schemas)
    {
        // SaveLoadRoot writes position, quaternion, scale, one layer byte, then length-delimited native components.
        if (r.BaseStream.Position + 45 > end) throw new InvalidDataException("Incomplete stored building header.");
        float x = r.ReadSingle(), y = r.ReadSingle();
        if (!float.IsFinite(x) || !float.IsFinite(y)) throw new InvalidDataException("Invalid building position.");
        r.BaseStream.Position += 33;
        int count = Count(r, 4096); int? id = null, low = null, high = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string name = String(r, end); int size = Count(r, MaxBytes); long next = r.BaseStream.Position + size;
            if (next > end || ((name is Limit or "KPrefabID") && !seen.Add(name))) throw new InvalidDataException("Invalid component extent or duplicate storage identity.");
            if (schemas.TryGetValue(name, out var fields))
            {
                if (name == "KPrefabID" && size >= 4 && fields.Count > 0 && fields[0] == new Member("InstanceID", 6)) id = r.ReadInt32();
                if (name == Limit && size == 8 && fields.Count == 2 && fields.All(f => f.Type == 6) &&
                    fields.Select(f => f.Name).Order().SequenceEqual(new[] { "highLimit", "lowLimit" }))
                    foreach (var f in fields) { int value = r.ReadInt32(); if (f.Name == "lowLimit") low = value; else high = value; }
            }
            r.BaseStream.Position = next;
        }
        return new(prefab, x, y, id, low, high, seen.Contains(Limit));
    }

    private static int Count(BinaryReader r, int max)
    {
        int value = r.ReadInt32();
        return value >= 0 && value <= max ? value : throw new InvalidDataException("Out-of-range native count or length.");
    }

    private static byte[] Exactly(BinaryReader r, int n, long end)
    {
        if (r.BaseStream.Position + n > end) throw new EndOfStreamException();
        var data = r.ReadBytes(n);
        return data.Length == n ? data : throw new EndOfStreamException();
    }

    private static string String(BinaryReader r, long end)
    {
        if (r.BaseStream.Position + 4 > end) throw new EndOfStreamException();
        var s = Utf8.GetString(Exactly(r, Count(r, 65536), end));
        if (s.Length == 0 || s.Contains('\0')) throw new InvalidDataException("Invalid native type, member or prefab name.");
        return s;
    }
}
