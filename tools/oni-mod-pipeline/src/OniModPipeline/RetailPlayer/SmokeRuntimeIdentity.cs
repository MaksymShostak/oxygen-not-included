using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Reconciles native loader observations with the independent host paths, assemblies and profile.</summary>
internal sealed record SmokeRuntimeIdentity(string GameHash, string KleiRoot, string PersistentData,
    string LogPath, bool Isolated, string ProductDirectory, string ProductHash,
    string CompanionDirectory, string CompanionHash, string PlayerMode = "windowed", bool SaveRoundTrip = false)
{
    internal bool RequiresPrivateHistory => NeedsPrivateHistory(Isolated, SaveRoundTrip);

    internal static bool NeedsPrivateHistory(bool isolated, bool saveRoundTrip) => !isolated || saveRoundTrip;

    internal void Verify(JsonElement frame, int pid)
    {
        if (RequiresPrivateHistory && (!frame.TryGetProperty("privateHistoryProtocol", out var protocol) ||
            protocol.ValueKind != JsonValueKind.Number || !protocol.TryGetInt32(out int version) || version != 1))
            throw new InvalidDataException("This companion cannot protect shared colony history before loading the fixture.");
        if (frame.GetProperty("processId").GetInt32() != pid ||
            frame.GetProperty("gameBuild").GetInt32() < 764025 || SmokeEvidence.Text(frame, "gameSha256") != GameHash ||
            !SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "kleiRoot"), KleiRoot) ||
            !SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "modsRoot"), Path.Combine(KleiRoot, "mods")) ||
            !SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "persistentData"), PersistentData) ||
            !SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "logPath"), LogPath))
            throw new InvalidDataException("The observed player, game build, profile roots or log destination differ from the request.");
        if ((PlayerMode != "windowed" && !BatchQualification.HasSwitchObservations(frame)) ||
            !BatchQualification.MatchesGraphics(PlayerMode, frame.GetProperty("batch").GetBoolean(), SmokeEvidence.Text(frame, "graphicsDevice"), SmokeEvidence.Text(frame, "displayMode"),
            frame.TryGetProperty("batchSwitch", out var batchFlag) && batchFlag.ValueKind == JsonValueKind.True,
            frame.TryGetProperty("noGraphicsSwitch", out var graphicsFlag) && graphicsFlag.ValueKind == JsonValueKind.True))
            throw new InvalidDataException(PlayerMode == "windowed" ? "ONI did not report Windowed display mode. Open Options > Graphics, clear Fullscreen and select Apply before retrying."
                : "The running player did not report the requested batch or graphics mode.");
        VerifyLoadout(frame, Isolated);
        var modules = frame.GetProperty("modules").EnumerateArray().ToArray();
        if (modules.Length != 2 ||
            !HasModule(modules, SmokeWorkspace.ProductId, ProductDirectory, "DeliveryTemperatureLimit", ProductHash) ||
            !HasModule(modules, SmokeWorkspace.CompanionId, CompanionDirectory, "OniPlayerTests", CompanionHash))
            throw new InvalidDataException("The loaded module paths, hashes or module identities differ from the verified copies.");
    }

    internal static void VerifyLoadout(JsonElement frame, bool isolated)
    {
        if (isolated && frame.GetProperty("steamCloudEnabled").ValueKind != JsonValueKind.False)
            throw new InvalidDataException("The licensed player's disabled Steam Cloud state could not be confirmed.");
        if (!frame.TryGetProperty("activeDlc", out var dlc) || dlc.ValueKind != JsonValueKind.Array ||
            dlc.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
            throw new InvalidDataException("The retail DLC selection is unavailable.");
        var active = frame.GetProperty("activeMods").EnumerateArray().Select(m => m.GetString() ?? "").ToArray();
        if (active.Count(id => id == SmokeWorkspace.ProductId) != 1 || active.Count(id => id == SmokeWorkspace.CompanionId) != 1 ||
            active.Any(id => id.Contains("FastTrack", StringComparison.OrdinalIgnoreCase) ||
                (id != SmokeWorkspace.ProductId && id.Contains("DeliveryTemperatureLimit", StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("The active mods do not match the standalone product and QA companion.");
    }

    private static bool HasModule(JsonElement[] modules, string id, string directory, string name, string sha)
    {
        var path = Path.Combine(directory, name + ".dll");
        SmokeWorkspace.CheckPath(path);
        using var file = File.OpenRead(path);
        using var pe = new PEReader(file);
        var metadata = pe.GetMetadataReader();
        var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D");
        return modules.Any(m => SmokeEvidence.Text(m, "id") == id && SmokeEvidence.Text(m, "name") == name &&
            SmokeEvidence.SamePath(SmokeEvidence.Text(m, "path"), path) && SmokeEvidence.Text(m, "sha256") == sha &&
            SmokeEvidence.Text(m, "moduleId") == mvid);
    }
}
