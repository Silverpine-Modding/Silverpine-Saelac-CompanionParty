using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace CompanionParty;

// EnterWorldTile fires its change event before the player is actually placed.
// Record the travelling party at departure, then use the final spawn position.
[HarmonyPatch(typeof(DungeonGenerationManager), nameof(DungeonGenerationManager.EnterWorldTile))]
internal static class PartyTravel
{
    private sealed class Crossing
    {
        internal int Teleports;
        internal readonly Campaign Save = State.Save;
        internal readonly List<Companion> Members = new();
        internal readonly HashSet<Companion> AwaitingRegistration = new();
    }

    internal static int PlayerTeleports;
    private static Crossing latest;
    internal static void Cancel() => latest = null;
    private static readonly Vector2Int[] Steps = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };

    private static void Prefix(DungeonGenerationManager __instance, Vector2Int worldTilePosition, out Crossing __state)
    {
        __state = null;
        var origin = __instance.currentPlayerWorldTilePosition;
        if (origin == worldTilePosition) return;
        var previous = latest;
        latest = null;
        if (!Plugin.Ready || !__instance.worldTiles.TryGetValue(origin, out var oldTile) ||
            !__instance.worldTiles.TryGetValue(worldTilePosition, out var next) || oldTile.IsDungeonInstance() || next.IsDungeonInstance()) return;
        var crossing = new Crossing { Teleports = PlayerTeleports };
        var playerPos = Player.Instance.transform.GetVector2IntPosition();
        foreach (var npc in NeuralNPC.neuralNPCs.Values)
        {
            if (!npc || !npc.isActiveAndEnabled || !State.Find(npc, out var p) || !p.Recruited || p.Down || npc.sleeping) continue;
            var pos = npc.transform.GetVector2IntPosition();
            bool alreadyTravelling = previous != null && previous.Save == State.Save && previous.Members.Contains(p);
            if ((alreadyTravelling || __instance.GetPositionWorldTile(pos) == oldTile || (pos - playerPos).sqrMagnitude <= 36) &&
                !crossing.Members.Contains(p))
                crossing.Members.Add(p);
        }
        if (crossing.Members.Count != 0) latest = __state = crossing;
    }

    private static void Postfix(DungeonGenerationManager __instance, Vector2Int worldTilePosition, Crossing __state)
    {
        if (__state == null || latest != __state) return;
        if (__state.Teleports == PlayerTeleports || __instance.currentPlayerWorldTilePosition != worldTilePosition ||
            !__instance.worldTiles.TryGetValue(worldTilePosition, out var destination) ||
            __instance.GetPositionWorldTile(Player.Instance.transform.GetVector2IntPosition()) != destination)
        {
            latest = null;
            return;
        }
        // Loading a tile can replace an actor. Bind the current instances before placing the party.
        foreach (var npc in NeuralNPC.neuralNPCs.Values.ToArray())
            if (npc && npc.isActiveAndEnabled) State.Find(npc, out _);
        Player.Instance.StartCoroutine(PlaceFollowers(__instance, destination, __state));
    }

    private static IEnumerator PlaceFollowers(DungeonGenerationManager map, WorldTile destination, Crossing crossing)
    {
        var arrived = new List<NeuralNPC>();
        var waiting = crossing.Members;
        while (waiting.Count > 0 && latest == crossing && crossing.Save == State.Save && Plugin.Ready &&
            map && map == DungeonGenerationManager.Instance && map.currentPlayerWorldTilePosition == destination.position)
        {
            // A turn may hold a queued step even before EntityMover.moving becomes true.
            if (ActionQueue.Instance.turnBeingProcessed) { yield return null; continue; }
            var spawn = Player.Instance.transform.GetVector2IntPosition();
            using (var places = ArrivalPlaces(map, destination, spawn).GetEnumerator())
            {
                waiting.RemoveAll(member => TryFinishArrival(crossing, member, map, destination, spawn, places, arrived));
            }
            if (waiting.Count > 0) yield return null;
        }
        if (latest == crossing) latest = null;
        if (crossing.Save == State.Save && Plugin.Ready) PartySkillApi.Completed(PartyActivity.TravelledTogether, arrived);
    }

    // Return false only while Silverpine still owns a pending move or registration.
    private static bool TryFinishArrival(Crossing crossing, Companion member, DungeonGenerationManager map, WorldTile destination,
        Vector2Int spawn, IEnumerator<Vector2Int> places, List<NeuralNPC> arrived)
    {
        var npc = member.Actor;
        if (!npc || !npc.isActiveAndEnabled || !member.Recruited || member.Down || npc.sleeping ||
            !NeuralNPC.neuralNPCs.TryGetValue(npc.npcName, out var current) || current != npc ||
            !npc.TryGetComponent<EntityMover>(out var mover)) return true;
        var pos = npc.transform.GetVector2IntPosition();
        // A floor or another occupant can keep the tile's key alive while the NPC is between steps.
        if (mover.moving || ActionQueue.Instance.DidGameObjectQueueAny(npc.gameObject))
        {
            crossing.AwaitingRegistration.Remove(member);
            return false;
        }
        if (!Turfs.TryGetTurfGameObjects(pos, out var occupants) || !occupants.Contains(npc.gameObject))
        {
            // A newly activated prefab registers in Start. Give it a frame, then leave
            // a genuinely unregistered actor to its routine without holding the party.
            if (crossing.AwaitingRegistration.Add(member)) return false;
            Plugin.Log.LogWarning($"Skipped party travel for {member.Name}: the NPC is missing from its tile at {pos}.");
            return true;
        }
        member.LeaveCombat();
        if (pos == spawn || (pos - spawn).sqrMagnitude > 2 || map.GetPositionWorldTile(pos) != destination)
        {
            if (!places.MoveNext()) return true;
            var exec = npc.GetComponent<NPCRoutineExecutor>();
            if (exec?.currentRoutine?.id == PartyApi.FollowId) exec.currentRoutine.targetPosition = spawn;
            var path = npc.GetComponent<PathfindingEntity>();
            if (path && !path.HasReachedTargetPosition) path.ClearPathAndDeclareSuccess();
            mover.Teleport(places.Current);
            mover.TurnTowards(spawn);
        }
        if (map.GetPositionWorldTile(npc.transform.GetVector2IntPosition()) == destination) arrived.Add(npc);
        return true;
    }

    private static IEnumerable<Vector2Int> ArrivalPlaces(DungeonGenerationManager map, WorldTile tile, Vector2Int spawn)
    {
        var visited = new HashSet<Vector2Int> { spawn };
        var frontier = new Queue<Vector2Int>();
        frontier.Enqueue(spawn);
        var zone = MapZone.GetPositionZoneName(spawn);
        while (frontier.Count > 0)
        {
            var pos = frontier.Dequeue();
            foreach (var step in Steps)
            {
                var next = pos + step;
                if (!visited.Add(next) || (next - spawn).sqrMagnitude > 144 || map.GetPositionWorldTile(next) != tile ||
                    TurfCollider.HasImpassableCollider(next) || MapZone.GetPositionZoneName(next) != zone ||
                    Turfs.TryGetTurfComponent<WorldTileChanger>(next, out _) || Turfs.TryGetTurfComponent<Trap>(next, out _) ||
                    Turfs.TryGetTurfComponent<AutoTurnback>(next, out _)) continue;
                frontier.Enqueue(next);
                if (!Turfs.IsOccupiedByCharacter(next) && !Turfs.TryGetTurfComponent<Enemy>(next, out _)) yield return next;
            }
        }
    }
}

[HarmonyPatch(typeof(Player), nameof(Player.Teleport))]
internal static class CompletedPlayerTeleport
{
    static void Postfix(Player __instance) { if (__instance == Player.Instance) PartyTravel.PlayerTeleports++; }
}
