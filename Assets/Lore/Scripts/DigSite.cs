using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A place to dig with the shovel (Cor 12-03: a mound of dirt under each hanging bucket, shovel it away and a metal box
// turns up; the fairy ring's key the same way, without a mound). One rule for all of them: the shovel loads its blade
// inside the site's zone (FireShovel.sites: it remembers where the load came from) and dumping that load OUTSIDE the
// zone is one scoop. After scoopsNeeded scoops the site is dug out. Synced (manual, owner = the last digger): the scoop
// count and whether the box was opened; a late joiner sees the final state at once. No Update: it only reacts to the
// shovel, to Interact on the box lid (DigBox) and to deserialization.
//  shrink[]: shown while not dug out, scale from shrinkFrom to shrinkTo by scoops/needed (the mound sinks each scoop)
//  grow[]:   shown from the first scoop, scale from growFrom to growTo by (scoops-1)/(needed-1) (the pit/hole, the spoil)
//  reveal[]: shown once dug out (the key; the box's solid walls)
//  hideWhenDone[]: shown with grow[] while digging, gone once dug out (r33 R9DigDirt, Cor 12-04: the dark soil patch
//            round a mound's box goes once the mound is gone)
//  box:      the metal box's lid (DigBox): Use opens it (once, synced, stays open) and shows `contents` (the note and
//            the cassette slot)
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

    // a late joiner's first state is not a live scoop: no dirt puff, dig sound or lid swing for sites dug before they
    // came (r25b: Gemini's 2.5 s window was too short for a join into this busy scene; 15 s)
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
        bool done = scoopsNeeded <= 0 || s >= need;   // 0: nothing to dig (the box at the green light, R8Cassettes)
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
