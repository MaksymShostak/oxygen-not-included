using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>
/// Private display inventory for one leased media attempt. The caller owns the lease,
/// the actual player-exit check and durable binding of the digest to its recovery record.
/// A matching launch size proves neither ownership nor safe conditional replacement.
/// Keep the original backup and recovery obligation on every conflict.
/// </summary>
internal sealed class WorkshopMediaDisplay(Action requireClosed, Func<WorkshopMediaDisplay.Value[]?> read,
    Action<WorkshopMediaDisplay.Value, WorkshopMediaDisplay.Value>? replace = null)
{
    private const string SubKey = @"Software\Klei\Oxygen Not Included";
    internal const string Location = @"HKCU\" + SubKey;
    private const string Numerator = "Screenmanager Native RefreshRate Numerator_h4243137005";
    private const string Denominator = "Screenmanager Native RefreshRate Denominator_h3121420550";
    private const string InvalidBackup = "Unity display backup invalid. Preserve the private attempt record and recover its original inventory.";

    /// <summary>Native registry type and exact bytes, without string expansion or numeric conversion.</summary>
    internal sealed record Value(string Name, uint Kind, byte[] Data)
    {
        public override string ToString() => "Unity display preference";
    }

    private sealed record Inventory(int Version, string AttemptId, string Key, Value[]? Values);

    /// <summary>Use only the fixed ONI key in the current account. A null sample denotes a missing key.</summary>
    [SupportedOSPlatform("windows")]
    internal static WorkshopMediaDisplay Current(Action requireClosed) => new(requireClosed, ReadWindows, ReplaceWindows);

    /// <summary>Capture before staging only. Persist bytes privately and bind Sha256 independently before mutation.</summary>
    internal (byte[] Bytes, string Sha256) Capture(string attemptId)
    {
        byte[] bytes = Observe(attemptId);
        return (bytes, MediaFileStamp.Hash(bytes));
    }

    private static Inventory VerifyBackup(string attemptId, byte[] bytes, string expectedSha256)
    {
        if (MediaFileStamp.Hash(bytes) != expectedSha256)
            throw new InvalidDataException(InvalidBackup);
        Inventory? saved;
        try { saved = JsonSerializer.Deserialize<Inventory>(bytes); }
        catch (JsonException) { throw new InvalidDataException(InvalidBackup); }
        if (saved is not { Version: 1, Key: Location } || saved.AttemptId != attemptId)
            throw new InvalidDataException(InvalidBackup);

        return saved;
    }

    /// <summary>Only after verified owned exit of the opted-in 1080p rehearsal.</summary>
    internal void RestoreWindowed1080p(string attemptId, byte[] bytes, string expectedSha256,
        string? refreshIntermediate = null, Action<string?>? checkpoint = null)
    {
        var saved = VerifyBackup(attemptId, bytes, expectedSha256);
        byte[] current = Observe(attemptId);
        if (current.AsSpan().SequenceEqual(bytes))
        {
            if (refreshIntermediate != null) checkpoint?.Invoke(null);
            return;
        }
        var live = JsonSerializer.Deserialize<Inventory>(current)!;
        if (saved.Values == null || live.Values == null || live.Values.Length != saved.Values.Length)
            throw Conflict("inventory changed");

        List<int> changes = [];
        bool fractionalNumerator = false, fractionalDenominator = false;
        for (int i = 0; i < live.Values.Length; i++)
        {
            var original = saved.Values[i];
            var value = live.Values[i];
            if (original == null || original.Name != value.Name || original.Data == null || original.Kind != value.Kind)
                throw Conflict("inventory changed");
            if (original.Data.AsSpan().SequenceEqual(value.Data)) continue;
            if (original.Kind != 4 || original.Data.Length != 4 || value.Data.Length != 4)
                throw Conflict("value data changed");
            int prior = BinaryPrimitives.ReadInt32LittleEndian(original.Data);
            int currentValue = BinaryPrimitives.ReadInt32LittleEndian(value.Data);
            if ((original.Name, prior, currentValue) is (Numerator, 60, 532717282)) fractionalNumerator = true;
            else if ((original.Name, prior, currentValue) is (Denominator, 1, 8888000)) fractionalDenominator = true;
            else if (!Approved(original.Name, prior, currentValue)) throw Conflict("value data changed");
            changes.Add(i);
        }
        if (fractionalNumerator != fractionalDenominator &&
            (!fractionalNumerator || MediaFileStamp.Hash(current) != refreshIntermediate))
            throw Conflict("incomplete refresh pair");

        if (replace == null || (fractionalNumerator && checkpoint == null) ||
            !JsonSerializer.SerializeToUtf8Bytes(saved).AsSpan().SequenceEqual(bytes))
            throw Conflict("restore unavailable");
        if (!fractionalNumerator && refreshIntermediate != null) checkpoint?.Invoke(null);
        foreach (int i in changes)
        {
            if (live.Values[i].Name == Denominator)
            {
                // The exact post-denominator inventory includes this attempt and all other observed values.
                var partial = live.Values.ToArray();
                partial[i] = saved.Values[i];
                string digest = MediaFileStamp.Hash(JsonSerializer.SerializeToUtf8Bytes(live with { Values = partial }));
                if (refreshIntermediate != null && digest != refreshIntermediate) throw Conflict("inventory changed");
                checkpoint!(digest);
            }
            if (!Observe(attemptId).AsSpan().SequenceEqual(current)) throw Conflict("inventory changed");
            replace(live.Values[i], saved.Values[i]);
            live.Values[i] = saved.Values[i];
            current = JsonSerializer.SerializeToUtf8Bytes(live);
            if (!Observe(attemptId).AsSpan().SequenceEqual(current)) throw Conflict("restore mismatch");
            if (fractionalNumerator && live.Values[i].Name == Numerator) checkpoint!(null);
        }
        RequireBaseline(attemptId, bytes, expectedSha256);
    }

    private static bool Approved(string name, int prior, int current) =>
        (name, prior, current) is
            ("Screenmanager Resolution Width_h182942802" or "Screenmanager Resolution Window Width_h2524650974", 3840, 1920) or
            ("Screenmanager Resolution Height_h2627697771" or "Screenmanager Resolution Window Height_h1684712807", 2160, 1080) or
            (Numerator, 60, 32) or
            ("Screenmanager Resolution Use Native_h1405027254", 0, 1);

    /// <summary>
    /// Compare the persisted copy to the anchored digest and live state before staging,
    /// after actual exit or on restart. Never adopt a new observation as a replacement baseline.
    /// </summary>
    internal void RequireBaseline(string attemptId, byte[] bytes, string expectedSha256)
    {
        var saved = VerifyBackup(attemptId, bytes, expectedSha256);
        byte[] current = Observe(attemptId);
        if (current.AsSpan().SequenceEqual(bytes)) return;

        var live = JsonSerializer.Deserialize<Inventory>(current)!.Values;
        if (saved.Values == null || live == null) throw Conflict("key presence changed");
        var byName = live.ToDictionary(v => v.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var original in saved.Values)
        {
            if (original?.Name == null || original.Data == null) throw new InvalidDataException(InvalidBackup);
            if (!byName.TryGetValue(original.Name, out var value)) throw Conflict("missing value");
            if (value.Name != original.Name) throw Conflict("value name changed");
            if (value.Kind != original.Kind) throw Conflict("value type changed");
            if (!value.Data.AsSpan().SequenceEqual(original.Data)) throw Conflict("value data changed");
        }
        throw live.Length > saved.Values.Length ? Conflict("unexpected value") : new InvalidDataException(InvalidBackup);
    }

    private static InvalidDataException Conflict(string reason) =>
        new($"Unity display preferences ({reason}). Keep recovery pending. Reconcile against the original private backup and verify again.");

    private byte[] Observe(string attemptId)
    {
        if (!Guid.TryParseExact(attemptId, "N", out var guid) || guid.ToString("N") != attemptId)
            throw new InvalidDataException(InvalidBackup);
        requireClosed();
        byte[] first = Sample(attemptId);
        byte[] second = Sample(attemptId);
        requireClosed();
        if (!first.AsSpan().SequenceEqual(second)) throw Conflict("unstable inventory");
        return first;
    }

    private byte[] Sample(string attemptId)
    {
        try
        {
            var values = read()?.Where(v => InScope(v.Name)).OrderBy(v => v.Name, StringComparer.Ordinal).ToArray();
            if (values != null && values.Select(v => v.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
                throw Conflict("ambiguous inventory");
            // JSON replacement characters would collapse distinct malformed UTF-16 names.
            if (values != null)
            {
                var strict = new System.Text.UTF8Encoding(false, true);
                foreach (var value in values) _ = strict.GetByteCount(value.Name);
            }
            return JsonSerializer.SerializeToUtf8Bytes(new Inventory(1, attemptId, Location, values));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or ObjectDisposedException)
        {
            throw Conflict("read failed");
        }
    }

    private static bool InScope(string name) =>
        name.StartsWith("Screenmanager", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("UnitySelectMonitor", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("UnityGraphicsQuality", StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    private static void ReplaceWindows(Value expected, Value original)
    {
        using var key = Registry.CurrentUser.OpenSubKey(SubKey, writable: true) ?? throw Conflict("missing key");
        var value = ReadValue(key.Handle, expected.Name);
        if (value.Kind != expected.Kind || !value.Data.AsSpan().SequenceEqual(expected.Data))
            throw Conflict("value changed");
        key.SetValue(expected.Name, BinaryPrimitives.ReadInt32LittleEndian(original.Data),
            RegistryValueKind.DWord);
    }

    [SupportedOSPlatform("windows")]
    private static Value[]? ReadWindows()
    {
        // OpenSubKey can return null on errors other than absence. Only ERROR_FILE_NOT_FOUND proves absence here.
        const int queryValue = 1;
        nint currentUser = unchecked((int)0x80000001); // HKEY_CURRENT_USER, sign-extended as in winreg.h.
        int status = RegOpenKeyExW(currentUser, SubKey, 0, queryValue, out var handle);
        using (handle)
        {
            if (status == 2) return null;
            if (status != 0) throw new IOException();
            using var key = RegistryKey.FromHandle(handle);
            return key.GetValueNames().Where(InScope).Select(name => ReadValue(handle, name)).ToArray();
        }
    }

    [SupportedOSPlatform("windows")]
    private static Value ReadValue(SafeRegistryHandle key, string name)
    {
        uint count = 0;
        if (RegQueryValueExW(key, name, IntPtr.Zero, out uint kind, null, ref count) != 0 || count > Array.MaxLength)
            throw new IOException();
        var data = new byte[count];
        if (RegQueryValueExW(key, name, IntPtr.Zero, out uint actualKind, data, ref count) != 0 ||
            count != data.Length || kind != actualKind)
            throw new IOException();
        return new Value(name, kind, data);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(nint key, string name, int options, int access, out SafeRegistryHandle result);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, IntPtr reserved, out uint kind,
        [Out] byte[]? data, ref uint size);
}
