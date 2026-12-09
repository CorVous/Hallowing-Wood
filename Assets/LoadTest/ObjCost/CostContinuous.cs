using UdonSharp;
// object-cost test: Continuous sync, one synced int that never changes
[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class CostContinuous : UdonSharpBehaviour { [UdonSynced] public int v; }
