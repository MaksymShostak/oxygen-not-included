#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>One main-thread observation before any scene operation. There is no QA command dispatcher here.</summary>
    internal sealed class WorkshopMediaIdentity : MonoBehaviour
    {
        private SmokeConnection channel = null!;
        private RunPermit permit = null!;
        private IReadOnlyList<KMod.Mod> mods = null!;
        private Task<JObject> request = null!;
        private Task? sending;

        internal void Begin(SmokeConnection connection, IReadOnlyList<KMod.Mod> loaded, RunPermit authorization)
        {
            channel = connection;
            permit = authorization;
            mods = loaded;
            request = channel.ExchangeAsync(null);
        }

        private void Update()
        {
            try
            {
                if (System.DateTime.UtcNow >= permit.DeadlineUtc) { Stop(); return; }
                if (sending != null)
                {
                    if (!sending.IsCompleted) return;
                    sending.GetAwaiter().GetResult();
                    Stop();
                    return;
                }
                if (!request.IsCompleted) return;
                var frame = request.GetAwaiter().GetResult();
                if (!permit.MatchesMediaRequest(frame) || !channel.IsAuthorizedServer(permit)) { Stop(); return; }

                var reply = permit.MediaEnvelope("media-identity", 2);
                RetailSmoke.ObserveIdentity(reply, mods, permit, checkCloud: false);
                // Hashing game assemblies can outlive the permit. Recheck its registration before sending any observations.
                var current = RunPermit.Read(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                if (current == null || !current.MatchesMediaRequest(frame) || current.DeadlineUtc != permit.DeadlineUtc ||
                    current.HostId != permit.HostId || current.HostStartedMs != permit.HostStartedMs || current.MediaInventory != permit.MediaInventory ||
                    !channel.IsAuthorizedServer(permit)) { Stop(); return; }
                sending = channel.SendAsync(reply);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning("[ONI Player Tests] Media identity refused: " + ex.GetType().Name);
                Stop();
            }
        }

        private void Stop()
        {
            enabled = false;
            channel.Dispose();
            Destroy(gameObject);
        }

        private void OnDestroy() => channel?.Dispose();
    }
}
