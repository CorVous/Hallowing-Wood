using UdonSharp;
using UnityEngine;

// On the axe's blade trigger (a child of the axe): hands what the blade touches to the axe.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class AxeBlade : UdonSharpBehaviour
{
    public Axe axe;
    void OnTriggerEnter(Collider other) { if (axe != null && other != null) axe.BladeHit(other); }
}
