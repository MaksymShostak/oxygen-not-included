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
    /// <summary>QA follows successive fixtures. A media attempt owns only the actors bound by its loader.</summary>
    internal sealed class HistoryOwnership
    {
        private readonly bool media;
        private object? ownedLoader, ownedGame, ownedSave;

        public HistoryOwnership(bool media) => this.media = media;

        // The save may appear after OnSpawn. Never replace an actor or forget it during teardown.
        internal bool Bind(object? game, object? save, object? loader)
        {
            if (media)
            {
                if (loader == null || (ownedLoader != null && !ReferenceEquals(ownedLoader, loader)) ||
                    (ownedGame != null && game != null && !ReferenceEquals(ownedGame, game)) ||
                    (ownedSave != null && save != null && !ReferenceEquals(ownedSave, save))) return false;
                ownedLoader ??= loader;
                if (game == null) return save == null;
                ownedGame ??= game;
                ownedSave ??= save;
            }
            else
            {
                ownedGame = game;
                ownedSave = save;
            }
            return true;
        }

        internal bool OwnedHistory(bool exactPath, bool pathUnassigned, object? game, object? save, object? loader)
        {
            bool sameGame = game != null && ReferenceEquals(game, ownedGame);
            bool sameSave = save != null && ReferenceEquals(save, ownedSave);
            // Selection can change before either departing actor disappears. A live replacement vetoes a match.
            if (media)
            {
                if ((sameGame || sameSave) && (game == null || sameGame) && (save == null || sameSave)) return true;
                if (loader == null || !ReferenceEquals(loader, ownedLoader)) return false;
                // Native history can precede the Load postfix. Only the spawning loader can supply missing actors.
                if (exactPath && game != null && Bind(game, save, loader)) return true;
                throw new InvalidOperationException("The media loader has ambiguous history actors.");
            }
            if (exactPath) return Bind(game, save, loader);
            return pathUnassigned && (game != null ? sameGame : sameSave);
        }
    }

    /// <summary>Protect the normal retirement-summary and timelapse roots for every owned colony in this process, including teardown.</summary>
    internal sealed class PrivateSaveHistory
    {
        private static readonly MethodInfo Summary = AccessTools.DeclaredMethod(typeof(RetireColonyUtility), "SaveColonySummaryData", Type.EmptyTypes);
        private static readonly MethodInfo TimelapsePath = AccessTools.DeclaredMethod(typeof(Timelapser), "BuildScreenshotPath", new[] { typeof(int), typeof(bool) });
        private static readonly MethodInfo Root = AccessTools.DeclaredMethod(typeof(Util), "RootFolder", Type.EmptyTypes);
        private static PrivateSaveHistory? current;
        private readonly Harmony harmony;
        private readonly string root, directory, checkpoint;
        private readonly int mainThread;
        private readonly bool hasSavePlan;
        private readonly HistoryOwnership ownership;
        private int reads;

        private PrivateSaveHistory(string attempt, bool hasSavePlan, bool media)
        {
            ownership = new HistoryOwnership(media);
            directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaksymShostak", "OniPlayerTests", "attempts", attempt);
            this.checkpoint = Path.Combine(directory, "checkpoint.sav");
            if (!Guid.TryParseExact(attempt, "N", out _)) throw new InvalidOperationException("Invalid private history attempt.");
            this.hasSavePlan = hasSavePlan;
            root = Path.Combine(directory, "colony-history");
            SaveReloadFixture.RequireOrdinaryPath(root);
            if (Directory.Exists(root) || File.Exists(root)) throw new InvalidOperationException("The private native history root is not fresh.");
            mainThread = Thread.CurrentThread.ManagedThreadId;
            harmony = new Harmony("MaksymShostak.OniPlayerTests.savehistory." + attempt);
        }

        internal static bool Required(string profileScope, bool hasSavePlan) => profileScope != "isolated" || hasSavePlan;

        internal static PrivateSaveHistory Install(string attempt, bool hasSavePlan, bool media = false)
        {
            var guard = new PrivateSaveHistory(attempt, hasSavePlan, media);
            var targets = new[] { Summary, TimelapsePath };
            if (targets.Any(t => t == null || Harmony.GetPatchInfo(t)?.Transpilers.Count > 0) || Interlocked.CompareExchange(ref current, guard, null) != null)
                throw new InvalidOperationException("Another history writer transformation prevents a verified private route.");
            try
            {
                Directory.CreateDirectory(guard.root);
                SaveReloadFixture.RequireOrdinaryPath(guard.root);
                if (Directory.EnumerateFileSystemEntries(guard.root).Any()) throw new InvalidOperationException("The private history root is occupied.");
                foreach (var t in targets) guard.harmony.Patch(t, transpiler: new HarmonyMethod(typeof(PrivateSaveHistory), nameof(ReplaceRoot)));
                if (!guard.Installed) throw new InvalidOperationException("The private history guards did not register.");
                return guard;
            }
            catch
            {
                try { foreach (var t in targets) guard.harmony.Unpatch(t, HarmonyPatchType.All, guard.harmony.Id); }
                finally { Interlocked.CompareExchange(ref current, null, guard); }
                throw;
            }
        }

        internal bool Installed => ReferenceEquals(Volatile.Read(ref current), this) &&
            new[] { Summary, TimelapsePath }.All(t => Harmony.GetPatchInfo(t)?.Transpilers.Count(p => p.owner == harmony.Id) == 1);

        private static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        private bool OwnsPath(string selected) => Same(selected, Path.Combine(directory, "colony.sav")) ||
            (hasSavePlan && (Same(selected, checkpoint) || Same(selected, Path.Combine(directory, "sentinel.sav"))));

        // Loading and teardown may temporarily clear the save pointer. Bind identity while the actual path is still known.
        internal bool BindActiveFixture(string selected, SaveLoader? loader = null)
        {
            var game = Game.Instance;
            var save = SaveGame.Instance;
            if (string.IsNullOrWhiteSpace(selected) || !OwnsPath(selected)) return false;
            if (loader != null && (game == null || !ReferenceEquals(loader, SaveLoader.Instance)))
                return ownership.Bind(null, null, loader);
            return game != null && ownership.Bind(game, save == null ? null : save, loader);
        }
        private static bool Leaf(string value) => !string.IsNullOrWhiteSpace(value) && value != "." && value != ".." && value == value.TrimEnd(' ', '.') &&
            !Path.IsPathRooted(value) && Path.GetFileName(value) == value && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        private static void VerifyNames()
        {
            if (Util.GetRetiredColoniesFolderName() != "RetiredColonies" || (SaveGame.Instance != null && !Leaf(SaveGame.Instance.BaseName)) ||
                (ClusterManager.Instance != null && ClusterManager.Instance.WorldContainers.Any(w => w != null && w.IsDiscovered && !w.IsModuleInterior &&
                    (w.id < 0 || !Leaf(w.GetComponent<ClusterGridEntity>().Name)))))
                throw new InvalidOperationException("A native history path is outside the private fixture layout.");
        }

        internal string SaveCheckpoint(string path)
        {
            if (!hasSavePlan || !Installed || !Same(path, checkpoint) || !OwnsPath(SaveLoader.GetActiveSaveFilePath()))
                throw new InvalidOperationException("The private history guards do not own this checkpoint.");
            VerifyNames();
            int previous = reads;
            string summary = Path.Combine(root, "RetiredColonies", SaveGame.Instance.BaseName, SaveGame.Instance.BaseName + ".json");
            string result = SaveLoader.Instance.Save(path, false, false);
            if (reads <= previous || !File.Exists(summary) || new FileInfo(summary).Length <= 0)
                throw new InvalidOperationException("ONI did not write the private colony summary.");
            return result;
        }

        private static IEnumerable<CodeInstruction> ReplaceRoot(IEnumerable<CodeInstruction> input)
        {
            var code = input.ToList();
            var roots = code.Where(c => c.opcode == OpCodes.Call && Equals(c.operand, Root)).ToArray();
            if (roots.Length != 3) throw new InvalidOperationException("The installed history writer has an unexpected root selection.");
            var route = AccessTools.DeclaredMethod(typeof(PrivateSaveHistory), nameof(HistoryRoot));
            foreach (var instruction in roots) instruction.operand = route;
            return code;
        }

        private static string HistoryRoot()
        {
            var scope = Volatile.Read(ref current) ?? throw new InvalidOperationException("The private history callback no longer owns an active save.");
            if (Thread.CurrentThread.ManagedThreadId != scope.mainThread) throw new InvalidOperationException("The native history writer left the verified game thread.");
            string selected = SaveLoader.GetActiveSaveFilePath();
            var game = Game.Instance;
            var save = SaveGame.Instance;
            var loader = SaveLoader.Instance;
            bool exactPath = !string.IsNullOrWhiteSpace(selected) && scope.OwnsPath(selected);
            // Normalize destroyed Unity actors before comparing managed references.
            if (!scope.ownership.OwnedHistory(exactPath, string.IsNullOrWhiteSpace(selected),
                game == null ? null : game, save == null ? null : save, loader == null ? null : loader)) return Util.RootFolder();
            VerifyNames();
            SaveReloadFixture.RequireOrdinaryPath(scope.root);
            Interlocked.Increment(ref scope.reads);
            return scope.root;
        }
    }
}
