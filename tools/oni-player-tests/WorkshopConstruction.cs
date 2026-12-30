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

        private void RequireMenu()
        {
            guard();
            if (ClusterManager.Instance.activeWorldId != 0 || menu == null || menu != PlanScreen.Instance ||
                def == null || def.PrefabID != InsulationTileConfig.ID || info == null || info != menu.ProductInfoScreen ||
                !info.isActiveAndEnabled || info.currentDef != def || panel == null || panel != info.materialSelectionPanel ||
                !panel.isActiveAndEnabled || !ReferenceEquals(AccessTools.Field(typeof(MaterialSelectionPanel), "activeRecipe")
                    .GetValue(panel), def.CraftRecipe))
                throw new InvalidOperationException("The native Insulated Tile material menu changed.");
        }

        private static float Available(Tag tag) => ClusterManager.Instance.activeWorld.worldInventory.GetAmount(tag, true);

        internal IEnumerable<int> Open()
        {
            guard();
            if (ClusterManager.Instance.activeWorldId != 0 || menu == null || menu != PlanScreen.Instance || def == null || panel != null)
                throw new InvalidOperationException("Expected the original Blueprints build menu.");
            menu.CopyBuildingOrder(def, "DEFAULT_FACADE");
            info = menu.ProductInfoScreen;
            panel = info.materialSelectionPanel;
            RequireMenu();
            selector = panel.GetComponentsInChildren<MaterialSelector>(false).Single();
            foreach (var hash in new[] { SimHashes.Ceramic, SimHashes.IgneousRock })
            {
                var tag = ElementLoader.FindElementByHash(hash).tag;
                if (!selector.ElementToggles.TryGetValue(tag, out var candidate) || candidate == null ||
                    !candidate.isActiveAndEnabled || !(Available(tag) >= 400)) continue;
                material = tag;
                toggle = candidate;
                break;
            }
            if (toggle == null) throw new InvalidOperationException("Need 400 kg of selectable Ceramic or Igneous Rock.");
            panel.ForceSelectPrimaryTag(material);
            Widget = panel.GetComponent(widgetType);
            // The product can own its shared blueprint target on a different build panel.
            Target = (Component)blueprint.GetValue(null)!;
            Check();
            yield return 0;
            Facts();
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
