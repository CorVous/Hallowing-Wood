using UdonSharp;
using UnityEngine;

// The bag of marshmallows: Use takes one out. It waits in the air at the bag's mouth for a hand or a stick.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabBag : UdonSharpBehaviour
{
    public LabKitchen kitchen; public Transform mouth; public int kind; float nextAt; Collider[] cols; public ItemSync isync;
    void Start() { cols = GetComponents<Collider>(); }
    public void _ItemOwner() { }
    public void _ItemNet() { kitchen._Ghost(cols, isync.held); }
    public override void OnPickup() { kitchen._Ghost(cols, true); }
    public override void OnDrop() { kitchen._Ghost(cols, false); }
    public override void OnPickupUseDown() { if (Time.time < nextAt) return; nextAt = Time.time + .4f; if (kitchen._Give(kind, mouth.position, mouth.rotation, null, true) != null) kitchen._Play(kitchen.plop, mouth.position, .3f, 1.3f); }
}
