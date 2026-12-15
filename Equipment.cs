using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;
using Charm = ItemComponent_Enchantment.EnchantmentType;

namespace CompanionParty;

internal static class Fields
{
    private static readonly Dictionary<(Type, string), FieldInfo> Cache = new();
    internal static T Read<T>(object target, string name, T fallback = default)
    {
        if (target == null) return fallback;
        var key = (target.GetType(), name);
        if (!Cache.TryGetValue(key, out var field)) Cache[key] = field = AccessTools.Field(key.Item1, name);
        return field?.GetValue(target) is T value ? value : fallback;
    }
}

internal static class GearMods
{
    internal const string Loader = "renegadex.silverpine.customitemloader";
    internal const string Expansion = "renegadex.silverpine.attributeexpansion";
    internal const string Revealing = "renegadex.silverpine.revealing";
    private static MethodInfo findItem, findSlot, allSlots, getModifier;
    private static MethodInfo findAppearance, isUnderTop, isUnderWaist;
    private static MethodInfo inheritedVisual, remapPreviewMaterials;
    private static IDictionary customModels;
    private static PropertyInfo slotId;
    private static IDictionary basics;
    internal static bool Expanded;
    internal static void Init()
    {
        Expanded = Chainloader.PluginInfos.ContainsKey(Expansion);
        if (Chainloader.PluginInfos.TryGetValue(Revealing, out var appearance))
        {
            var type = appearance.Instance.GetType().Assembly.GetType("SilverpineMods.Revealing.RevealingRuntime");
            if (type != null)
            {
                findAppearance = AccessTools.Method(type, "TryGet");
                isUnderTop = AccessTools.Method(type, "IsUnderTop");
                isUnderWaist = AccessTools.Method(type, "IsUnderWaist");
            }
        }
        if (!Chainloader.PluginInfos.TryGetValue(Loader, out var info)) return;
        var dll = info.Instance.GetType().Assembly;
        Type LoaderType(string name) => dll.GetType("SilverpineMods.CustomItemLoader." + name);
        inheritedVisual = AccessTools.DeclaredMethod(info.Instance.GetType(), "TryGetInheritedVisualSource");
        var spin = LoaderType("CustomGlbInventorySpin");
        if (spin != null) customModels = AccessTools.Field(spin, "Definitions")?.GetValue(null) as IDictionary;
        var renderer = LoaderType("GlbThumbnailRenderer");
        if (renderer != null) remapPreviewMaterials = AccessTools.DeclaredMethod(renderer, "RemapMaterials");
        var registry = LoaderType("CustomEquipmentSlotRegistry");
        findItem = LoaderType("CustomItemApi")?.GetMethod("TryGetItem");
        findSlot = registry?.GetMethods().FirstOrDefault(m => m.Name == "TryGetSlot" && m.GetParameters()[0].ParameterType == typeof(int));
        slotId = LoaderType("CustomEquipmentSlotInfo")?.GetProperty("Id");
        allSlots = registry?.GetMethod("GetSlots");
        getModifier = LoaderType("CustomAttributeModifierApi")?.GetMethod("GetModifier");
        basics = AccessTools.Field(info.Instance.GetType(), "AttributeModifiers")?.GetValue(null) as IDictionary;
    }
    internal static Item PreviewSource(Item item)
    {
        if (inheritedVisual == null || !item.spriteName.StartsWith("custom:", StringComparison.OrdinalIgnoreCase)) return item;
        var visited = new HashSet<Item>();
        object[] args = { item, null };
        while (visited.Add(item) && inheritedVisual.Invoke(null, args) is true && args[1] is Item parent)
        {
            item = parent;
            args[0] = item;
        }
        return item;
    }
    internal static string PreviewModel(string key, out Vector3 rotation, out float zoom)
    {
        rotation = Vector3.zero; zoom = 1;
        if (customModels?[key] is not object model) return null;
        var settings = AccessTools.Property(model.GetType(), "Settings")?.GetValue(model);
        if (settings != null)
        {
            if (AccessTools.Property(settings.GetType(), "Rotation")?.GetValue(settings) is Vector3 angle) rotation = angle;
            zoom = Fields.Read(settings, "zoom", 1f);
        }
        return AccessTools.Property(model.GetType(), "ModelPath")?.GetValue(model) as string;
    }
    internal static void ApplyPreviewMaterials(GLTFast.GltfImport model, Renderer[] renderers, List<UnityEngine.Object> temporary) =>
        remapPreviewMaterials?.Invoke(null, new object[] { model, renderers, temporary });
    internal static bool Available(string sprite, int slot)
    {
        if (sprite?.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) == true &&
            !(findItem?.Invoke(null, new object[] { sprite, null }) is true)) return false;
        return slot <= 7 || findSlot?.Invoke(null, new object[] { slot, null }) is true;
    }
    internal static Dictionary<int, string> Slots()
    {
        var slots = Enum.GetValues(typeof(EquipmentSlotType)).Cast<EquipmentSlotType>()
            .Where(s => (int)s > 0).ToDictionary(s => (int)s, s => s.ToString());
        if (allSlots?.Invoke(null, null) is IEnumerable list)
            foreach (object slot in list)
                slots[(int)slot.GetType().GetProperty("NumericValue").GetValue(slot)] =
                    (string)slot.GetType().GetProperty("DisplayName").GetValue(slot);
        return slots;
    }
    internal static object Basic(Item i) => i.spriteName == null ? null : basics?[i.spriteName];
    private static object Appearance(Item item)
    {
        if (findAppearance == null || item == null) return null;
        object[] args = { item, null };
        return findAppearance.Invoke(null, args) is true ? args[1] : null;
    }

    internal static BodyCoverage NativeCoverage(PackEntry entry) =>
        OuterCoverage((EquipmentSlotType)entry.Slot, entry.Item) | UnderLayerArea((EquipmentSlotType)entry.Slot);

    private static BodyCoverage OuterCoverage(EquipmentSlotType slot, Item item)
    {
        var covered = item?.GetItemComponent<ItemComponent_Accessory>()?.coveredSlots;
        BodyCoverage result = BodyCoverage.None;
        if (slot == EquipmentSlotType.Chest || covered?.Contains(EquipmentSlotType.Chest) == true) result |= BodyCoverage.Chest;
        if (slot == EquipmentSlotType.Legs || covered?.Contains(EquipmentSlotType.Legs) == true) result |= BodyCoverage.Waist;
        return result;
    }

    private static BodyCoverage UnderLayerArea(EquipmentSlotType slot)
    {
        if ((int)slot <= (int)EquipmentSlotType.Neck || findSlot == null) return BodyCoverage.None;
        object[] args = { (int)slot, null };
        if (findSlot.Invoke(null, args) is not true) return BodyCoverage.None;
        return (slotId?.GetValue(args[1]) as string) switch
        {
            "silverpine.equipslots.under-top" => BodyCoverage.Chest,
            "silverpine.equipslots.under-waist" => BodyCoverage.Waist,
            _ => BodyCoverage.None
        };
    }

    internal static bool IsLayerVisible(EquipmentSlotType slot, IEnumerable<KeyValuePair<EquipmentSlotType, Item>> worn)
    {
        var area = UnderLayerArea(slot);
        if (area == BodyCoverage.None) return true;
        return !worn.Any(pair => pair.Value != null && UnderLayerArea(pair.Key) == BodyCoverage.None &&
            (Coverage(pair.Value, OuterCoverage(pair.Key, pair.Value)) & area) != 0);
    }

    internal static BodyCoverage Coverage(Item item, BodyCoverage native)
    {
        object settings = Appearance(item);
        if (settings == null) return native;
        return (Fields.Read<bool>(settings, "FullyCoversChest") ? BodyCoverage.Chest : BodyCoverage.None) |
            (Fields.Read<bool>(settings, "FullyCoversWaist") ? BodyCoverage.Waist : BodyCoverage.None);
    }

    internal static string VisibleDetail(Item item, EquipmentSlotType equippedSlot, Func<EquipmentSlotType, Item> worn)
    {
        object own = Appearance(item);
        if (own == null || Fields.Read<bool>(own, "FullyCoversChest") || Fields.Read<bool>(own, "FullyCoversWaist")) return null;
        // Revealing shows an under-layer's authored detail only through a configured outer garment.
        object[] slot = { equippedSlot };
        if (isUnderTop?.Invoke(null, slot) is true && !OuterShows(EquipmentSlotType.Chest, "FullyCoversChest")) return null;
        if (isUnderWaist?.Invoke(null, slot) is true && !OuterShows(EquipmentSlotType.Legs, "FullyCoversWaist")) return null;
        return Fields.Read<string>(own, "Description");

        bool OuterShows(EquipmentSlotType outerSlot, string covers)
        {
            var outer = Appearance(worn(outerSlot));
            return outer != null && !Fields.Read<bool>(outer, covers, true);
        }
    }
    internal static float Extra(Item item, string field) =>
        Expanded && getModifier != null && item.spriteName.StartsWith("custom:", StringComparison.OrdinalIgnoreCase)
            ? (float)getModifier.Invoke(null, new object[] { item, field }) : 0;
}

