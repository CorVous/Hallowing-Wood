using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A trash can (open top, carried by hand). Trash dropped into its mouth goes in and stays there: every piece is shown
// packed inside, layer on layer from the bottom up, and can't be taken back out (r31, Cor: "you can't take the trash
// out, and it's just packed in with all the rest of the trash"). A camp counselor empties every can from the counselor
// board (CampCounselor -> LitterManager._EmptyCans). What a can holds lives in the LitterChunks (each packed piece's
// pose is stored there in the can's own space), so a can syncs nothing of its own (its pose is synced by its
// VRCObjectSync). Named for the trash bags it replaced.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class LitterBag : UdonSharpBehaviour
{
    public LitterManager manager;
    [HideInInspector] public int index;
    public Transform body;                      // the old heap inside, scaled to look fuller (off while the pieces show)
    public Vector3 emptyScale, fullScale;
    public float mouthRadius = 0.17f;
    public Transform packRoot;                  // packed pieces ride under this (the can itself when not set)
    public bool heap = false;                   // r31: the pieces themselves fill the can now, so the old heap stays hidden
    public bool spill = false;                  // r31: upside down no longer shakes trash out (it's packed in)
    // the packing: rings of `perLayer` pieces (one in the middle, the rest round it), bottom layer at `floorY` (can
    // space, the origin is the rim top), each layer `layerHeight` higher; a piece is shrunk so its longest side fits `fit`
    public int perLayer = 6;
    public float floorY = -0.41f, layerHeight = 0.055f, ringRadius = 0.085f, fit = 0.13f;
    [HideInInspector] public int count;
    bool held, polling;

    public Transform PackRoot() { return packRoot != null ? packRoot : transform; }

    public void SetFill(int n)
    {
        count = n;
        if (body == null) return;
        if (body.gameObject.activeSelf != heap) body.gameObject.SetActive(heap);
        if (!heap) return;
        float t = Mathf.Sqrt(Mathf.Clamp01(n / (float)manager.bagCapacity));
        body.localScale = Vector3.Lerp(emptyScale, fullScale, t);
    }

    // where the k-th piece goes (its middle, in the pack root's space). Each layer's ring is turned a little from the one
    // below, so the pieces sit in the gaps and the heap looks packed rather than stacked in columns.
    public Vector3 Slot(int k)
    {
        int per = Mathf.Max(perLayer, 1);
        int layer = k / per, j = k % per;
        float y = floorY + layer * layerHeight;
        if (j == 0) return new Vector3(Random.Range(-0.015f, 0.015f), y, Random.Range(-0.015f, 0.015f));
        float a = (j - 1) * (360f / Mathf.Max(per - 1, 1)) + layer * 31f + Random.Range(-8f, 8f);
        float r = ringRadius + Random.Range(-0.012f, 0.012f);
        return new Vector3(Mathf.Sin(a * Mathf.Deg2Rad) * r, y + Random.Range(-0.01f, 0.01f), Mathf.Cos(a * Mathf.Deg2Rad) * r);
    }

    bool Upright() { return Vector3.Dot(transform.up, Vector3.up) > 0.3f; }

    public bool Accepts() { return count < manager.bagCapacity && Upright(); }

    // is a point just inside the open mouth?
    public bool Inside(Vector3 p)
    {
        var l = transform.InverseTransformPoint(p);
        return l.y < 0.06f && l.y > -0.25f && l.x * l.x + l.z * l.z < mouthRadius * mouthRadius;
    }

    public void OnMouth(Collider other) { manager.MouthTouched(this, other); }

    public override void OnPickup() { held = true; if (spill && !polling) { polling = true; SendCustomEventDelayedSeconds(nameof(Poll), 0.35f); } }
    public override void OnDrop() { held = false; }


    public void Poll()
    {
        if (!held || !spill) { polling = false; return; }
        if (count > 0 && Vector3.Dot(transform.up, Vector3.up) < -0.4f)
        {
            int id = manager.FindInBag(index);
            if (id >= 0)
            {
                var at = transform.position + transform.up * 0.12f + transform.right * Random.Range(-0.06f, 0.06f) + transform.forward * Random.Range(-0.06f, 0.06f);
                manager.Spill(id, at, Vector3.down * 0.5f);
            }
        }
        SendCustomEventDelayedSeconds(nameof(Poll), count > 0 ? 0.3f : 0.6f);
    }
}
