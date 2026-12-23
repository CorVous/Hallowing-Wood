using UdonSharp;
using UnityEngine;

// What one food is made of: filled in by the baker from its food card. Every food item of that kind points here.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LabKind : UdonSharpBehaviour
{
    public Mesh whole, cells, wholeFar, cellsFar; public Material material;
    public Vector3[] centre, half; public int[] ix, iy, iz, part;   // part: 0 solid, 1 loose, 2 leaf, 3 stirred, 4 sliver, 5 the cob inside
    public float[] planeX, planeZ; public Vector3 bodyHalf;
    public bool falls, hasLoose, cracks, tears, starch, onTop, flatCut, soup, core;   // flatCut: opens like a bun
    public int sound;                       // 0 crisp, 1 firm, 2 soft, 3 wet
    [Tooltip("the kind (index in LabKitchen.kinds) that comes away as a food of its own when this is cut: the cob, the top of a bun")] public int leaves = -1; public string label = ""; public float mass = .1f;
    public float cookSeconds = 18; public Color juice; public float juiciness;
}
