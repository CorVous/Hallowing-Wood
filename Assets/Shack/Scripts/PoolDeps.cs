using UdonSharp;
using UnityEngine;

// Cor 12-04: "the items that aren't spawned shouldn't be able to do any network pull". A pooled item's hidden helpers
// (a matchbox's matches, a kitchen roll's sheets, a food's cut pieces: synced pickups of their own, kept stowed out of
// sight) stay switched off while the item sits in the shack's pool, so they sync nothing and run nothing. The pool
// switches the item on and off for everyone; this follows it on each client: on, its helpers come on; off, the ones
// still stowed or still with it go off (a struck match, a torn sheet or a cut piece out in the world stays). R9PoolDeps sets `deps` and
// leaves them off in the scene.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PoolDeps : UdonSharpBehaviour
{
    public GameObject[] deps;

    void OnEnable()
    {
        if (deps == null) return;
        for (int i = 0; i < deps.Length; i++) if (deps[i] != null && !deps[i].activeSelf) deps[i].SetActive(true);
    }

    void OnDisable()
    {
        if (deps == null) return;
        for (int i = 0; i < deps.Length; i++)
        {
            var d = deps[i];
            if (d == null || !d.activeSelf) continue;
            // stowed, or still with the item (a sardine in its tin): goes with it; out in the world: stays
            if (!Stowed(d) && (d.transform.position - transform.position).sqrMagnitude > 0.09f) continue;
            d.SetActive(false);
        }
    }

    bool Stowed(GameObject d)
    {
        var m = d.GetComponent<FireMatch>(); if (m != null) return m.Stowed();
        var t = d.GetComponent<FireTinder>(); if (t != null) return t.Stowed();
        var f = d.GetComponent<CookFood>(); if (f != null) return !f.alive;
        return false;
    }
}
