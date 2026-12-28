using Microsoft.Win32.SafeHandles;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One local connection to the retail process, authenticated by Windows before the fixture is offered.</summary>
internal sealed class SmokePipe : IDisposable
{
    private const int MaximumFrameBytes = 64 * 1024;
    private readonly NamedPipeServerStream stream;

    internal SmokePipe(string pipeName)
    {
        stream = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
    }

    internal async Task<Process> AcceptPlayerAsync(string executable, int sessionId, DateTime armedUtc, CancellationToken token)
    {
        await stream.WaitForConnectionAsync(token).ConfigureAwait(false);
        if (!GetNamedPipeClientProcessId(stream.SafePipeHandle, out uint pid))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var process = Process.GetProcessById(checked((int)pid));
        try
        {
            if (process.SessionId != sessionId || process.StartTime.ToUniversalTime() < armedUtc ||
                !SmokeEvidence.SamePath(process.MainModule?.FileName, executable))
                throw new InvalidDataException("The connected process is not a new retail player in this Windows session.");
            return process;
        }
        catch { process.Dispose(); throw; }
    }

    /// <summary>Probe the connected asynchronous Windows pipe without consuming or competing for a reply.</summary>
    internal bool IsPeerConnected() => stream.IsConnected &&
        PeekNamedPipe(stream.SafePipeHandle, 0, 0, 0, 0, 0);

    internal async Task SendAsync(object message, CancellationToken token)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        if (body.Length > MaximumFrameBytes) throw new InvalidDataException("Oversized QA request.");
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(body, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    internal async Task<JsonElement> ReceiveAsync(string attempt, string nonce, string kind, CancellationToken token)
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaximumFrameBytes) throw new InvalidDataException("Invalid QA frame length.");
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var frame = json.RootElement;
        if (!SmokeEvidence.IsExpectedFrame(frame, attempt, nonce, kind))
            throw new InvalidDataException("Wrong version, attempt, nonce or phase in QA reply.");
        return frame.Clone();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekNamedPipe(SafePipeHandle pipe, nint buffer, uint size,
        nint bytesRead, nint available, nint remaining);

    public void Dispose() => stream.Dispose();
}
