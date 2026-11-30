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
            RunPermit? permit;
            try
            {
                // An ordinary launch has no listening runner. It must create no game object or file.
                using var process = Process.GetCurrentProcess();
                permit = RunPermit.Read(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), process.SessionId);
                if (permit == null) return;
                pipe = new NamedPipeClientStream(".", "OniPlayerTests.v1." + permit.Attempt,
                    PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.Connect(0);
            }
            catch (Exception ex) when (ex is TimeoutException || ex is IOException ||
                ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException ||
                ex is InvalidOperationException || ex is Newtonsoft.Json.JsonException || ex is System.ComponentModel.Win32Exception ||
                ex is FormatException || ex is OverflowException || ex is InvalidCastException)
            {
                pipe?.Dispose();
                return;
            }

            var connection = new SmokeConnection(pipe);
            if (!connection.IsServerProcess(permit.HostId)) { connection.Dispose(); return; }
            var observer = new GameObject("ONI Player Tests");
            UnityEngine.Object.DontDestroyOnLoad(observer);
            observer.AddComponent<RetailSmoke>().Begin(connection, loadedMods, permit);
        }
    }
}
