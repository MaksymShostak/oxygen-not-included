#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    // The host owns the verified private Proto load and pause throughout this end-of-frame sequence.
    internal sealed class WorkshopRocket
    {
        internal int World => 9;
        internal int TileId => 8198417;
        internal int Cell { get; }
        private readonly WorldContainer cabin;
        private readonly Clustercraft craft;
        private readonly PassengerRocketModule module;
        private readonly BuildingComplete tile;
        private readonly BuildingComplete[] furnishings;
        private readonly StorageTile.Instance state;
        private readonly Tag material;
        private readonly int outside;
        private bool entered;

        internal WorkshopRocket()
        {
            outside = ClusterManager.Instance.activeWorldId;
            var origin = ClusterManager.Instance.GetWorld(outside);
            if (origin == null || origin.IsModuleInterior || outside == World)
                throw Refuse("The rocket rehearsal must start outside the cabin.");
            cabin = ClusterManager.Instance.GetWorld(World);
            if (cabin == null || !cabin.IsModuleInterior)
                throw Refuse("The expected interior world is unavailable.");
            craft = Owner();
            module = craft.ModuleInterface.GetPassengerModule();
            tile = Tile();
            furnishings = Components.BuildingCompletes.Items.Where(IsFurnishing).ToArray();
            if (furnishings.Length == 0) throw Refuse("No recognizable cabin furnishings were found.");
            Cell = Grid.XYToCell(520, 15);
            state = tile.gameObject.GetSMI<StorageTile.Instance>()
                ?? throw Refuse("The Storage Tile has no native state.");
            material = state.TargetTag;
            Verify();
        }

        // The host can only report rocket-outside until construction succeeds. Log fixed reasons only.
        private static InvalidOperationException Refuse(string reason)
        {
            UnityEngine.Debug.LogWarning("[ONI Player Tests] Workshop cabin check failed: " + reason);
            return new InvalidOperationException(reason);
        }

        private Clustercraft Owner() => Components.Clustercrafts.Items.SingleOrDefault(c => c != null &&
            c.ModuleInterface?.GetPassengerModule()?.GetComponent<ClustercraftExteriorDoor>() != null &&
            ReferenceEquals(c.ModuleInterface.GetInteriorWorld(), cabin))
            ?? throw Refuse("No passenger module owns the expected cabin.");

        private BuildingComplete Tile() => Components.BuildingCompletes.Items.SingleOrDefault(b => b != null &&
            b.Def?.PrefabID == StorageTileConfig.ID && b.GetComponent<KPrefabID>().InstanceID == TileId)
            ?? throw Refuse("The expected Storage Tile is missing.");

        private bool IsFurnishing(BuildingComplete b) => b != null && b.gameObject.activeInHierarchy &&
            (b.Def?.PrefabID == BedConfig.ID || b.Def?.PrefabID == LuxuryBedConfig.ID ||
             b.Def?.PrefabID == DiningTableConfig.ID || b.Def?.PrefabID == RocketControlStationConfig.ID) &&
            StorageBinFixture.InWorld(b.gameObject, World, out _);

        private (int Furnishings, SimHashes ElementId) Verify()
        {
            if (cabin == null || !cabin.IsModuleInterior || !ReferenceEquals(ClusterManager.Instance.GetWorld(World), cabin) ||
                cabin.WorldOffset.x != 504 || cabin.WorldOffset.y != 0 || cabin.WorldSize.x != 32 || cabin.WorldSize.y != 32)
                throw Refuse("The Spacefarer Module interior or its bounds changed.");
            if (craft == null || craft.ModuleInterface == null || !ReferenceEquals(craft.ModuleInterface.GetInteriorWorld(), cabin) ||
                craft.GetComponent<KPrefabID>().InstanceID != 8180788 ||
                craft.Status != Clustercraft.CraftStatus.Grounded || craft.LaunchRequested || craft.ModuleInterface.IsLaunchRequested() ||
                module == null || !ReferenceEquals(craft.ModuleInterface.GetPassengerModule(), module) ||
                module.GetComponent<KPrefabID>().PrefabTag.Name != HabitatModuleMediumConfig.ID)
                throw Refuse("Expected the original grounded Spacefarer Module without a launch request.");
            var door = module.GetComponent<ClustercraftExteriorDoor>();
            if (door == null || !door.HasTargetWorld() || !ReferenceEquals(door.GetTargetWorld(), cabin) || door.GetInteriorDoor() == null)
                throw Refuse("The passenger door does not connect to this cabin.");
            if (tile == null || tile.Def?.PrefabID != StorageTileConfig.ID || tile.GetComponent<KPrefabID>().InstanceID != TileId ||
                !tile.gameObject.activeInHierarchy ||
                !StorageBinFixture.InWorld(tile.gameObject, World, out int pos) || pos != Cell ||
                tile.GetComponent<Storage>() == null || !ReferenceEquals(tile.gameObject.GetSMI<StorageTile.Instance>(), state))
                throw Refuse("The original Storage Tile is unavailable at its cabin cell.");
            if (state.IsPendingChange)
                throw Refuse("The Storage Tile has a pending target change.");
            if (state.TargetTag != material)
                throw Refuse("The Storage Tile target changed during the rehearsal.");
            // A restored target can retain its hash without a tag name.
            var element = ElementLoader.FindElementByTag(material);
            if (element == null || element.id != SimHashes.Obsidian || element.tag != material || !element.IsSolid)
                throw Refuse("The Storage Tile target did not resolve to solid Obsidian.");
            var filter = tile.GetComponent<TreeFilterable>();
            if (filter == null || filter.AcceptedTags.Count != 1 || !filter.AcceptedTags.Contains(material))
                throw Refuse("Expected only solid Obsidian in the Storage Tile filter.");
            foreach (var item in furnishings)
                if (!IsFurnishing(item)) throw Refuse("An original cabin furnishing is unavailable.");
            return (furnishings.Length, element.id);
        }

        private Vector3 Center => new Vector3(cabin.WorldOffset.x + cabin.WorldSize.x / 2,
            cabin.WorldOffset.y + cabin.WorldSize.y / 2 + 1.5f, -100f);
        private static float Zoom => Mathf.Max(8.5f, CameraController.Instance.minOrthographicSize);
        private static bool Clear => CameraController.Instance.activeFadeRoutine == null &&
            GameScreenManager.Instance.fadePlaneBack.color.a == 0f && GameScreenManager.Instance.fadePlaneFront.color.a == 0f;

        internal IEnumerable<int> Enter()
        {
            if (entered || ClusterManager.Instance.activeWorldId != outside || !Clear)
                throw new InvalidOperationException("Expected the original outside world with no camera transition.");
            Verify();
            bool switched = false;
            GameUtil.FocusCameraOnWorld(World, Center, Zoom, () => switched = true, false);
            // The native callback precedes the second fade. Its coroutine handle can already be clear.
            for (int frame = 0; frame < 600; frame++)
            {
                yield return 0;
                if (!switched || ClusterManager.Instance.activeWorldId != World || !Clear) continue;
                Verify();
                var camera = CameraController.Instance.baseCamera;
                var point = camera.WorldToViewportPoint(Grid.CellToPosCTC(Cell, Grid.SceneLayer.BuildingFront));
                if (!camera.isActiveAndEnabled || !camera.orthographic || !(point.z > 0f &&
                    point.x > 0f && point.x < 1f && point.y > 0f && point.y < 1f)) continue;
                // Reconcile the original inventory once after entry, never in the per-frame hold.
                if (!ReferenceEquals(Owner(), craft) || !ReferenceEquals(Tile(), tile) ||
                    Components.BuildingCompletes.Items.Count(IsFurnishing) != furnishings.Length)
                    throw Refuse("The cabin inventory changed during entry.");
                entered = true;
                yield break;
            }
            throw new InvalidOperationException("The native cabin transition did not finish.");
        }

        private (int Furnishings, SimHashes ElementId) RequireCabin()
        {
            if (!entered || ClusterManager.Instance.activeWorldId != World || !Clear)
                throw new InvalidOperationException("The rocket cabin is not the active, unobscured world.");
            return Verify();
        }

        internal void FrameCabin(bool controls)
        {
            RequireCabin();
            // Only hide unrelated HUD elements in this paused, private rehearsal.
            Game.Instance.drawStatusItems = false;
            var worlds = WorldSelector.Instance;
            if (worlds != null)
                worlds.Show(false);
            var resources = ResourceCategoryScreen.Instance;
            if (resources != null)
                resources.Show(false);
            var diagnostics = ColonyDiagnosticScreen.Instance;
            if (diagnostics != null)
                diagnostics.Show(false);
            CameraController.Instance.SnapTo(Center + Vector3.right * (controls ? 2.5f : 0f), Zoom);
        }

        internal JObject Facts()
        {
            var verified = RequireCabin();
            return new JObject
            {
                ["world"] = ClusterManager.Instance.activeWorldId, ["cell"] = Grid.PosToCell(tile.gameObject),
                ["tileId"] = tile.GetComponent<KPrefabID>().InstanceID, ["craftId"] = craft.GetComponent<KPrefabID>().InstanceID,
                ["module"] = module.GetComponent<KPrefabID>().PrefabTag.Name,
                ["grounded"] = craft.Status == Clustercraft.CraftStatus.Grounded, ["launchRequested"] = craft.LaunchRequested,
                ["filter"] = verified.ElementId.ToString(), ["furnishings"] = verified.Furnishings
            };
        }
    }
}
