using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace CompanionParty;

// EntityMover.TryMove captures terrain handlers before animation starts. An overland
// transition can destroy that terrain before the queued step runs its callbacks.
[HarmonyPatch]
internal static class TravelStepCallbacks
{
    private static readonly MethodInfo SteppedOn = AccessTools.Method(typeof(ISteppedOnHandler), nameof(ISteppedOnHandler.OnSteppedOn));
    private static readonly MethodInfo SteppedOff = AccessTools.Method(typeof(ISteppedOffHandler), nameof(ISteppedOffHandler.OnSteppedOff));

    private static IEnumerable<MethodBase> TargetMethods() =>
        typeof(EntityMover).GetNestedTypes(BindingFlags.NonPublic)
            .Where(type => AccessTools.GetDeclaredFields(type).Any(f =>
                f.FieldType == typeof(ISteppedOnHandler) || f.FieldType == typeof(ISteppedOffHandler)))
            .SelectMany(AccessTools.GetDeclaredMethods)
            .Where(m => m.Name.StartsWith("<TryMove>"));

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var code in instructions)
        {
            if (code.Calls(SteppedOn) || code.Calls(SteppedOff))
            {
                code.operand = AccessTools.Method(typeof(TravelStepCallbacks), code.Calls(SteppedOn) ? nameof(StepOn) : nameof(StepOff));
                code.opcode = OpCodes.Call;
            }
            yield return code;
        }
    }

    private static void StepOn(ISteppedOnHandler tile, GameObject actor)
    {
        if (!(tile is Object obj) || obj) tile.OnSteppedOn(actor);
    }

    private static void StepOff(ISteppedOffHandler tile, GameObject actor)
    {
        if (!(tile is Object obj) || obj) tile.OnSteppedOff(actor);
    }
}
