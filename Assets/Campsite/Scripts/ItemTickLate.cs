using UdonSharp;

// ItemTick plus PostLateUpdate (_LateTick), for items that follow something after every pickup and animation moved
// (food riding a dish). See ItemTick.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ItemTickLate : UdonSharpBehaviour
{
    public UdonSharpBehaviour target;
    void Update() { target.SendCustomEvent("_Tick"); }
    public override void PostLateUpdate() { target.SendCustomEvent("_LateTick"); }
}
