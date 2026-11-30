#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using HarmonyLib;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Starts the QA companion only when the local runner is waiting at game startup.</summary>
    public sealed class PlayerTestMod : KMod.UserMod2
    {
        public override void OnAllModsLoaded(Harmony harmony, IReadOnlyList<KMod.Mod> loadedMods)
        {
            base.OnAllModsLoaded(harmony, loadedMods);
            if (Application.platform != RuntimePlatform.WindowsPlayer) return;

            NamedPipeClientStream? pipe = null;
            try
            {
                // An ordinary launch has no listening runner. It must create no game object or file.
                using var process = Process.GetCurrentProcess();
                pipe = new NamedPipeClientStream(".", "OniPlayerTests.v1." + process.SessionId,
                    PipeDirection.InOut, PipeOptions.Asynchronous);
                pipe.Connect(0);
            }
            catch (Exception ex) when (ex is TimeoutException || ex is IOException ||
                ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                pipe?.Dispose();
                return;
            }

            var observer = new GameObject("ONI Player Tests");
            UnityEngine.Object.DontDestroyOnLoad(observer);
            observer.AddComponent<RetailSmoke>().Begin(new SmokeConnection(pipe), loadedMods);
        }
    }
}
