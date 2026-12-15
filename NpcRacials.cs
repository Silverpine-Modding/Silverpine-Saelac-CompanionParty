using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Silverpine.ModdingTools;

namespace CompanionParty;

internal static class NpcRacials
{
    // Keep newer API references inside their own methods so older Unity Mono installations can load the plugin.
    private static readonly Version ToolsVersion = typeof(ModContext).Assembly.GetName().Version;
    private static readonly bool SharedNpcApi = ToolsVersion >= new Version(1, 15);
    private static readonly bool CreatorRegistry = ToolsVersion >= new Version(1, 14);
    internal static int Revision => SharedNpcApi ? ReadRevision() : 0;
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadRevision() => RacialTraits.Revision;

    internal static IReadOnlyList<string> Selection(NeuralNPC npc)
    {
        if (!npc) return Array.Empty<string>();
        if (SharedNpcApi) return SharedSelection(npc);
        var custom = npc.GetComponent<CustomNPCHandler>();
        string name = custom ? custom.customContentName : npc.npcName.ToString();
        if (!string.IsNullOrEmpty(name) && CustomContentDefinition_NPC.loaded.TryGetValue(name, out var def) &&
            def.enabled && (custom || def.overrideExisting) && !string.IsNullOrEmpty(def.customPlayerCharacterDefinitionName) &&
            CustomContentDefinition_PlayerCharacter.loaded.TryGetValue(def.customPlayerCharacterDefinitionName, out var pc) &&
            pc.racials != null) return pc.racials;
        return Array.Empty<string>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IReadOnlyList<string> SharedSelection(NeuralNPC npc) => RacialTraits.GetNpcSelection(npc);

    internal static void AddModifiers(NeuralNPC npc, Stats stats)
    {
        if (SharedNpcApi && npc) AddRegisteredModifiers(npc, stats);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddRegisteredModifiers(NeuralNPC npc, Stats stats)
    {
        long hp = 0, energy = 0, capacity = 0, damage = 0, normal = 0, fire = 0, frost = 0;
        foreach (var trait in RacialTraits.GetForNpc(npc))
        {
            var m = trait.NpcModifiers;
            hp += m.MaxHealth; energy += m.MaxEnergy; capacity += m.CarryCapacity; damage += m.AttackDamage;
            normal += m.NormalArmor; fire += m.FireArmor; frost += m.FrostArmor;
            stats.Claws |= m.LargeClaws; stats.NightSight |= m.NightVision; stats.Glow |= m.Bioluminescence;
            stats.Slow |= m.Slow; stats.ColdSensitive |= m.ColdWeakness;
        }
        stats.MaxHP = Add(stats.MaxHP, hp);
        stats.MaxEnergy = Add(stats.MaxEnergy, energy);
        stats.Capacity = Add(stats.Capacity, capacity);
        stats.AttackDamage = Add(stats.AttackDamage, damage);
        ApplyArmor(DamageType.Normal, normal);
        ApplyArmor(DamageType.Fire, fire);
        ApplyArmor(DamageType.Frost, frost);

        void ApplyArmor(DamageType type, long delta)
        {
            if (delta != 0) stats.Armor[(int)type] = Math.Max(0, Add(stats.Armor[(int)type], delta));
        }
    }

    private static int Add(int current, long delta) => (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, current + delta));

    internal static string Describe(NeuralNPC npc)
    {
        if (SharedNpcApi) return SharedDescription(npc);
        return CreatorRegistry ? LegacyDescription(npc) : "";
    }

    internal static string VisibleDescription(NeuralNPC npc) => SharedNpcApi && npc ? Observations(npc, out _) : "";

    internal static string GroupTraits(NeuralNPC npc, out bool hasAllure)
    {
        bool traitAllure;
        string description = "";
        if (SharedNpcApi) description = Observations(npc, out traitAllure);
        else traitAllure = CreatorRegistry && LegacyAllure(npc);
        hasAllure = traitAllure || (npc.TryGetComponent<StatusEffectsTarget>(out var effects) &&
            effects.HasStatusEffectOfType<StatusEffect_Irresistible>());
        return description;
    }

    internal static string VisiblePlayerTraits(Player player) => SharedNpcApi ? PlayerObservations(player) : "";

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string PlayerObservations(Player player)
    {
        var lines = new List<string>();
        foreach (var trait in RacialTraits.GetRegistered())
            if (!string.IsNullOrWhiteSpace(trait.NpcVisibleDescription) && RacialTraits.HasTrait(player.gameObject, trait.RacialId))
                lines.Add(trait.NpcVisibleDescription.Replace("%NAME%", player.playerName));
        return string.Join(" ", lines);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Observations(NeuralNPC npc, out bool traitAllure)
    {
        traitAllure = false;
        var lines = new List<string>();
        foreach (var trait in RacialTraits.GetForNpc(npc))
        {
            traitAllure |= typeof(StatusEffect_Irresistible).IsAssignableFrom(trait.EffectType);
            if (!string.IsNullOrWhiteSpace(trait.NpcVisibleDescription))
                lines.Add(trait.NpcVisibleDescription.Replace("%NAME%", npc.GetFinalName()));
        }
        return string.Join(" ", lines);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool LegacyAllure(NeuralNPC npc)
    {
        var selected = Selection(npc);
        if (selected.Count == 0) return false;
        foreach (var trait in RacialTraits.GetRegistered())
            if (typeof(StatusEffect_Irresistible).IsAssignableFrom(trait.EffectType) &&
                selected.Contains(trait.RacialId, StringComparer.Ordinal)) return true;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string SharedDescription(NeuralNPC npc)
    {
        var lines = new List<string>();
        foreach (var trait in RacialTraits.GetForNpc(npc))
        {
            string name = npc.GetFinalName();
            lines.Add(Format(name, trait.DisplayName, trait.Description, trait.NpcDescription));
        }
        return string.Join(" ", lines);
    }

    // The 1.14 creator registry has identities and effect metadata, but predates NPC modifiers.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string LegacyDescription(NeuralNPC npc)
    {
        var selected = Selection(npc);
        if (selected.Count == 0) return "";
        var lines = new List<string>();
        foreach (var trait in RacialTraits.GetRegistered())
        {
            if (!selected.Contains(trait.RacialId, StringComparer.Ordinal)) continue;
            try
            {
                var effect = (StatusEffect)Activator.CreateInstance(trait.EffectType);
                lines.Add(Format(npc.GetFinalName(), effect.Name, effect.Description, null));
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"Unable to read {trait.RacialId} metadata: {ex.GetBaseException().Message}"); }
        }
        return string.Join(" ", lines);
    }

    private static string Format(string wearer, string trait, string description, string npcDescription)
    {
        string line = $"{wearer} has the {trait} racial trait.";
        if (!string.IsNullOrWhiteSpace(npcDescription)) return line + " " + npcDescription.Replace("%NAME%", wearer);
        return string.IsNullOrWhiteSpace(description) ? line : line + $" Its description for {wearer} reads “{description}”";
    }
}
