using UdonSharp;
using UnityEngine;

// A pooled item's hidden helpers (matches, sheets, cut pieces: synced pickups of their own) follow the item: on when it
// comes out of the pool, off when it goes back (unless already out in the world), so parked items sync nothing.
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
