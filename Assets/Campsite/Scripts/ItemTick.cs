using UdonSharp;

// Per-frame work for an item: the item enables this while awake and it calls the item's _Tick every frame. A disabled
// component costs nothing, and the item script itself stays enabled so it keeps getting pickup, sync and custom events.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ItemTick : UdonSharpBehaviour
{
    public UdonSharpBehaviour target;
    void Update() { target.SendCustomEvent("_Tick"); }
}
