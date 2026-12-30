#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>CHECK-05 holds the live Insulated Tile material picker before placement.</summary>
    internal sealed class WorkshopConstruction
    {
        private readonly System.Action guard;
        private readonly JObject settings;
        private readonly int[] sites;
        private readonly Type widgetType;
        private readonly FieldInfo blueprint;
        private readonly BuildingDef def;
        private readonly PlanScreen menu;
        private ProductInfoScreen info = null!;
        private MaterialSelectionPanel panel = null!;
        private MaterialSelector selector = null!;
        private KToggle toggle = null!;
        private Tag material;
        internal Component Widget { get; private set; } = null!;
        internal Component Target { get; private set; } = null!;

        internal WorkshopConstruction(Assembly product, System.Action guard)
        {
            this.guard = guard;
            guard();
            settings = ConstructionFixture.Settings(product);
            var runtime = settings["runtime"]!;
            if ((string?)settings["settingsSource"] != "options-file" || (bool?)settings["currentSchema"] != true ||
                !JToken.DeepEquals(runtime, settings["saved"]) || (bool?)runtime["enabled"] != true ||
                (int?)runtime["lowK"] != 223 || (int?)runtime["highK"] != 318)
                throw new InvalidOperationException("Expected saved and running construction limits of 223 to 318 K.");
            widgetType = product.GetType("DeliveryTemperatureLimit.TemperatureLimitWidget", true)!;
            blueprint = AccessTools.Field(product.GetType("DeliveryTemperatureLimit.ConstructionMaterialTemperatureLimit", true),
                "currentBlueprintTemperatureLimit");
            def = Assets.GetBuildingDef(InsulationTileConfig.ID);
            menu = PlanScreen.Instance;
            sites = SiteIds();
        }

        private static int[] SiteIds() => UnityEngine.Object.FindObjectsByType<Constructable>(FindObjectsSortMode.InstanceID)
            .Select(site => site.GetInstanceID()).ToArray();

        private void RequireSandbox()
        {
            guard();
            if (SaveGame.Instance == null || !SaveGame.Instance.sandboxEnabled || ClusterManager.Instance.activeWorldId != 0 ||
                menu == null || menu != PlanScreen.Instance || def == null || def.PrefabID != InsulationTileConfig.ID)
                throw new InvalidOperationException("Expected the original Blueprints sandbox and build menu.");
        }

        private bool Buildable() => Db.Get().TechItems.IsTechItemComplete(def.PrefabID) &&
            menu.GetBuildableState(def) == PlanScreen.RequirementsState.Complete;

        private void RequireMenu()
        {
            RequireSandbox();
            if (!Buildable() || info == null || info != menu.ProductInfoScreen ||
                !info.isActiveAndEnabled || info.currentDef != def || panel == null || panel != info.materialSelectionPanel ||
                !panel.isActiveAndEnabled || !ReferenceEquals(AccessTools.Field(typeof(MaterialSelectionPanel), "activeRecipe")
                    .GetValue(panel), def.CraftRecipe))
                throw new InvalidOperationException("The native Insulated Tile material menu changed.");
        }

        private static float Available(Tag tag) => ClusterManager.Instance.activeWorld.worldInventory.GetAmount(tag, false);

        private static IEnumerable<Pickupable> LooseSupply(Tag tag)
        {
            var id = ElementLoader.GetElementID(tag);
            foreach (var item in Components.Pickupables.Items)
            {
                if (item == null || item.storage != null || !item.gameObject.activeInHierarchy ||
                    item.PrimaryElement == null || item.PrimaryElement.Element.id != id ||
                    !StorageBinFixture.InWorld(item.gameObject, 0, out _)) continue;
                yield return item;
            }
        }

        private static bool HasSupply(Tag tag)
        {
            var registered = ClusterManager.Instance.activeWorld.worldInventory.GetPickupables(tag, false);
            return registered != null && Available(tag) >= 400 && LooseSupply(tag).Any(item =>
                registered.Contains(item) && item.IsReachable() && item.UnreservedFetchAmount >= 400);
        }

        private static string SupplyStatus(Tag tag)
        {
            var inventory = ClusterManager.Instance.activeWorld.worldInventory;
            var registered = inventory.GetPickupables(tag, false);
            var loose = LooseSupply(tag).ToArray();
            return $"{tag.Name} loose={loose.Length} looseKg={loose.Sum(item => item.PrimaryElement.Mass)} " +
                $"reservedKg={loose.Sum(item => item.ReservedAmount)} registered={loose.Count(item => registered?.Contains(item) == true)} " +
                $"reachable={loose.Count(item => item.IsReachable())} proberReachable={loose.Count(item => inventory.IsReachable(item))} " +
                $"availableKg={Available(tag)} relatedAvailableKg={inventory.GetAmount(tag, true)}";
        }

        private static void Stage(string name) =>
            UnityEngine.Debug.Log("[ONI Player Tests] Media construction " + name);

        internal IEnumerable<int> Open()
        {
            Stage("research");
            RequireSandbox();
            if (panel != null) throw new InvalidOperationException("Construction menu already opened.");
            var tech = Db.Get().TechItems.GetTechFromItemID(def.PrefabID);
            if (tech == null || tech.Id != "TemperatureModulation")
                throw new InvalidOperationException("Unexpected Insulated Tile research.");
            var research = Research.Instance.GetOrAdd(tech);
            if (!ReferenceEquals(research.tech, tech)) throw new InvalidOperationException("Research identity changed.");
            if (!research.IsComplete())
            {
                research.Purchased();
                Game.Instance.Trigger((int)GameHashes.ResearchComplete, tech);
            }

            Stage("supply");
            RequireSandbox();
            var ceramic = ElementLoader.FindElementByHash(SimHashes.Ceramic).tag;
            var rock = ElementLoader.FindElementByHash(SimHashes.IgneousRock).tag;
            // A paused load can precede the duplicants' first scheduled navigation probe.
            int probes = 0;
            foreach (var worker in Components.LiveMinionIdentities.Items)
            {
                if (worker == null || !StorageBinFixture.InWorld(worker.gameObject, 0, out _)) continue;
                var navigator = worker.GetComponent<Navigator>();
                if (navigator == null || !navigator.isActiveAndEnabled || !navigator.reportOccupation) continue;
                navigator.UpdateProbe(true);
                probes++;
            }
            for (int frame = 0; ; frame++)
            {
                RequireSandbox();
                foreach (var item in LooseSupply(ceramic).Concat(LooseSupply(rock)))
                    item.GetSMI<ReachabilityMonitor.Instance>()?.UpdateReachability();
                if (HasSupply(ceramic)) { material = ceramic; break; }
                if (HasSupply(rock)) { material = rock; break; }
                if (frame == 120)
                {
                    Stage($"supply-timeout probes={probes} {SupplyStatus(ceramic)} {SupplyStatus(rock)}");
                    throw new InvalidOperationException("No loose 400 kg supply in the world inventory.");
                }
                yield return 0;
            }
            if (!DiscoveredResources.Instance.IsDiscovered(material)) DiscoveredResources.Instance.Discover(material);

            // ScreenUpdate refreshes ten building definitions at a time, even while paused.
            Stage("buildable");
            for (int frame = 0; ; frame++)
            {
                RequireSandbox();
                if (Buildable() && DiscoveredResources.Instance.IsDiscovered(material)) break;
                if (frame == 120) throw new InvalidOperationException("Insulated Tile did not become buildable.");
                yield return 0;
            }
            Stage("selector");
            menu.CopyBuildingOrder(def, "DEFAULT_FACADE");
            info = menu.ProductInfoScreen;
            panel = info.materialSelectionPanel;
            Stage("menu-validation");
            RequireMenu();
            Stage("selector-discovery");
            selector = panel.GetComponentsInChildren<MaterialSelector>(false).Single();
            Stage("first-toggle");
            if (!selector.isActiveAndEnabled || !selector.ElementToggles.TryGetValue(material, out var candidate) ||
                candidate == null || !candidate.isActiveAndEnabled || !HasSupply(material))
                throw new InvalidOperationException("Need 400 kg of selectable Ceramic or Igneous Rock.");
            toggle = candidate;
            Stage("selection");
            panel.ForceSelectPrimaryTag(material);
            Widget = panel.GetComponent(widgetType);
            // The product can own its shared blueprint target on a different build panel.
            Target = (Component)blueprint.GetValue(null)!;
            Stage("selection-validation");
            Check();
            yield return 0;
            Facts();
            Stage("ready");
        }

        internal void Check()
        {
            RequireMenu();
            if (selector == null || !selector.isActiveAndEnabled || !selector.transform.IsChildOf(panel.transform) ||
                toggle == null || !toggle.isActiveAndEnabled || !selector.ElementToggles.TryGetValue(material, out var current) ||
                current != toggle || !ReferenceEquals(AccessTools.Field(typeof(MaterialSelector), "selectedToggle").GetValue(selector), toggle) ||
                selector.CurrentSelectedElement != material || panel.CurrentSelectedElement != material ||
                !panel.AllSelectorsSelected() || !(Available(material) >= 400))
                throw new InvalidOperationException("The selected construction material changed or became unavailable.");
            var selected = panel.GetSelectedElementAsList;
            var recipe = def.CraftRecipe.GetAllIngredients(selected);
            if (selected.Count != 1 || selected[0] != material || recipe.Length != 1 ||
                recipe[0].tag != material || recipe[0].amount != 400)
                throw new InvalidOperationException("Expected the native 400 kg Insulated Tile recipe.");
            if (Widget == null || !Widget.gameObject.activeInHierarchy || Widget != panel.GetComponent(widgetType) ||
                Target == null || !ReferenceEquals(blueprint.GetValue(null), Target) ||
                !ReferenceEquals(AccessTools.Field(widgetType, "target").GetValue(Widget), Target))
                throw new InvalidOperationException("The build menu lost its live blueprint temperature editor.");
        }

        internal JObject Facts()
        {
            Check();
            var current = SiteIds();
            if (!sites.SequenceEqual(current))
                throw new InvalidOperationException("The construction site inventory changed during the pre-placement view.");
            return new JObject
            {
                ["settings"] = settings.DeepClone(), ["selectedBlueprint"] = def.PrefabID,
                ["selectedTag"] = material.Name, ["recipeKg"] = 400, ["availableKg"] = Available(material),
                ["widgetId"] = Widget.GetInstanceID(), ["targetId"] = Target.GetInstanceID(),
                ["siteIdsBefore"] = JArray.FromObject(sites), ["siteIdsNow"] = JArray.FromObject(current)
            };
        }
    }
}
