using UnityEngine;

namespace CompanionParty.Checks;

// The initial BepInEx plugin object can disappear before the scene's first frame.
public sealed class DisplayRunner : MonoBehaviour { }

public sealed class TravelStepWitness : MonoBehaviour, ISteppedOnHandler
{
    public int Calls;
    public void OnSteppedOn(GameObject caller)
    {
        // Accessing the transform also verifies that the queued receiver is still alive.
        if (transform) Calls++;
    }
}
