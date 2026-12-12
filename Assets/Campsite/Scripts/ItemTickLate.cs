using UdonSharp;

// ItemTick plus PostLateUpdate (_LateTick), for items that follow something after pickups and animation moved. See ItemTick.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class ItemTickLate : UdonSharpBehaviour
{
    public UdonSharpBehaviour target;
    void Update() { target.SendCustomEvent("_Tick"); }
    public override void PostLateUpdate() { target.SendCustomEvent("_LateTick"); }
}
