namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Open an ordinary evidence file and bound its length on the handle used to read it.</summary>
internal static class RetailEvidenceInput
{
    internal static FileStream OpenInput(string path, int maximum, out int length)
    {
        SmokeWorkspace.CheckPath(path);
        if (new FileInfo(path).Length <= 0) throw new InvalidDataException("An external evidence file is empty.");
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            long measured = file.Length;
            if (measured <= 0 || measured > maximum) throw new InvalidDataException("An external evidence file is empty or exceeds its size limit.");
            length = checked((int)measured);
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static async Task<byte[]> ReadBytesAsync(string path, int maximum, CancellationToken token)
    {
        await using var file = OpenInput(path, maximum, out int length);
        byte[] bytes = new byte[length];
        await file.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        if (file.ReadByte() != -1) throw new InvalidDataException("An evidence file changed length while being read.");
        return bytes;
    }
}
