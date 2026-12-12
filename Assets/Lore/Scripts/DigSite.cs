using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A place to dig with the shovel: a load taken inside the zone and dumped outside is one scoop; after scoopsNeeded the
// site is dug out (shrink[] mound sinks, grow[] pit grows, reveal[] shows, hideWhenDone[] goes) and the box lid (DigBox)
// can be opened. Synced (manual, owner = last digger): scoops and opened; a late joiner sees the final state at once.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class DigSite : UdonSharpBehaviour
{
    public FireManager manager;          // dirt puffs (local particles) and the dig sound
    public float radius = 0.6f, below = 0.5f, above = 1.6f;   // the zone: a cylinder round this transform
    public int scoopsNeeded = 4;
    public Transform[] shrink; public Vector3[] shrinkFrom, shrinkTo;
    public Transform[] grow; public Vector3[] growFrom, growTo;
    public GameObject[] reveal;
    public GameObject[] hideWhenDone;
    public DigBox box;
    public GameObject contents;
    [UdonSynced] int scoops;
    [UdonSynced] bool opened;

    int shownScoops = -1; bool shownOpen, started, synced; float startedAt;

    void Start() { started = true; startedAt = Time.time; Show(false); }

    public bool Inside(Vector3 p)
    {
        Vector3 d = p - transform.position;
        if (d.y < -below || d.y > above) return false;
        d.y = 0f;
        return d.magnitude < radius;
    }

    public bool Done() { return scoops >= scoopsNeeded; }

    // the shovel's holder: a load taken inside the zone was dumped outside it
    public void Scoop()
    {
        if (Done()) return;
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        scoops++;
        RequestSerialization();
        Show(true);
    }

    // DigBox.Interact: the lid opens for everyone and stays open
    public void OpenBox()
    {
        if (!Done() || opened) return;
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        opened = true;
        RequestSerialization();
        Show(true);
    }

    // a late joiner's first state (within 15 s of start) is not live: no dirt puff, dig sound or lid swing
    public override void OnDeserialization()
    {
        bool initial = !synced && (!started || Time.time - startedAt < 15f);
        synced = true;
        Show(started && !initial);
    }

    void Show(bool live)
    {
        int need = Mathf.Max(1, scoopsNeeded);
        int s = Mathf.Clamp(scoops, 0, need);
        bool done = scoopsNeeded <= 0 || s >= need;   // 0: nothing to dig
        if (s != shownScoops)
        {
            bool more = shownScoops >= 0 && s > shownScoops;
            shownScoops = s;
            float k = s / (float)need;
            if (shrink != null)
                for (int i = 0; i < shrink.Length; i++)
                {
                    if (shrink[i] == null) continue;
                    shrink[i].gameObject.SetActive(!done);
                    shrink[i].localScale = Vector3.Lerp(shrinkFrom[i], shrinkTo[i], k);
                }
            float g = need > 1 ? Mathf.Clamp01((s - 1) / (float)(need - 1)) : 1f;
            if (grow != null)
                for (int i = 0; i < grow.Length; i++)
                {
                    if (grow[i] == null) continue;
                    grow[i].gameObject.SetActive(s > 0);
                    grow[i].localScale = Vector3.Lerp(growFrom[i], growTo[i], g);
                }
            if (hideWhenDone != null)
                for (int i = 0; i < hideWhenDone.Length; i++)
                    if (hideWhenDone[i] != null) hideWhenDone[i].SetActive(s > 0 && !done);
            if (reveal != null)
                for (int i = 0; i < reveal.Length; i++) if (reveal[i] != null && reveal[i].activeSelf != done) reveal[i].SetActive(done);
            if (box != null) box.SetReady(done);
            if (more && live && manager != null)
            {
                manager.DirtPuff(transform.position + Vector3.up * 0.12f);
                if (done) manager.Sfx(FireManager.SfxDig, transform.position, 1f);
            }
        }
        bool open = opened && done;
        if (open != shownOpen)
        {
            shownOpen = open;
            if (contents != null) contents.SetActive(open);
            if (box != null) box.ShowOpen(open, live);
        }
    }
}
