#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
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

            SmokeConnection? connection;
            RunPermit? permit = null;
            try
            {
                // An ordinary launch has no listening runner. It must create no game object or file.
                permit = RunPermit.Read(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                if (permit == null) return;
                connection = SmokeConnection.ConnectAuthorized(permit);
                if (connection == null)
                {
                    UnityEngine.Debug.LogWarning("[ONI Player Tests] pipe peer did not match the authorized runner");
                    return;
                }
            }
            catch (Exception ex) when (ex is TimeoutException || ex is IOException || ex is InvalidDataException ||
                ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException ||
                ex is InvalidOperationException || ex is Newtonsoft.Json.JsonException || ex is System.ComponentModel.Win32Exception ||
                ex is FormatException || ex is OverflowException || ex is InvalidCastException || ex is NotImplementedException)
            {
                if (permit != null)
                    UnityEngine.Debug.LogWarning("[ONI Player Tests] authorized pipe connection failed: " + ex.GetType().Name);
                return;
            }

            var observer = new GameObject("ONI Player Tests");
            UnityEngine.Object.DontDestroyOnLoad(observer);
            if (permit.Scenario == "workshop-media")
                observer.AddComponent<WorkshopMediaRehearsal>().Begin(connection, loadedMods, permit);
            else if (permit.Scenario == "moono-pickups")
                observer.AddComponent<MoonoPickupTrial>().Begin(connection, loadedMods, permit);
            else
                observer.AddComponent<RetailSmoke>().Begin(connection, loadedMods, permit);
        }
    }
}
