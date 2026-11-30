#nullable enable
using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OniPlayerTests
{
    /// <summary>Exchanges bounded local protocol records off Unity's main thread.</summary>
    internal sealed class SmokeConnection : IDisposable
    {
        private const int MaximumFrameBytes = 64 * 1024;
        private readonly NamedPipeClientStream pipe;
        private readonly UTF8Encoding utf8 = new UTF8Encoding(false, true);

        private SmokeConnection(NamedPipeClientStream pipe) => this.pipe = pipe;

        internal static SmokeConnection? ConnectAuthorized(RunPermit permit)
        {
            // The host restricts its server ACL to the current user. The retail client independently
            // verifies that user's token and the expected process before exchanging any frames.
            var pipe = new NamedPipeClientStream(".", "OniPlayerTests.v1." + permit.Attempt,
                PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            try
            {
                pipe.Connect(0);
                if (WindowsPipePeer.Matches(pipe.SafePipeHandle, permit)) return new SmokeConnection(pipe);
                pipe.Dispose();
                return null;
            }
            catch { pipe.Dispose(); throw; }
        }

        internal bool IsAuthorizedServer(RunPermit permit) => WindowsPipePeer.Matches(pipe.SafePipeHandle, permit);

        private void Write(JObject outgoing)
        {
            byte[] bytes = utf8.GetBytes(outgoing.ToString(Formatting.None));
            if (bytes.Length > MaximumFrameBytes) throw new InvalidDataException("Oversized QA observation.");
            using var writer = new BinaryWriter(pipe, utf8, true);
            writer.Write(bytes.Length);
            writer.Write(bytes);
            writer.Flush();
        }

        internal Task SendAsync(JObject outgoing) => Task.Run(() => Write(outgoing));

        internal Task<JObject> ExchangeAsync(JObject? outgoing) => Task.Run(() =>
        {
            if (outgoing != null) Write(outgoing);
            using var reader = new BinaryReader(pipe, utf8, true);
            int length = reader.ReadInt32();
            if (length <= 0 || length > MaximumFrameBytes) throw new InvalidDataException("Invalid QA frame length.");
            byte[] body = reader.ReadBytes(length);
            if (body.Length != length) throw new EndOfStreamException();
            return JObject.Parse(utf8.GetString(body));
        });

        public void Dispose() => pipe.Dispose();
    }
}
