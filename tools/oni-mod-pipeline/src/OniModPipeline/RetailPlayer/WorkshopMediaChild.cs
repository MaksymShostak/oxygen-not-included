using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using MaksymShostak.OniModPipeline.Processes;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One Windows encoder or probe. The caller owns the destination until settlement.</summary>
internal static class WorkshopMediaChild
{
    internal interface IPeer
    {
        string Identity { get; }
        int ExitCode { get; }
        // Single consumer. Return -1 at EOF, zero while idle, otherwise the available chunk.
        int ReadAvailable(bool error, byte[] buffer);
        bool WaitForExit(int milliseconds);
        void Kill();
    }

    /// <summary>Exit unknown. Preserve the spent attempt and verify identity and exit before recovery.</summary>
    internal sealed class UnresolvedException(string identity, Exception cause)
        : IOException($"Workshop child exit unconfirmed ({identity}). Reconcile before recovery.", cause)
    {
        internal string Identity => identity;
    }

    /// <summary>The motion and still drains may both lose custody before rehearsal cleanup begins.</summary>
    internal sealed class Custody
    {
        private readonly object gate = new();
        private Exception? pending;
        internal Exception Unresolved(string identity, Exception cause)
        {
            var failure = new UnresolvedException(identity, cause);
            lock (gate) pending = pending == null ? failure : new AggregateException(pending, failure);
            return failure;
        }

        private Exception Preserve(Exception failure)
        {
            lock (gate)
            {
                if (pending == null) return failure;
                if (pending == failure || pending is AggregateException previous && previous.InnerExceptions.Contains(failure))
                    return pending;
                if (failure is AggregateException group && group.InnerExceptions.Contains(pending))
                    return pending = failure;
                return pending = new AggregateException(pending, failure);
            }
        }

        /// <summary>Keep ordinary finally semantics until a child needs reconciliation.</summary>
        internal async Task<T> WithCleanupAsync<T>(Func<Task<T>> work, Func<ValueTask> cleanup)
        {
            try { return await work().ConfigureAwait(false); }
            catch (Exception failure)
            {
                var combined = Preserve(failure);
                if (combined != failure) throw combined;
                throw;
            }
            finally
            {
                try { await cleanup().ConfigureAwait(false); }
                catch (Exception failure)
                {
                    var combined = Preserve(failure);
                    if (combined != failure) throw combined;
                    throw;
                }
            }
        }
    }

    internal static ProcessStartInfo StartInfo(string program, string[] arguments, CancellationToken token)
    {
        // FFREPORT enables a file even if empty. Remove it for both encoder and readback.
        var request = new ProcessRequest(program, arguments, Path.GetDirectoryName(program)!,
            new Dictionary<string, string>());
        var start = ExternalProcessRunner.CreateStartInfo(request, token);
        start.Environment.Remove("FFREPORT");
        return start;
    }

    internal static async Task<string> RunAsync(string program, string[] arguments, Stream output,
        long outputLimit, int diagnosticLimit, RetailAttemptLease.MediaRecovery.CaptureCommands commands)
    {
        var lifetime = commands.Capture;
        var start = StartInfo(program, arguments, lifetime.Token);
        using var diagnostics = new MemoryStream();
        using var process = new Process { StartInfo = start };
        using var peer = new WindowsPeer(process);
        commands.StartRecorder(process.Start);
        await DrainAsync(peer, output, outputLimit, diagnostics, diagnosticLimit, lifetime.Token, commands.Custody);
        lifetime.Check();
        return System.Text.Encoding.UTF8.GetString(diagnostics.ToArray());
    }

    /// <summary>
    /// Alternate pipes, including after process exit. Never leave a read or output write running
    /// across a stop request. A stalled producer cannot hold the other pipe or cancellation hostage.
    /// </summary>
    internal static async Task DrainAsync(IPeer peer, Stream output, long outputLimit, Stream diagnostics,
        long diagnosticLimit, CancellationToken token, Custody custody, Action? observe = null)
    {
        try
        {
            byte[] buffer = new byte[16384];
            int image = 0, status = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (image >= 0)
                {
                    image = await PumpAsync(false, output, outputLimit);
                    if (image > 0) outputLimit -= image;
                }
                token.ThrowIfCancellationRequested();
                if (status >= 0)
                {
                    status = await PumpAsync(true, diagnostics, diagnosticLimit);
                    if (status > 0) diagnosticLimit -= status;
                }
                token.ThrowIfCancellationRequested();
                observe?.Invoke();
                if (image < 0 && status < 0 && peer.WaitForExit(0)) break;
                if (image <= 0 && status <= 0) await Task.Delay(2, token);
            }

            async ValueTask<int> PumpAsync(bool error, Stream target, long remaining)
            {
                int count = peer.ReadAvailable(error, buffer);
                if (count > remaining) throw new InvalidDataException("Excessive workshop recorder output.");
                if (count > 0) await target.WriteAsync(buffer.AsMemory(0, count), token);
                return count;
            }
        }
        catch (Exception failure)
        {
            Exception cause = failure;
            try { peer.Kill(); }
            catch (Exception stop) { cause = new AggregateException(failure, stop); }

            // Separate from the expired work token. Leave most of the permit reserve for normal player exit.
            bool exited;
            try { exited = peer.WaitForExit(2000); }
            catch (Exception wait) { throw custody.Unresolved(peer.Identity, new AggregateException(cause, wait)); }
            if (!exited) throw custody.Unresolved(peer.Identity, cause);
            throw;
        }
        token.ThrowIfCancellationRequested();
        if (peer.ExitCode != 0) throw new InvalidDataException("Workshop recorder or probe failed.");
    }

    internal sealed class WindowsPeer(Process process) : IPeer, IDisposable
    {
        private StreamReader? stdout, stderr;
        public int ExitCode => process.ExitCode;
        public bool WaitForExit(int milliseconds) => process.WaitForExit(milliseconds);
        // Process.Start retains the original Windows handle. Never enumerate or reacquire by PID.
        public void Kill() => process.Kill();

        public string Identity
        {
            get
            {
                string identity = $"{process.StartInfo.FileName} PID {process.Id}";
                try { return $"{identity} created {process.StartTime.ToUniversalTime():O}"; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    return identity + " (creation time unavailable)";
                }
            }
        }

        public int ReadAvailable(bool error, byte[] buffer)
        {
            Stream pipe = (error ? stderr ??= process.StandardError : stdout ??= process.StandardOutput).BaseStream;
            SafeHandle handle = pipe switch
            {
                FileStream file => file.SafeFileHandle,
                PipeStream stream => stream.SafePipeHandle,
                _ => throw new IOException("Unsupported workshop process pipe.")
            };
            // These are exclusive anonymous byte pipes. No competing or outstanding I/O on either
            // handle, so the peek cannot queue behind a blocked read or lose bytes to another reader.
            if (!PeekNamedPipe(handle, 0, 0, 0, out uint available, 0))
            {
                int code = Marshal.GetLastPInvokeError();
                if (code == 109) return -1; // ERROR_BROKEN_PIPE
                throw new Win32Exception(code);
            }
            if (available == 0) return 0;
            // A byte pipe returns the available prefix. Use the full buffer to avoid file read-ahead.
            int read = pipe.Read(buffer, 0, buffer.Length);
            return read == 0 ? -1 : read;
        }

        public void Dispose()
        {
            stdout?.Dispose();
            stderr?.Dispose();
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PeekNamedPipe(SafeHandle pipe, nint buffer, uint size,
            nint read, out uint available, nint remaining);
    }
}
