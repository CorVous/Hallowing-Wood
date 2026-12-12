using UdonSharp;
using UnityEngine;

// The trigger across a trash can's open mouth: hands what falls into it to the can.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LitterBagMouth : UdonSharpBehaviour
{
    public LitterBag bag;
    void OnTriggerEnter(Collider other) { if (other != null) bag.OnMouth(other); }
}
