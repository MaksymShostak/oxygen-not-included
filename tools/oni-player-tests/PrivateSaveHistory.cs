#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;

namespace OniPlayerTests
{
    /// <summary>Route only the retirement-summary collateral of a synchronous private native save into a new attempt-owned root.</summary>
    internal sealed class PrivateSaveHistory : IDisposable
    {
        private static readonly MethodInfo Summary = AccessTools.DeclaredMethod(typeof(RetireColonyUtility), "SaveColonySummaryData", Type.EmptyTypes);
        private static readonly MethodInfo Root = AccessTools.DeclaredMethod(typeof(Util), "RootFolder", Type.EmptyTypes);
        private static PrivateSaveHistory? current;
        private readonly Harmony harmony;
        private readonly string root, summaryPath;
        private bool patched;
        private int reads;
        internal bool Detached { get; private set; }

        internal PrivateSaveHistory(string checkpoint, string attempt)
        {
            string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaksymShostak", "OniPlayerTests",
                "attempts", attempt, "checkpoint.sav");
            if (!Guid.TryParseExact(attempt, "N", out _) || !string.Equals(Path.GetFullPath(checkpoint), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The private native history root requires the exact attempt checkpoint.");
            root = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(checkpoint))!, "colony-history");
            SaveReloadFixture.RequireOrdinaryPath(root);
            if (Directory.Exists(root) || File.Exists(root) || current != null) throw new InvalidOperationException("The private native history root is not fresh.");
            string name = SaveGame.Instance.BaseName;
            bool Leaf(string value) => !string.IsNullOrWhiteSpace(value) && value != "." && value != ".." && value == value.TrimEnd(' ', '.') &&
                !Path.IsPathRooted(value) && Path.GetFileName(value) == value && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
            if (!Leaf(name) || Util.GetRetiredColoniesFolderName() != "RetiredColonies" ||
                ClusterManager.Instance.WorldContainers.Any(w => w != null && w.IsDiscovered && !w.IsModuleInterior &&
                    (w.id < 0 || !Leaf(w.GetComponent<ClusterGridEntity>().Name))))
                throw new InvalidOperationException("A native history path is outside the trial's simple private layout.");
            summaryPath = Path.Combine(root, "RetiredColonies", name, name + ".json");
            harmony = new Harmony("MaksymShostak.OniPlayerTests.savehistory." + attempt);
        }

        internal string Save(string checkpoint)
        {
            if (Harmony.GetPatchInfo(Summary)?.Transpilers.Count > 0 || Interlocked.CompareExchange(ref current, this, null) != null)
                throw new InvalidOperationException("Another history transpiler prevents a verified private redirection.");
            try
            {
                Directory.CreateDirectory(root);
                SaveReloadFixture.RequireOrdinaryPath(root);
                if (Directory.EnumerateFileSystemEntries(root).Any()) throw new InvalidOperationException("The private history root is occupied.");
                patched = true;
                harmony.Patch(Summary, transpiler: new HarmonyMethod(typeof(PrivateSaveHistory), nameof(ReplaceRoot)));
                if (Harmony.GetPatchInfo(Summary)?.Transpilers.Count(p => p.owner == harmony.Id) != 1)
                    throw new InvalidOperationException("The private history redirect did not register.");
                string result = SaveLoader.Instance.Save(checkpoint, false, false);
                if (reads < 2 || !File.Exists(summaryPath) || new FileInfo(summaryPath).Length <= 0)
                    throw new InvalidOperationException("ONI did not confirm a private colony summary for the native save.");
                return result;
            }
            finally { try { Dispose(); } finally { Interlocked.CompareExchange(ref current, null, this); } }
        }

        private static IEnumerable<CodeInstruction> ReplaceRoot(IEnumerable<CodeInstruction> input)
        {
            var code = input.ToList();
            var roots = code.Where(c => c.opcode == OpCodes.Call && Equals(c.operand, Root)).ToArray();
            if (roots.Length != 3) throw new InvalidOperationException("The installed retirement-summary writer has an unexpected root selection.");
            var route = AccessTools.DeclaredMethod(typeof(PrivateSaveHistory), nameof(HistoryRoot));
            foreach (var instruction in roots) instruction.operand = route;
            return code;
        }

        private static string HistoryRoot()
        {
            var scope = Volatile.Read(ref current) ?? throw new InvalidOperationException("The private history callback no longer owns an active save.");
            Interlocked.Increment(ref scope.reads);
            return scope.root;
        }

        public void Dispose()
        {
            if (Detached) return;
            if (patched) harmony.Unpatch(Summary, HarmonyPatchType.All, harmony.Id);
            Detached = Harmony.GetPatchInfo(Summary)?.Owners.Contains(harmony.Id) != true;
        }
    }
}
