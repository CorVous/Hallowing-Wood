using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Colours for the inner tubes and pool noodles: the supply board's Take calls _Paint(item, colour). One synced byte per
// item (manual sync, sent only on a Take); each client swaps the item's renderers to that colour's material (colour 0 is
// the original). On its own object because the items carry VRCObjectSync.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class FloatTint : UdonSharpBehaviour
{
    public GameObject[] items;             // every tintable item: the 20 inner tubes, then the 20 pool noodles
    public int[] kind;                     // per item: 0 inner tube, 1 pool noodle
    public Renderer[] rends;               // every renderer to paint (a noodle has one per rig)
    public int[] rendItem;                 // per renderer: its item
    public Material[] tubeMats;            // per colour
    public Material[] noodleMats;          // per colour
    [UdonSynced] public byte[] colour;     // per item

    bool ready;
    int pendI = -1; byte pendC;

    void Start() { Init(); _ApplyAll(); }

    void Init()
    {
        if (ready) return; ready = true;
        int n = items != null ? items.Length : 0;
        if (colour == null || colour.Length != n) colour = new byte[n];
    }

    public override void OnDeserialization() { Init(); _ApplyAll(); }

    // the presser's client, right after the spawn (it owns the item already; it takes this too)
    public void _Paint(GameObject g, int c)
    {
        Init();
        if (g == null || items == null) return;
        int i = -1;
        for (int k = 0; k < items.Length; k++) if (items[k] == g) { i = k; break; }
        if (i < 0 || i >= colour.Length) return;
        if (c < 0) c = 0;
        var me = Networking.LocalPlayer;
        if (me != null && !Networking.IsOwner(gameObject)) Networking.SetOwner(me, gameObject);
        colour[i] = (byte)c;
        Apply(i);
        // two Takes within a second from different players can overwrite each other's byte: send ours again once
        // ownership has settled
        pendI = i; pendC = (byte)c; SendCustomEventDelayedSeconds(nameof(_Repaint), 1.5f);
        RequestSerialization();
    }

    public void _ApplyAll()
    {
        if (items == null) return;
        for (int i = 0; i < items.Length; i++) Apply(i);
    }

    void Apply(int i)
    {
        if (rends == null || rendItem == null || kind == null || i >= kind.Length || i >= colour.Length) return;
        Material[] mats = kind[i] == 0 ? tubeMats : noodleMats;
        if (mats == null || mats.Length == 0) return;
        int c = colour[i];
        if (c >= mats.Length) c = 0;
        Material m = mats[c];
        if (m == null) return;
        for (int r = 0; r < rends.Length && r < rendItem.Length; r++)
            if (rendItem[r] == i && rends[r] != null && rends[r].sharedMaterial != m) rends[r].sharedMaterial = m;
    }

    public void _Repaint()
    {
        if (pendI < 0 || colour == null || pendI >= colour.Length) return;
        var me = Networking.LocalPlayer;
        if (me != null && !Networking.IsOwner(gameObject)) Networking.SetOwner(me, gameObject);
        colour[pendI] = pendC; Apply(pendI); RequestSerialization();
        pendI = -1;
    }
}
