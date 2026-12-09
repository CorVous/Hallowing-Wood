using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// The kitchen roll's loose end: a local grab point that only reports to the roll.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class FireTowelEnd : UdonSharpBehaviour
{
    public FireTowelRoll roll;
    public override void OnPickup() { roll.EndGrabbed(); }
    public override void OnDrop() { roll.EndDropped(); }
}
