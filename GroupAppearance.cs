using System;
using System.Collections.Generic;
using System.Linq;

namespace CompanionParty;

internal static class GroupAppearance
{
    internal static string Append(NeuralNPC speaker, string scene)
    {
        var participants = NeuralNPC.multiDialogParticipants;
        if (participants == null || !participants.Contains(speaker) || !participants.Any(n => n && n != speaker))
            return scene;

        var rows = new List<string>();
        string speakerName = speaker.GetFinalName();
        foreach (var npc in participants.Distinct())
        {
            if (!npc || npc == speaker || !speaker.CanSeeTransform(npc.transform)) continue;
            string name = npc.GetFinalName();
            string outfit = Plugin.EquipmentInDialogue.Value && State.Find(npc, out var wearer)
                ? EquipmentKnowledge.Describe(wearer, observed: true, compact: true) : "";
            string traits = NpcRacials.GroupTraits(npc, out bool hasAllure);
            if (hasAllure) scene += $"\nFor some reason, {speakerName} finds {name} irresistible.";
            AddRow(name, npc.species, outfit, PhysicalTraits(name, NpcRacials.Selection(npc)), traits);
        }
        var player = Player.Instance;
        if (player && !string.IsNullOrWhiteSpace(player.playerName) && !player.IsInvisible() && speaker.CanSeeTransform(player.transform))
        {
            var nativeTraits = player.statusEffectsTarget?.statusEffects
                .Where(e => e != null && e.GetType().Assembly == typeof(Player).Assembly)
                .Select(e => e.GetType().Name).Where(n => n.StartsWith("Racial_", StringComparison.Ordinal));
            AddRow(player.playerName, "player", PlayerOutfit(player), PhysicalTraits(player.playerName, nativeTraits),
                NpcRacials.VisiblePlayerTraits(player));
        }
        if (rows.Count == 0) return scene;
        string cue = $"When it fits the exchange, let a specific garment or noticeable trait inform {speakerName}'s words or actions.";
        return scene + $"\n\nPeople {speakerName} can see in this conversation\n" + string.Join("\n", rows) + "\n" + cue;

        void AddRow(string name, string qualifier, params string[] facts)
        {
            string detail = string.Join(" ", facts.Where(s => !string.IsNullOrWhiteSpace(s)))
                .Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
            if (detail.Length == 0 && string.IsNullOrWhiteSpace(qualifier)) return;
            string who = string.IsNullOrWhiteSpace(qualifier) ? name : $"{name} ({qualifier})";
            rows.Add(detail.Length == 0 ? "- " + who : $"- {who} — {detail}");
        }
    }

    private static string PhysicalTraits(string name, IEnumerable<string> traits)
    {
        if (traits == null) return "";
        var features = new List<string>();
        foreach (var id in traits)
        {
            string feature = id?.Replace("Racial_", "").Replace("_", "").Replace(" ", "").ToLowerInvariant() switch
            {
                "fur" => "fur",
                "largeclaws" => "large claws",
                "wings" => "large wings",
                "thickskin" => "thick skin",
                "bioluminescence" => "a bioluminescent glow",
                _ => null
            };
            if (feature != null && !features.Contains(feature)) features.Add(feature);
        }
        return features.Count == 0 ? "" : $"{name} has {NeuralNPC.ToAnd(features)}.";
    }

    private static string PlayerOutfit(Player player)
    {
        var gear = player.equippedItems;
        var names = new List<string>();
        var details = new List<string>();
        foreach (var pair in gear.OrderBy(p => p.Key))
        {
            if (pair.Key == EquipmentSlotType.Fur || pair.Key == EquipmentSlotType.Weapon ||
                !PackEntry.IsVisibleName(pair.Value?.name) || !GearMods.IsLayerVisible(pair.Key, gear)) continue;
            names.Add(pair.Value.name);
            EquipmentKnowledge.AddItemDetails(details, player.playerName, player.pronouns, pair.Value, pair.Key, Worn);
        }
        if (names.Count > 0) details.Insert(0, $"{player.playerName} wears {string.Join(", ", names)}.");
        if (gear.TryGetValue(EquipmentSlotType.Weapon, out var weapon) && PackEntry.IsVisibleName(weapon?.name))
            details.Add($"{player.playerName} wields {weapon.name}.");
        if (names.Count == 0 && player.IsNude()) details.Add($"{player.playerName} is nude.");
        return string.Join(" ", details);

        Item Worn(EquipmentSlotType slot) => gear.TryGetValue(slot, out var item) ? item : null;
    }
}
