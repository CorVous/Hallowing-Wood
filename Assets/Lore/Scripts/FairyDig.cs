using UdonSharp;
using UnityEngine;

// Legacy: the fairy ring is a DigSite since R7Dig (Cor 12-03: load inside the ring, dump outside it, four times; the
// key lies at the bottom of the pit). R7Dig removes this behaviour from LoreKit/FairyRing. The class and its fields stay
// only so R7Lore (which still adds and wires it) compiles; it does nothing. If R7Lore is ever run again, run R7Dig after
// it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FairyDig : UdonSharpBehaviour
{
    public FireManager manager;
    public GameObject key;
    public Transform pile;
    public Vector3 pileFull = new Vector3(0.6f, 0.14f, 0.6f);
    public Transform hole;
    public float radius = 1.25f;
    public float below = 0.6f, above = 1.7f;
    public int digsNeeded = 3;

    public bool Inside(Vector3 p) { return false; }

    public void Dig(Vector3 p) { }
}
