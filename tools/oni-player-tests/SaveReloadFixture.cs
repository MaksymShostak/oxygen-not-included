#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Follow producer-identified buildings across actual native scenes. Only the two designated components receive new limits.</summary>
    internal sealed class SaveReloadFixture
    {
        private readonly Type limits;
        private readonly MethodInfo getSession;
        private readonly JObject plan;
        private JObject? chosenTile;
        private readonly string original;
        internal string Sentinel { get; }
        internal string Checkpoint { get; }
        internal string CheckpointHash { get; private set; } = "";
        internal Storage? BinStorage { get; private set; }
        internal Storage? TileStorage { get; private set; }
        internal bool VerifyReloadedFilter => (bool?)plan["verifyReloadedFilter"] == true;
        internal bool PrepareRefusalPiles => (bool?)plan["prepareRefusalPiles"] == true;
        internal bool StageRefusalPiles => (bool?)plan["stageRefusalPiles"] == true;
        internal bool HoldRefusalTemperature => (bool?)plan["holdRefusalTemperature"] == true;
        internal int ThermalHoldSeconds => Math.Min((int?)plan["observationSeconds"] ?? 0, 180);
        internal Action<Pickupable, string>? ReleaseStagedParcelAtNativeUse { get; set; }
        internal Action<Pickupable, string>? StopStagedThermalHold { get; set; }
        internal Clustercraft? SupplyCraft { private get; set; }
        internal readonly JObject Facts = new JObject();
        private int menuCount;

        internal SaveReloadFixture(Assembly product, JObject roles, string origin)
        {
            plan = roles; original = Path.GetFullPath(origin);
            string directory = Path.GetDirectoryName(original)!;
            Sentinel = Path.Combine(directory, "sentinel.sav"); Checkpoint = Path.Combine(directory, "checkpoint.sav");
            limits = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            getSession = AccessTools.DeclaredMethod(product.GetType("DeliveryTemperatureLimit.DeliveryTemperatureGameSessionHost", true), "TryCaptureCurrent");
        }

        internal static string Hash(string path)
        {
            using var stream = File.OpenRead(path); using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        internal static void RequireOrdinaryPath(string path)
        {
            for (string? p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
            {
                try { if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("A linked save path is not a private QA checkpoint."); }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        private JObject Session(string expected, bool fromMenu)
        {
            string active = Path.GetFullPath(SaveLoader.GetActiveSaveFilePath());
            if (!string.Equals(active, expected, StringComparison.OrdinalIgnoreCase) || Game.Instance == null)
                throw new InvalidOperationException("The selected game is no longer the authorized save.");
            long value = CurrentGeneration();
            using var sha = SHA256.Create();
            string token = BitConverter.ToString(sha.ComputeHash(SaveLoader.Instance.GameInfo.colonyGuid.ToByteArray())).Replace("-", "").ToLowerInvariant();
            return new JObject { ["colony"] = token, ["nativeGame"] = Game.Instance.GetInstanceID(), ["generation"] = value,
                ["activeWorld"] = ClusterManager.Instance.activeWorldId, ["frame"] = Time.frameCount,
                ["time"] = GameClock.Instance.GetTimeAsDouble(), ["loadedHash"] = Hash(expected), ["fromMenu"] = fromMenu };
        }

        private long CurrentGeneration()
        {
            object?[] args = { null };
            if (!(bool)getSession.Invoke(null, args)!) throw new InvalidOperationException("The product has no active session.");
            var session = args[0]!;
            var generation = AccessTools.Property(session.GetType(), "Generation").GetValue(session);
            return (long)AccessTools.Property(generation!.GetType(), "Value").GetValue(generation);
        }

        internal bool IsExactReloadedScene(Game game, long generation)
        {
            if (game == null || !ReferenceEquals(Game.Instance, game) || generation <= 0 ||
                (long?)Facts["reloaded"]?["generation"] != generation ||
                (int?)Facts["reloaded"]?["nativeGame"] != game.GetInstanceID()) return false;
            try
            {
                string path = SaveLoader.GetActiveSaveFilePath();
                return !string.IsNullOrEmpty(path) && Path.IsPathRooted(path) &&
                    string.Equals(Path.GetFullPath(path), Checkpoint, StringComparison.OrdinalIgnoreCase) && CurrentGeneration() == generation;
            }
            catch (Exception) { return false; }
        }

        private BuildingComplete Find(JToken role, string prefab)
        {
            int id = (int)role["id"]!;
            var b = Components.BuildingCompletes.Items.SingleOrDefault(x => x != null && x.Def?.PrefabID == prefab && x.GetComponent<KPrefabID>().InstanceID == id)
                ?? throw new InvalidOperationException("A producer-identified " + prefab + " is unavailable in this colony.");
            var pos = b.transform.position;
            if (Math.Abs(pos.x - (float)role["x"]!) > 0.02f || Math.Abs(pos.y - (float)role["y"]!) > 0.02f)
                throw new InvalidOperationException("The stored object was resolved at a different position.");
            return b;
        }

        private static int Craft(WorldContainer? container)
        {
            if (container == null || !container.IsModuleInterior) return -1;
            var owners = Components.Clustercrafts.Items.Where(c => c != null && c.ModuleInterface?.GetPassengerModule()?.GetComponent<ClustercraftExteriorDoor>() != null &&
                ReferenceEquals(c.ModuleInterface.GetInteriorWorld(), container)).ToArray();
            return owners.Length == 1 ? owners[0].GetComponent<KPrefabID>().InstanceID : -1;
        }

        private JObject State(BuildingComplete b)
        {
            var limit = b.gameObject.GetComponent(limits);
            int cell = Grid.PosToCell(b.gameObject), world = Grid.WorldIdx[cell];
            var container = ClusterManager.Instance.GetWorld(world);
            return new JObject { ["id"] = b.GetComponent<KPrefabID>().InstanceID, ["prefab"] = b.Def.PrefabID, ["x"] = b.transform.position.x,
                ["y"] = b.transform.position.y, ["world"] = world, ["cell"] = cell, ["component"] = limit != null,
                ["lowK"] = limit == null ? -1 : (int)limits.GetProperty("LowLimit")!.GetValue(limit),
                ["highK"] = limit == null ? -1 : (int)limits.GetProperty("HighLimit")!.GetValue(limit),
                ["moduleInterior"] = container != null && container.IsModuleInterior, ["craftId"] = Craft(container) };
        }

        private void Set(BuildingComplete b, int low, int high)
        {
            var component = b.gameObject.GetComponent(limits) ?? throw new InvalidOperationException("Missing native temperature component.");
            limits.GetMethod("SetLowLimit", new[] { typeof(int) })!.Invoke(component, new object[] { low });
            limits.GetMethod("SetHighLimit", new[] { typeof(int) })!.Invoke(component, new object[] { high });
        }

        private void ReadRoles(JObject session)
        {
            session["bin"] = State(Find(plan["bin"]!, StorageLockerConfig.ID));
            session["tile"] = State(Find(chosenTile!, StorageTileConfig.ID));
            if (plan["disabledBin"] is JObject disabled) session["disabled"] = State(Find(disabled, StorageLockerConfig.ID));
        }

        internal void Save(PrivateSaveHistory history)
        {
            var before = Session(original, false);
            if ((string?)before["colony"] != (string?)plan["colony"]) throw new InvalidOperationException("Wrong source colony.");
            var candidates = ((JArray)plan["tiles"]!).OfType<JObject>().Select(r => (Role: r, Object: Find(r, StorageTileConfig.ID)))
                .Where(candidate => (int)State(candidate.Object)["craftId"]! >= 0).ToArray();
            if (candidates.Length > 0)
            {
                chosenTile = candidates[0].Role;
                foreach (var candidate in candidates)
                {
                    int w = Grid.WorldIdx[Grid.PosToCell(candidate.Object.gameObject)];
                    var tile = candidate.Object.gameObject.GetSMI<StorageTile.Instance>();
                    if (tile != null && !tile.IsPendingChange && tile.UserMaxCapacity > tile.AmountStored &&
                        Components.LiveMinionIdentities.Items.Any(d => d != null && StorageBinFixture.InWorld(d.gameObject, w, out _)) &&
                        Components.Pickupables.Items.Any(p => p != null && p.storage == null && p.KPrefabID != null && p.KPrefabID.HasTag(tile.TargetTag) &&
                            StorageBinFixture.InWorld(p.gameObject, w, out _) && p.PrimaryElement.Temperature >= 283 && p.PrimaryElement.Temperature < 323))
                    { chosenTile = candidate.Role; break; }
                }
            }
            if (chosenTile == null) throw new InvalidOperationException("None of the producer-marked tiles belongs to a verified rocket interior.");
            ReadRoles(before); Facts["before"] = before;
            bool Original(JToken role, JToken actual) => (bool)actual["component"]! && (int)actual["lowK"]! == ((int?)role["lowK"] ?? 0) &&
                (int)actual["highK"]! == ((int?)role["highK"] ?? 0);
            if (!Original(plan["bin"]!, before["bin"]!) || !Original(chosenTile, before["tile"]!) ||
                (plan["disabledBin"] is JObject disabled && !Original(disabled, before["disabled"]!)))
                throw new InvalidOperationException("First-load native limits differ from the producer bytes.");
            RequireOrdinaryPath(Checkpoint); RequireOrdinaryPath(Path.ChangeExtension(Checkpoint, ".png"));
            if (File.Exists(Checkpoint) || Directory.Exists(Checkpoint) || File.Exists(Path.ChangeExtension(Checkpoint, ".png")))
                throw new InvalidOperationException("The new checkpoint output already exists.");
            int bl = (int?)plan["bin"]!["lowK"] == 245 && (int?)plan["bin"]!["highK"] == 315 ? 247 : 245, bh = bl == 245 ? 315 : 317;
            int tl = (int?)chosenTile["lowK"] == 283 && (int?)chosenTile["highK"] == 323 ? 281 : 283, th = tl == 283 ? 323 : 325;
            Set(Find(plan["bin"]!, StorageLockerConfig.ID), bl, bh);
            Set(Find(chosenTile, StorageTileConfig.ID), tl, th);
            var written = Session(original, false); ReadRoles(written); Facts["written"] = written;
            if ((int)written["bin"]!["lowK"]! != bl || (int)written["bin"]!["highK"]! != bh ||
                (int)written["tile"]!["lowK"]! != tl || (int)written["tile"]!["highK"]! != th)
                throw new InvalidOperationException("The marked targets did not apply the requested checkpoint bounds.");
            // A manual save skips autosave pruning and keeps the selected source pointer. Stock ONI also creates its normal colony summary/preview.
            string saved = history.SaveCheckpoint(Checkpoint);
            Facts["historyPrivate"] = history.Installed;
            if (!string.Equals(Path.GetFullPath(saved), Checkpoint, StringComparison.OrdinalIgnoreCase) || !File.Exists(Checkpoint) ||
                !string.Equals(Path.GetFullPath(SaveLoader.GetActiveSaveFilePath()), original, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The native save did not finish at the private output with the original copy still selected.");
            CheckpointHash = Hash(Checkpoint); Facts["checkpointSha256"] = CheckpointHash;
            WriteProgress("saved");
        }

        internal void WriteProgress(string stage)
        {
            string path = Path.Combine(Path.GetDirectoryName(Checkpoint)!, "save-" + stage + ".json");
            RequireOrdinaryPath(path);
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(file, new System.Text.UTF8Encoding(false));
            writer.Write(Facts.ToString(Newtonsoft.Json.Formatting.None));
        }

        internal bool PreviewFinished()
        {
            var preview = new FileInfo(Path.ChangeExtension(Checkpoint, ".png"));
            return !Game.Instance.timelapser.CapturingTimelapseScreenshot && !Game.Instance.timelapser.HasPendingScreenshotWrites && preview.Exists && preview.Length > 0;
        }

        internal void EnterMenu(string stage)
        {
            var pause = PauseScreen.Instance ?? throw new InvalidOperationException("ONI's normal exit-to-menu route is unavailable.");
            if (!pause.IsScreenActive() || !SpeedControlScreen.Instance.IsPaused) throw new InvalidOperationException("ONI's native pause menu is not active.");
            // StopBE dereferences every registered SaveLoadRoot. Never invoke it on an already destroyed entry.
            int stale = SaveLoader.Instance.saveManager.GetLists().Values.Sum(list => list.Count(root => root == null));
            Facts[stage + "StaleRoots"] = stale; WriteProgress(stage + "-before-menu");
            if (stale != 0) throw new InvalidOperationException($"ONI's scene teardown contains {stale} destroyed save roots. The private checkpoint is retained.");
            AccessTools.DeclaredMethod(typeof(PauseScreen), "OnQuitConfirm", new[] { typeof(bool) }).Invoke(pause, new object[] { false });
        }
        internal void SawMenu()
        {
            if (Game.Instance != null || MainMenu.Instance == null || !MainMenu.Instance.gameObject.activeInHierarchy)
                throw new InvalidOperationException("ONI did not reach a real main menu.");
            menuCount++;
        }
        internal void ObserveSentinel(JObject ticks)
        {
            var state = Session(Sentinel, menuCount == 1); Facts["sentinel"] = state;
            state["firstTime"] = ticks["firstTime"]; state["lastTime"] = ticks["lastTime"];
            state["markedBinPresent"] = Components.BuildingCompletes.Items.Any(b => b != null && b.Def?.PrefabID == StorageLockerConfig.ID &&
                b.GetComponent<KPrefabID>().InstanceID == (int)plan["bin"]!["id"]!);
            if ((string?)state["colony"] != (string?)plan["sentinelColony"] || (string?)state["loadedHash"] != (string?)plan["sentinelHash"])
                throw new InvalidOperationException("The intervening colony differs from its independent identity.");
            WriteProgress("sentinel");
        }
        internal void ObserveReload(JObject ticks)
        {
            var state = Session(Checkpoint, menuCount == 2); ReadRoles(state); Facts["reloaded"] = state;
            state["firstTime"] = ticks["firstTime"]; state["lastTime"] = ticks["lastTime"];
            if ((string?)state["loadedHash"] != CheckpointHash) throw new InvalidOperationException("The reloaded private checkpoint bytes changed.");
            BinStorage = Find(plan["bin"]!, StorageLockerConfig.ID).GetComponent<Storage>();
            TileStorage = Find(chosenTile!, StorageTileConfig.ID).GetComponent<Storage>();
            Facts["supplyOpportunities"] = new JArray(Opportunity(BinStorage, false), Opportunity(TileStorage, true));
            WriteProgress("reloaded");
        }

        private JObject Opportunity(Storage storage, bool tile)
        {
            int w = Grid.WorldIdx[Grid.PosToCell(storage.gameObject)];
            var (low, high) = Bounds(storage);
            var filter = storage.GetComponent<TreeFilterable>();
            var tileState = tile ? storage.gameObject.GetSMI<StorageTile.Instance>() : null;
            int piles = 0;
            if (filter != null)
                foreach (var item in Components.Pickupables.Items)
                {
                    if (item == null || item.storage != null || item.KPrefabID == null || item.UnreservedFetchAmount <= 0 ||
                        !StorageBinFixture.InWorld(item.gameObject, w, out _) || item.PrimaryElement.Temperature < low || item.PrimaryElement.Temperature >= high) continue;
                    if (filter.AcceptedTags.Any(tag => item.KPrefabID.HasTag(tag))) piles++;
                }
            return new JObject { ["world"] = w, ["id"] = storage.GetComponent<KPrefabID>().InstanceID, ["freeKg"] = EffectiveFreeKg(storage),
                ["sameWorldDuplicants"] = Components.LiveMinionIdentities.Items.Count(d => d != null && StorageBinFixture.InWorld(d.gameObject, w, out _)),
                ["inRangeLooseUnreservedPiles"] = piles, ["acceptedTags"] = filter?.AcceptedTags.Count ?? 0,
                ["tileTargetTag"] = tileState?.TargetTag.Name };
        }
        internal (int Low, int High) Bounds(Storage s)
        {
            var component = s.gameObject.GetComponent(limits);
            return component == null ? (-1, -1) : ((int)limits.GetProperty("LowLimit")!.GetValue(component), (int)limits.GetProperty("HighLimit")!.GetValue(component));
        }

        internal float? EffectiveFreeKg(Storage target)
        {
            float userRemaining;
            if (target == TileStorage && target.gameObject.GetSMI<StorageTile.Instance>() is StorageTile.Instance tile)
                userRemaining = tile.UserMaxCapacity - tile.AmountStored;
            else if (target == BinStorage && target.GetComponent<StorageLocker>() is StorageLocker bin)
                userRemaining = bin.UserMaxCapacity - target.MassStored();
            else return null;
            float effective = Math.Min(target.RemainingCapacity(), userRemaining);
            return float.IsNaN(effective) || float.IsInfinity(effective) ? (float?)null : effective;
        }

        internal JObject ObserveFilter(Storage target, Tag tag)
        {
            var (low, high) = Bounds(target);
            var craft = SupplyCraft;
            bool grounded = craft != null && craft.Status == Clustercraft.CraftStatus.Grounded &&
                !craft.ModuleInterface.IsLaunchRequested();
            bool settled = target.GetComponent<TreeFilterable>()?.ContainsTag(tag) == true;
            if (target == TileStorage)
            {
                var tile = target.gameObject.GetSMI<StorageTile.Instance>();
                int world = Grid.WorldIdx[Grid.PosToCell(target.gameObject)];
                settled &= tile != null && tile.TargetTag == tag && !tile.IsPendingChange &&
                    grounded && craft!.ModuleInterface.GetInteriorWorld()?.id == world;
            }
            return new JObject { ["lowK"] = low, ["highK"] = high, ["settled"] = settled, ["freeKg"] = EffectiveFreeKg(target),
                ["grounded"] = grounded, ["craftId"] = craft == null ? -1 : craft.GetComponent<KPrefabID>().InstanceID };
        }
    }
}
