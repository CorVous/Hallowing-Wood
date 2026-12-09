using UdonSharp;
// object-cost test: Manual sync, one synced int, never requested
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CostManual : UdonSharpBehaviour { [UdonSynced] public int v; }
