using UdonSharp;
using UnityEngine;

// Legacy: the fairy ring is a DigSite now. Kept only so the R7Lore editor patch (which adds and wires it) compiles.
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