internal sealed class Stats
{
    internal int MaxHP = 100, MaxEnergy = 100, Capacity = 40, AttackDamage;
    internal readonly int[] Armor = new int[4];
    internal float Crit, Parry, Reflect, Potency = 1, Sell, Social, Preserve, Regen, Speed;
    internal bool Claws, NightSight, Glow, Slow, ColdSensitive;
    internal int Consumption;
    internal float Knowledge, CustomPotency;
    private int racialRevision;
    private static readonly MethodInfo ArmorValues = AccessTools.Method(typeof(ItemComponent_Clothing), "GetArmorValues");
    internal static Stats Read(Companion person)
    {
        int turn = WorldInfoManager.Instance ? WorldInfoManager.Instance.TotalTurnCount : -1;
        int revision = NpcRacials.Revision;
        if (person.CachedStats != null && person.StatsTurn == turn && person.CachedStats.racialRevision == revision)
            return person.CachedStats;
        var result = new Stats { racialRevision = revision };
        foreach (var racial in NpcRacials.Selection(person.Actor).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(racial) || racial.StartsWith("modtools.racial:", StringComparison.Ordinal)) continue;
            switch (racial.Replace("Racial_", "").Replace("_", "").Replace(" ", "").ToLowerInvariant())
            {
                case "hollowbones": result.MaxHP -= 15; break;
                case "thickskin": result.Armor[(int)DamageType.Normal]++; break;
                case "fur": result.Armor[(int)DamageType.Frost]++; break;
                case "largeclaws": result.Claws = true; break;
                case "nightvision": result.NightSight = true; break;
                case "bioluminescence": result.Glow = true; break;
                case "slow": result.Slow = true; break;
                case "coldweakness": result.ColdSensitive = true; break;
            }
        }
        foreach (var entry in person.Worn) result.Add(entry.Item);
        if (person.Recruited)
            foreach (var benefit in person.SkillBonuses) result.Add(benefit);
        NpcRacials.AddModifiers(person.Actor, result);
        result.MaxHP = Math.Max(1, result.MaxHP);
        result.MaxEnergy = Math.Max(1, result.MaxEnergy);
        result.Capacity = Math.Max(1, result.Capacity);
        if (GearMods.Expanded)
            for (int i = 0; i < 4; i++) result.Armor[i] = Mathf.Clamp(result.Armor[i], 0, 254);
        person.StatsTurn = turn;
        person.CachedStats = result;
        return result;
    }
    private void Add(PartySkillBonuses benefit)
    {
        MaxHP = Points(MaxHP, benefit.MaxHealth);
        MaxEnergy = Points(MaxEnergy, benefit.MaxEnergy);
        Capacity = Points(Capacity, benefit.CarryCapacity);
        AttackDamage = Points(AttackDamage, benefit.AttackDamage);
        Armor[(int)DamageType.Normal] = Points(Armor[(int)DamageType.Normal], benefit.NormalArmor);
        Armor[(int)DamageType.Fire] = Points(Armor[(int)DamageType.Fire], benefit.FireArmor);
        Armor[(int)DamageType.Frost] = Points(Armor[(int)DamageType.Frost], benefit.FrostArmor);
        Crit += Mathf.Clamp01(Positive(benefit.MeleeCriticalChance));
        Parry += Mathf.Clamp01(Positive(benefit.MeleeParryChance));
        Speed += Mathf.Clamp01(Positive(benefit.ExtraStepChance));
        Preserve += Mathf.Clamp01(Positive(benefit.DurabilityPreservationChance));
        Regen += Positive(benefit.HealthRegenerationPerTurn);
        Potency += Positive(benefit.PotionPotencyBonus);
    }
    private static int Points(int current, int bonus) => (int)Math.Min(int.MaxValue, (long)current + Math.Max(0, bonus));
    private static float Positive(float bonus) => float.IsNaN(bonus) || float.IsInfinity(bonus) ? 0 : Math.Max(0, bonus);
    internal void Add(Item item)
    {
        foreach (var clothing in item.GetItemComponents<ItemComponent_Clothing>())
            foreach (var armor in (Dictionary<DamageType, int>)ArmorValues.Invoke(clothing, null))
                Armor[(int)armor.Key] += Mathf.RoundToInt(armor.Value * (1 + .3f * (int)clothing.Quality));
        var basic = GearMods.Basic(item);
        MaxHP += Fields.Read<int>(basic, "maxHealth");
        MaxEnergy += Fields.Read<int>(basic, "maxEnergy");
        Capacity += Fields.Read<int>(basic, "carryCapacity");
        Armor[0] += Fields.Read<int>(basic, "normalArmor");
        Armor[2] += Fields.Read<int>(basic, "fireArmor");
        Armor[3] += Fields.Read<int>(basic, "frostArmor");
        foreach (var effect in item.GetItemComponents<ItemComponent_Enchantment>())
        {
            switch (effect.enchantmentType)
            {
                case Charm.Vitality: MaxHP += 10; break;
                case Charm.Warding: for (int i = 0; i < 4; i++) Armor[i]++; break;
                case Charm.Protection: Armor[2] += 3; Armor[3] += 3; break;
                case Charm.Effortlessness: Capacity += 10; break;
                case Charm.Invigoration: MaxEnergy += 15; break;
                case Charm.Precision: Crit += .05f; break;
                case Charm.Daring: Parry += .1f; break;
                case Charm.Reflection: Reflect += .1f; break;
                case Charm.Knowledge: Knowledge += .5f; break;
                case Charm.Charming: Social += .1f; Sell += .1f; break;
                case Charm.Regeneration: Regen += .04f; break;
                case Charm.Consumption: Consumption++; break;
                    // Unbreaking is evaluated by the item's native durability setter.
            }
        }
        Crit += GearMods.Extra(item, "criticalStrikeChance");
        Parry += GearMods.Extra(item, "parryChance");
        Reflect += GearMods.Extra(item, "reflectionChance");
        CustomPotency += GearMods.Extra(item, "potionPotencyMultiplier");
        Potency = (1 + Knowledge) * Mathf.Max(0, 1 + CustomPotency);
        Sell += GearMods.Extra(item, "sellPriceMultiplier");
        Social += GearMods.Extra(item, "relationshipBonusChance");
        Preserve += GearMods.Extra(item, "durabilityPreservationChance");
        Regen += GearMods.Extra(item, "healthRegenerationPerTurn");
        Speed += GearMods.Extra(item, "speedBonus");
    }
    internal IEnumerable<(string Label, string Value)> Attributes()
    {
        yield return ("Max HP", MaxHP.ToString());
        yield return ("Max energy", MaxEnergy.ToString());
        yield return ("Carry capacity", Capacity.ToString());
        yield return ("Armor", Armor[0].ToString());
        yield return ("Fire armor", Armor[2].ToString());
        yield return ("Frost armor", Armor[3].ToString());
        yield return ("Attack damage", AttackDamage.ToString("+0;-0;0"));
        yield return ("Critical chance bonus", Crit.ToString("P0"));
        yield return ("Parry", Parry.ToString("P0"));
        yield return ("Reflect", Reflect.ToString("P0"));
        yield return ("Potion potency", Potency.ToString("P0"));
        yield return ("HP per turn", Regen.ToString("0.##"));
        yield return ("Extra step", Speed.ToString("P0"));
        yield return ("Preserve gear", Preserve.ToString("P0"));
        yield return ("Sales", Sell.ToString("+0%;-0%;0%"));
        yield return ("Rapport", Social.ToString("P0"));
    }
}
