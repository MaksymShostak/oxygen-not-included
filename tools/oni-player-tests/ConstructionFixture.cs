#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Prepare two small ceramic controls and place one real 400 kg Insulated Tile blueprint. ONI owns all supply jobs.</summary>
    internal sealed class ConstructionFixture
    {
        private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly Type limitType;
        private readonly int world, cell;
        internal readonly JObject Facts = new JObject();
        internal Storage Storage { get; private set; } = null!;
        internal Constructable Site { get; private set; } = null!;
        internal bool Enabled { get; }
        internal bool FetchComplete { get; private set; }

        internal ConstructionFixture(Assembly product, JObject plan)
        {
            limitType = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            world = (int)plan["world"]!; cell = (int)plan["cell"]!; Enabled = (bool)plan["enabled"]!;
        }

        internal static JObject Settings(Assembly product)
        {
            var type = product.GetType("DeliveryTemperatureLimit.DeliveryTemperatureLimitOptions", true);
            var runtime = type.GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
            var storeType = product.GetType("DeliveryTemperatureLimit.DeliveryTemperatureOptionsStore", true);
            var store = storeType.GetConstructor(Internal, null, new[] { typeof(string) }, null)!.Invoke(new object?[] { null });
            var snap = storeType.GetMethod("Read", Internal)!.Invoke(store, null);
            bool legacy = (bool)snap!.GetType().GetProperty("IsLegacy", Internal)!.GetValue(snap);
            var units = product.GetType("DeliveryTemperatureLimit.OptionsTemperatureUnits", true).GetProperty("Current", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
            var saved = storeType.GetMethod("Values", Internal)!.Invoke(store, new[] { snap, units });
            JObject Describe(object o) => new JObject { ["enabled"] = (bool)type.GetProperty("UnderConstructionLimit")!.GetValue(o),
                ["lowK"] = (int)type.GetProperty("MinConstructionTemperature")!.GetValue(o), ["highK"] = (int)type.GetProperty("MaxConstructionTemperature")!.GetValue(o) };
            bool present = snap.GetType().GetProperty("Bytes", Internal)!.GetValue(snap) != null;
            return new JObject { ["runtime"] = Describe(runtime!), ["saved"] = Describe(saved!), ["currentSchema"] = !legacy,
                ["settingsSource"] = present ? "options-file" : "product-defaults" };
        }

        internal bool MatchesStartup(JObject settings) => (bool)settings["currentSchema"]! && JToken.DeepEquals(settings["runtime"], settings["saved"]) &&
            (bool)settings["runtime"]!["enabled"]! == Enabled && (int)settings["runtime"]!["lowK"]! == 223 && (int)settings["runtime"]!["highK"]! == 318;

        internal void Place(JObject plan, Assembly product, JObject startup)
        {
            var current = Settings(product); Facts["settings"] = current;
            if (!MatchesStartup(startup) || !JToken.DeepEquals(startup, current)) throw new InvalidOperationException("The selected startup option changed or requires a restart.");
            var def = Assets.GetBuildingDef(InsulationTileConfig.ID);
            if (world != ClusterManager.Instance.activeWorldId || def == null || !StorageTileFixture.CanPlace(def, cell, world, InsulationTileConfig.ID))
                throw new InvalidOperationException("The Insulated Tile blueprint cannot be placed without replacing an object at the selected cell.");
            var ceramic = ElementLoader.FindElementByHash(SimHashes.Ceramic);
            var materials = new List<Tag> { ceramic.tag };
            var recipe = def.CraftRecipe.GetAllIngredients(materials);
            if (recipe.Length != 1 || recipe[0].tag != ceramic.tag || recipe[0].amount != 400 ||
                def.MaterialCategory.Length != 1 || !ceramic.HasTag(new Tag(def.MaterialCategory[0])))
                throw new InvalidOperationException("The native Insulated Tile recipe does not select 400 kg of Ceramic.");
            var workers = Components.LiveMinionIdentities.Items.Where(w => w != null && StorageBinFixture.InWorld(w.gameObject, world, out _))
                .Select(w => w.GetComponent<KPrefabID>().InstanceID).OrderBy(id => id).ToArray();
            if (workers.Length == 0) throw new InvalidOperationException("No living Duplicant in the fixture world.");
            Facts["workers"] = JArray.FromObject(workers);
            var menu = PlanScreen.Instance ?? throw new InvalidOperationException("The build menu is unavailable.");
            // This native entry opens the right category and instantiates the facade and material panels before configuration.
            menu.CopyBuildingOrder(def, "DEFAULT_FACADE");
            if (menu.ProductInfoScreen?.currentDef != def || menu.ProductInfoScreen.materialSelectionPanel == null)
                throw new InvalidOperationException("The build menu did not select the Insulated Tile material panel.");
            Facts["selectedBlueprint"] = menu.ProductInfoScreen.currentDef.PrefabID;
            var sources = new[] { "cold", "middle", "hot" }.Select(role => FixtureCeramicPile.Find((int)plan[role + "Id"]!, (int)plan[role + "Cell"]!, world)).ToArray();
            for (int i = 0; i < sources.Length; i++)
            {
                var e = sources[i].GetComponent<PrimaryElement>();
                if (e.Mass != 1000 || sources[i].ReservedAmount != 0 || sources[i].UnreservedFetchAmount != 1000 ||
                    (i == 2 ? e.Temperature < 318 : e.Temperature < 223 || e.Temperature >= 318))
                    throw new InvalidOperationException("The three loose ceramic controls no longer match their measured masses, reservations or temperatures.");
            }
            var observations = new JArray(); Facts["piles"] = observations;
            for (int i = 0; i < sources.Length; i++)
            {
                var receipt = new JObject(); observations.Add(receipt);
                FixtureCeramicPile.Prepare(sources[i], world, 1000, i == 2 ? (float?)null : 100f, receipt);
            }
            var built = def.TryPlace(def.BuildingPreview, Grid.CellToPosCBC(cell, Grid.SceneLayer.Building), Orientation.Neutral, materials);
            Site = built == null ? null! : built.GetComponent<Constructable>();
            if (Site == null || built!.GetComponent<BuildingUnderConstruction>()?.Def != def ||
                !StorageBinFixture.InWorld(built, world, out int actual) || actual != cell)
                throw new InvalidOperationException("TryPlace did not return the designated construction site.");
            Storage = Site.GetComponent<Storage>() ?? throw new InvalidOperationException("The construction site has no native storage.");
            Facts["nativeTryPlace"] = true;
            ObserveSite();
        }

        internal JObject ObserveSite()
        {
            if (Site == null) return new JObject { ["constructable"] = false };
            var building = Site.GetComponent<BuildingUnderConstruction>();
            var type = Site.gameObject.GetComponent(limitType);
            var selected = Site.SelectedElementsTags;
            var ingredients = selected == null ? null : Site.Recipe.GetAllIngredients(selected);
            int position = Grid.PosToCell(Site.gameObject), id = Site.GetComponent<KPrefabID>().InstanceID;
            var priority = Site.GetComponent<Prioritizable>().GetMasterPriority();
            var facts = new JObject { ["constructable"] = building != null, ["definition"] = building?.Def?.PrefabID,
                ["siteId"] = id, ["cell"] = position, ["world"] = (int)Grid.WorldIdx[position], ["priority"] = new JArray((int)priority.priority_class, priority.priority_value),
                ["selectedTag"] = selected?.Count == 1 ? selected[0].Name : null,
                ["recipeKg"] = ingredients?.Length == 1 && ingredients[0].tag == selected![0] ? ingredients[0].amount : 0,
                ["lowK"] = type == null ? 0 : (int)limitType.GetProperty("LowLimit")!.GetValue(type),
                ["highK"] = type == null ? 0 : (int)limitType.GetProperty("HighLimit")!.GetValue(type) };
            if (id >= 0 && Facts["site"] == null) Facts["site"] = facts.DeepClone();
            return facts;
        }

        internal void OnFetchComplete(Constructable actual)
        {
            if (actual != Site) return;
            FetchComplete = true;
            Facts["fetchListCompleteTime"] = GameClock.Instance.GetTimeAsDouble();
        }

        internal bool IsEffective(JObject site) => (bool?)site["constructable"] == true && (int?)site["siteId"] >= 0 &&
            (int?)site["world"] == world && (int?)site["cell"] == cell && (string?)site["selectedTag"] == "Ceramic" &&
            (float?)site["recipeKg"] == 400 && (int?)site["highK"] == (Enabled ? 318 : 0) && (!Enabled || (int?)site["lowK"] == 223);
    }
}
