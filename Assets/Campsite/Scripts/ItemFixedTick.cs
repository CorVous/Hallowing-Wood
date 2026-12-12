using UdonSharp;

// ItemTick for the physics step: calls the item's _FixedTick every FixedUpdate while enabled. See ItemTick.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ItemFixedTick : UdonSharpBehaviour
{
    public UdonSharpBehaviour target;
    void FixedUpdate() { target.SendCustomEvent("_FixedTick"); }
}
