using UdonSharp;

// ItemTick for the physics step (_FixedTick every FixedUpdate), switched on only while the item needs it (12-06 perf:
// the 51 lake floats ran their water physics script every step, on land too). See ItemTick.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ItemFixedTick : UdonSharpBehaviour
{
    public UdonSharpBehaviour target;
    void FixedUpdate() { target.SendCustomEvent("_FixedTick"); }
}
