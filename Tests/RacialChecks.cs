using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using HarmonyLib;
using Silverpine.ModdingTools;
using UnityEngine;

namespace CompanionParty.Checks;

public sealed partial class Checks
{
    private void CheckRacialIntegration(NeuralNPC actor, Companion person, Player player)
    {
        var version = typeof(ModContext).Assembly.GetName().Version;
        if (version >= new Version(1, 15)) CheckModernRacials(actor, person, player);
        else if (version >= new Version(1, 14)) CheckCreatorOnly(actor);
        else Check(!SceneText(actor).Contains("fixture scales"), "Native racials work on pre-registry Modding Tools");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CheckCreatorOnly(NeuralNPC actor)
    {
        using var reg = RacialTraits.Register<FixtureScales>("party.check", new RacialTraitDefinition { Id = "party.check.scales" });
        var ids = CustomContentDefinition_PlayerCharacter.loaded["PartyTestPC"].racials;
        ids.Add(reg.RacialId);
        try { Check(SceneText(actor).Contains("fixture scales"), "1.14 creator-only trait recognized in NPC dialogue"); }
        finally { ids.Remove(reg.RacialId); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CheckModernRacials(NeuralNPC actor, Companion person, Player player)
    {
        const string owner = "party.check";
        var definition = new RacialTraitDefinition
        {
            Id = owner + ".scales",
            NpcDescription = "%NAME% has silver scales.",
            NpcVisibleDescription = "%NAME%'s scales glisten.",
            NpcModifiers = new NpcRacialModifiers { MaxHealth = 7, CarryCapacity = -3, AttackDamage = -2, FireArmor = 2, LargeClaws = true }
        };
        using var first = RacialTraits.Register<FixtureScales>(owner, definition);
        using var other = RacialTraits.Register<OtherScales>("other.pack", new RacialTraitDefinition
            { Id = "other.pack.scales", NpcDescription = "A private sense of direction." });
        var pc = CustomContentDefinition_PlayerCharacter.loaded["PartyTestPC"];
        var original = pc.racials;
        int items = person.Items.Count;
        var target = actor.GetComponent<StatusEffectsTarget>() ?? actor.gameObject.AddComponent<StatusEffectsTarget>();
        var applied = new FixtureScales(); // Represents an effect already supplied by another provider.
        try
        {
            pc.racials = original.Concat(new[] { first.RacialId, first.RacialId, other.RacialId.ToUpperInvariant(), null }).ToList();
            target.statusEffects.Add(applied);
            person.Clamp();
            Check(RacialTraits.HasTrait<FixtureScales>(actor.gameObject) && RacialTraits.HasTrait(actor.gameObject, first.RacialId) &&
                !RacialTraits.HasTrait<OtherScales>(actor.gameObject) && !RacialTraits.HasTrait<FixtureScales>(player.gameObject),
                "Trait queries use the exact owner-qualified ID and the actual wearer");
            var stats = Stats.Read(person);
            Check(stats.MaxHP == 92 && person.Pack.maxBulk == 37 && stats.Armor[2] == 2 && stats.Claws &&
                stats.NightSight && stats.Attributes().Contains(("Attack damage", "-2")) &&
                person.Items.Count == items && RacialTraits.GetForNpc(actor).Count() == 1,
                "Selected and applied copies count once alongside vanilla racials without pack entries or player callbacks");
            string scene = SceneText(actor);
            Check(scene.Contains(person.Name + " has silver scales.") && NpcRacials.VisibleDescription(actor) == person.Name + "'s scales glisten.",
                "Speaker and observer dialogue attribute custom trait details to the NPC");
            pc.racials = original;
            Check(RacialTraits.GetForNpc(actor).Single() == first, "A registered live effect is recognized without a playerSILC selection");
            var resident = Inactive("trait-source-resident").AddComponent<NeuralNPC>();
            resident.npcName = NPCName.Hayden;
            var source = resident.gameObject.AddComponent<NpcRacialTraitSource>();
            source.RacialIds.Add(first.RacialId);
            var secondSource = resident.gameObject.AddComponent<NpcRacialTraitSource>();
            secondSource.RacialIds.AddRange(new[] { first.RacialId, other.RacialId });
            Check(RacialTraits.GetForNpc(resident).Count() == 2 && RacialTraits.HasTrait<OtherScales>(resident.gameObject) &&
                SceneText(resident).Contains("Hayden has silver scales.") && !State.Find(resident, out _),
                "Two independent mods can supply distinct same-name traits to a resident without playerSILC or recruitment");
            var group = NeuralNPC.multiDialogParticipants;
            var position = resident.transform.position;
            var playerName = player.playerName;
            var playerGear = player.equippedItems;
            var playerEffects = player.gameObject.GetComponent<StatusEffectsTarget>() ?? player.gameObject.AddComponent<StatusEffectsTarget>();
            var playerScales = new FixtureScales();
            try
            {
                player.playerName = "River";
                var coat = Garment("Ochre coat", EquipmentSlotType.Chest);
                coat.AddItemComponent(new ItemComponent_SpecialVisibleClothing("A brass clasp fastens %NAME%'s collar"));
                player.equippedItems = new Dictionary<EquipmentSlotType, Item>
                    { [EquipmentSlotType.Chest] = coat };
                playerEffects.statusEffects.Add(playerScales);
                NeuralNPC.multiDialogParticipants = new List<NeuralNPC> { actor, resident, null, resident };
                resident.transform.position = actor.transform.position + Vector3.right * 3;
                pc.racials = new List<string>(original) { "Wings", "Racial_LargeClaws" };
                string observed = SceneText(actor);
                Check(observed.Contains("Hayden's scales glisten.") && !observed.Contains("private sense of direction") &&
                    observed.IndexOf("- Hayden", StringComparison.Ordinal) == observed.LastIndexOf("- Hayden", StringComparison.Ordinal),
                    "A visible group participant outside the scenery scan has one named row and only public traits");
                string playerRow = observed.Split('\n').Single(line => line.StartsWith("- River (player)", StringComparison.Ordinal));
                Check(playerRow.Contains("River wears Ochre coat.") && playerRow.Contains("A brass clasp fastens River's collar.") &&
                    playerRow.Contains("River's scales glisten."),
                    "The group cue attributes the player's actual garment and observable trait to the player");
                string reverse = SceneText(resident);
                Check(reverse.Contains("private sense of direction"), "Changing speakers gives the new wearer their own private trait knowledge");
                string peerRow = reverse.Split('\n').Single(line => line.StartsWith("- " + person.Name, StringComparison.Ordinal));
                Check(peerRow.Contains("thick skin") && peerRow.Contains("large wings") && peerRow.Contains("large claws") &&
                    !reverse.Contains("Hollow Bones"), "The new speaker sees the other participant's physical traits");
                resident.transform.position = actor.transform.position + Vector3.right * 10;
                Check(!SceneText(actor).Contains("Hayden's scales glisten."), "A group member out of sight supplies no visual traits");
                NeuralNPC.multiDialogParticipants.Remove(actor);
                Check(!SceneText(actor).Contains("can see in this conversation"), "An unrelated speaker does not inherit the active group's cue");
            }
            finally
            {
                NeuralNPC.multiDialogParticipants = group;
                resident.transform.position = position;
                pc.racials = original;
                player.playerName = playerName;
                player.equippedItems = playerGear;
                playerEffects.statusEffects.Remove(playerScales);
            }
            secondSource.enabled = false;
            Check(!RacialTraits.HasTrait<OtherScales>(resident.gameObject) && RacialTraits.HasTrait<FixtureScales>(resident.gameObject),
                "Disabling one character source preserves traits supplied by other mods");
            pc.racials = new List<string>(original) { first.RacialId };
            target.statusEffects.Remove(applied);
            first.Dispose();
            Check(Stats.Read(person).MaxHP == 85 && !SceneText(actor).Contains("silver scales") &&
                pc.racials.Contains(first.RacialId), "Removing a provider invalidates cached stats and preserves the selection");
            definition.NpcModifiers = new NpcRacialModifiers { MaxHealth = 11 };
            using var restored = RacialTraits.Register<FixtureScales>(owner, definition);
            Check(Stats.Read(person).MaxHP == 96 && SceneText(actor).Contains("silver scales") &&
                !PartyUI.DescribePack(person).Contains("scales"), "A restored provider reactivates its updated definition and stays out of inventory");
            if (Chainloader.PluginInfos.TryGetValue("salt.silverpine.racialtraits", out var salty) && salty.Metadata.Version >= new Version(1, 3))
                CheckAquaticRoute(actor, pc.racials);
        }
        finally
        {
            target.statusEffects.Remove(applied);
            pc.racials = original;
            person.Clamp();
        }
    }

    private void CheckAquaticRoute(NeuralNPC actor, List<string> ids)
    {
        string prefix = "modtools.racial:salt.silverpine.racialtraits.";
        ids.Add(prefix + "pheromones");
        Check(NpcRacials.VisibleDescription(actor).Contains(actor.GetFinalName() + "'s scent"), "Pheromones describes the wearer to observers");
        var observer = Inactive("scent-observer").AddComponent<NeuralNPC>();
        observer.npcName = NPCName.Hayden;
        observer.transform.position = actor.transform.position;
        var group = NeuralNPC.multiDialogParticipants;
        var effects = actor.GetComponent<StatusEffectsTarget>();
        var temporary = new StatusEffect_Irresistible();
        string pull = $"For some reason, Hayden finds {actor.GetFinalName()} irresistible.";
        try
        {
            NeuralNPC.multiDialogParticipants = new List<NeuralNPC> { observer, actor };
            Check(!effects.HasStatusEffectOfType<StatusEffect_Irresistible>() && SceneText(observer).Contains(pull),
                "A playerSILC Pheromones trait draws another speaker to its wearer without a live potion status");
            effects.AddStatusEffect(temporary, 1, quiet: true);
            string overlap = SceneText(observer);
            Check(overlap.IndexOf(pull, StringComparison.Ordinal) == overlap.LastIndexOf(pull, StringComparison.Ordinal) && overlap.Contains(pull),
                "Overlapping potion and racial Allure produce one named attraction");
            effects.ReduceRemainingTurns(temporary, 1);
            Check(SceneText(observer).Contains(pull), "Pheromones still attracts the speaker after a temporary effect wears off");
            observer.transform.position += Vector3.right * 10;
            Check(!SceneText(observer).Contains(pull), "An out-of-sight wearer supplies no group reaction");
            observer.transform.position = actor.transform.position;
            NeuralNPC.multiDialogParticipants.Remove(actor);
            Check(!SceneText(observer).Contains(pull), "A wearer who leaves the group supplies no group reaction");
        }
        finally { NeuralNPC.multiDialogParticipants = group; effects.RemoveStatusEffect(temporary); }
        var mover = actor.GetComponent<EntityMover>() ?? actor.gameObject.AddComponent<EntityMover>();
        var route = actor.GetComponent<PathfindingEntity>() ?? actor.gameObject.AddComponent<PathfindingEntity>();
        Traverse.Create(route).Field("entityMover").SetValue(mover);
        var start = actor.transform.GetVector2IntPosition();
        var middle = start + Vector2Int.right;
        var end = middle + Vector2Int.right;
        var water = Inactive("test-deep-water").AddComponent<TurfCollider>();
        water.gameObject.AddComponent<SeasonWater>();
        water.abyss = true;
        var wall = Inactive("test-shared-wall").AddComponent<TurfCollider>();
        var map = Traverse.Create(typeof(TurfCollider)).Field("turfColliders").GetValue<Dictionary<Vector2Int, List<TurfCollider>>>();
        map.TryGetValue(middle, out var saved);
        var blockers = new List<TurfCollider> { water };
        map[middle] = blockers;
        int Steps()
        {
            route.SetTargetPosition(end, tile => tile == middle || tile == end);
            return Traverse.Create(route).Field("path").GetValue<Queue<Direction>>().Count;
        }
        try
        {
            Check(Steps() == 0, "A land NPC cannot route through deep water");
            ids.Add(prefix + "aquatic");
            Check(Steps() == 2 && TurfCollider.TryGetImpassableColliders(middle, out _),
                "Aquatic routes across water while ordinary collision queries still see it");
            blockers.Add(wall);
            Check(Steps() == 0, "Aquatic respects a solid obstacle sharing a water tile");
        }
        finally
        {
            if (saved == null) map.Remove(middle); else map[middle] = saved;
            route.ClearPathAndDeclareSuccess();
        }
    }
}

public class FixtureScales : StatusEffect
{
    public override string Name => "fixture scales";
    public override string Description => "A fixture trait.";
    public override string SpriteName => "";
    public override void OnApply() => throw new Exception("Player-only callback executed");
    public override void OnExpire() => throw new Exception("Player-only callback executed");
}

public sealed class OtherScales : FixtureScales { }
