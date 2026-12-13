using System;
using System.Linq;

namespace CompanionParty;

/// <summary>Optional encounter integration. The party retains ownership of its health, gear and supplies.</summary>
public static class CompanionBattleApi
{
    internal static Func<NeuralNPC, Enemy, bool, bool> Request;
    internal static Action<NeuralNPC> OpenOrders;
    public static void Register(Func<NeuralNPC, Enemy, bool, bool> request, Action<NeuralNPC> openOrders)
    {
        if (Request != null && Request != request) throw new InvalidOperationException("A companion battle provider is already active.");
        Request = request ?? throw new ArgumentNullException(nameof(request));
        OpenOrders = openOrders;
    }
    public static void Unregister(Func<NeuralNPC, Enemy, bool, bool> request)
    {
        if (Request == request) { Request = null; OpenOrders = null; }
    }
    public static Companion Get(NeuralNPC npc) =>
        State.Find(npc, out var person) && ExpeditionApi.Combatant(person) ? person : null;
    public static int Armor(Companion person, DamageType type) => Stats.Read(person).Armor[(int)type];
    public static int AttackBonus(Companion person) => Stats.Read(person).AttackDamage;
    public static Item Weapon(Companion person) => person.Wears(EquipmentSlotType.Weapon)?.Item;
    public static void Wear(Companion person, Item item) => Combat.Wear(person, item, Stats.Read(person));
    public static bool Consume(Companion person, Item item)
    {
        var entry = person.Items.FirstOrDefault(e => e.Item == item && item != null && e.Slot == 0);
        if (entry == null || !person.Pack.ContainsItem(item)) return false;
        person.Remove(entry);
        return true;
    }
    public static void SetHealth(Companion person, int hp)
    {
        hp = Math.Max(0, Math.Min(person.LastMaxHP, hp));
        if (hp == 0 && !person.Down)
        {
            person.DownSince = Combat.Turn;
            person.HealingTurns = 0;
            person.LeaveCombat();
            person.Actor.GetComponent<PathfindingEntity>()?.ClearPathAndDeclareSuccess();
        }
        else if (hp > 0 && person.Down) Supplies.Revive(person);
        person.HP = hp;
    }
}
