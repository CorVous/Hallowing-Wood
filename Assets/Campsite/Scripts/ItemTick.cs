using UdonSharp;

// Per-frame work for an item, switched on only while the item needs it (Cor 12-05 perf: idle items must cost nothing).
// The item script has no Update of its own: it turns this component on (enabled = true) when it wakes and off when it
// falls asleep, and this calls its _Tick every frame in between. A disabled component costs nothing per frame, and the
// item script itself stays enabled, so it keeps getting pickup, sync and custom events while asleep.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ItemTick : UdonSharpBehaviour
{
    public UdonSharpBehaviour target;
    void Update() { target.SendCustomEvent("_Tick"); }
}
