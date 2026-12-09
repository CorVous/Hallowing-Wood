using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Planks nailed across a cabin door (Cor 12-03 r31: "make it so that both cabins are boarded up with wood ... you have to
// use an axe on the door"). Each plank is a child with a solid BoxCollider. A blade hit from the axe (Axe.Hit) on a plank
// comes here: a hit at boardSpeed or faster loosens it, and hitsPerPlank such hits (or one at sureSpeed) knock it off. A
// plank that comes off drops to the ground in front of the door, lies there lieSeconds and goes. While any plank is on,
// the door (CabinDoor.boardedBy) only thuds ("Boarded up"); the last plank off frees it.
// Which planks are off is synced (one bit each), so a late joiner sees them gone at once, with no fall. The hit count
// on each plank is kept by the chopper only: two people chopping the same plank each need their own hits.
// No Update: a short delayed-frame loop runs only while planks fall or lie on the ground.
// The R9BoardedCabins patch builds the planks (x along the plank, y across it, z out from the door) and wires this.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CabinBoards : UdonSharpBehaviour
{
    public CabinDoor door;
    public Transform[] planks;
    public Collider[] plankColliders;     // plankColliders[i] is on planks[i]
    public float boardSpeed = 2f;         // m/s blade speed: slower is only a tap
    public float sureSpeed = 5f;          // m/s: one hit this hard knocks a plank off
    public int hitsPerPlank = 2;          // good hits a plank takes before it comes off
    public float plankThick = 0.025f;     // for laying a fallen plank on the ground
    public float lieSeconds = 6f;         // a fallen plank lies this long, then goes
    public LayerMask groundMask = 1 | (1 << 11) | (1 << 23);   // Default, Environment, Foliage: what a plank lands on
    public AudioSource sound;
    public AudioClip[] hitClips;          // a blade hit, the door tried while boarded
    public AudioClip offClip;             // a plank torn off

    [UdonSynced] int off;                 // bit i: planks[i] is off

    int shown, n, allMask;
    int[] hits;
    bool ready, moving;
    float joinedAt;
    float[] fallStart;                    // > 0 while planks[i] falls or lies
    Vector3[] homePos, fromPos, toPos;
    Quaternion[] homeRot, fromRot, toRot;

    void Init()
    {
        if (ready) return;
        ready = true;
        n = planks != null ? planks.Length : 0;
        if (n > 30) n = 30;
        allMask = (1 << n) - 1;
        hits = new int[n]; fallStart = new float[n];
        homePos = new Vector3[n]; fromPos = new Vector3[n]; toPos = new Vector3[n];
        homeRot = new Quaternion[n]; fromRot = new Quaternion[n]; toRot = new Quaternion[n];
        for (int i = 0; i < n; i++)
        {
            if (planks[i] == null) continue;
            homePos[i] = planks[i].localPosition; homeRot[i] = planks[i].localRotation;
        }
    }

    void Start()
    {
        Init();
        joinedAt = Time.time;
        if (door != null) door.RefreshText();
    }

    public bool IsClear() { Init(); return n == 0 || (off & allMask) == allMask; }

    int IndexOf(Collider c)
    {
        if (c == null || plankColliders == null) return -1;
        for (int i = 0; i < n && i < plankColliders.Length; i++) if (plankColliders[i] == c) return i;
        return -1;
    }

    // From the axe on the holder's client. Returns 0 not a plank (or already off), 1 too slow, 2 loosened, 3 knocked off.
    public int Chop(Collider c, float speed)
    {
        Init();
        int i = IndexOf(c);
        if (i < 0 || (off & (1 << i)) != 0) return 0;
        if (speed < boardSpeed) { Play(HitClip(), 0.45f, 1.1f); return 1; }
        hits[i]++;
        if (speed >= sureSpeed || hits[i] >= hitsPerPlank)
        {
            if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
            off |= 1 << i;
            RequestSerialization();
            Show();
            return 3;
        }
        SendCustomNetworkEvent(VRC.Udon.Common.Interfaces.NetworkEventTarget.All, nameof(NetThud));
        Jiggle(i);
        return 2;
    }

    // the door was tried while boarded (CabinDoor.Interact), here only
    public void Rattle()
    {
        Init();
        Play(HitClip(), 0.6f, Random.Range(0.85f, 0.95f));
        for (int i = 0; i < n; i++) if ((off & (1 << i)) == 0) { Jiggle(i); break; }
    }

    // a loosening hit, on every client (a network event: its name must not start with an underscore)
    public void NetThud() { Init(); Play(HitClip(), 1f, Random.Range(0.9f, 1.1f)); }

    AudioClip HitClip()
    {
        if (hitClips == null || hitClips.Length == 0) return null;
        return hitClips[Random.Range(0, hitClips.Length)];
    }

    void Play(AudioClip clip, float vol, float pitch)
    {
        if (sound == null || clip == null) return;
        sound.pitch = pitch;
        sound.PlayOneShot(clip, vol);
    }

    // a little knock of the plank about its nails, set straight again a moment later
    void Jiggle(int i)
    {
        if (planks[i] == null || fallStart[i] > 0f) return;
        planks[i].localRotation = homeRot[i] * Quaternion.Euler(0f, 0f, Random.Range(2.5f, 4.5f) * (Random.value < 0.5f ? -1f : 1f));
        SendCustomEventDelayedSeconds(nameof(_Settle), 0.12f);
    }

    public void _Settle()
    {
        for (int i = 0; i < n; i++)
            if (planks[i] != null && fallStart[i] <= 0f && (off & (1 << i)) == 0) planks[i].localRotation = homeRot[i];
    }

    public override void OnDeserialization() { Show(); }

    void Show()
    {
        Init();
        int newly = off & ~shown & allMask;
        shown = off;
        if (newly == 0) return;
        // a player who just joined: the planks are simply gone
        bool instant = (joinedAt == 0f || Time.time - joinedAt < 8f) && !Networking.IsOwner(gameObject);
        bool played = false;
        for (int i = 0; i < n; i++)
        {
            if ((newly & (1 << i)) == 0 || planks[i] == null) continue;
            if (plankColliders != null && i < plankColliders.Length && plankColliders[i] != null) plankColliders[i].enabled = false;
            if (instant) { planks[i].gameObject.SetActive(false); continue; }
            if (!played) { Play(offClip != null ? offClip : HitClip(), 1f, Random.Range(0.8f, 0.9f)); played = true; }
            StartFall(i);
        }
        if (door != null) door.RefreshText();
    }

    // where a plank lands: a little out from the door, straight down onto whatever is there, lying flat along its length
    void StartFall(int i)
    {
        Transform p = planks[i];
        fromPos[i] = p.position; fromRot[i] = p.rotation;
        Vector3 len = p.right; len.y = 0f;
        if (len.sqrMagnitude < 1e-4f) len = transform.right;
        len.Normalize();
        Vector3 start = p.position + transform.forward * Random.Range(0.25f, 0.45f);
        Vector3 land = start + Vector3.down * 2f;
        RaycastHit hit;
        if (Physics.Raycast(start + Vector3.up * 0.3f, Vector3.down, out hit, 4f, groundMask, QueryTriggerInteraction.Ignore)) land = hit.point;
        toPos[i] = land + Vector3.up * (plankThick * 0.5f + 0.004f);
        Quaternion flat = Quaternion.LookRotation(Vector3.up, Vector3.Cross(Vector3.up, len));   // x along len, z up
        toRot[i] = Quaternion.AngleAxis(Random.Range(-25f, 25f), Vector3.up) * flat;
        fallStart[i] = Time.time;
        if (!moving) { moving = true; SendCustomEventDelayedFrames(nameof(_Step), 1); }
    }

    public void _Step()
    {
        bool any = false, falling = false;
        float now = Time.time;
        for (int i = 0; i < n; i++)
        {
            if (fallStart[i] <= 0f || planks[i] == null) continue;
            float t = now - fallStart[i];
            if (t >= 0.5f + lieSeconds)
            {
                planks[i].gameObject.SetActive(false);
                fallStart[i] = -1f;
                continue;
            }
            any = true;
            if (t < 0.5f)
            {
                float k = t / 0.5f;
                planks[i].SetPositionAndRotation(Vector3.Lerp(fromPos[i], toPos[i], k * k), Quaternion.Slerp(fromRot[i], toRot[i], Mathf.Clamp01(k * 1.3f)));
                falling = true;
            }
            else planks[i].SetPositionAndRotation(toPos[i], toRot[i]);
        }
        // every frame while one falls or lies there (a few seconds, a handful of planks in the whole world)
        if (any) SendCustomEventDelayedFrames(nameof(_Step), falling ? 1 : 10);
        else moving = false;
    }
}
