using UdonSharp;
// object-cost test: an UdonBehaviour with no events and no sync
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CostNone : UdonSharpBehaviour { }
