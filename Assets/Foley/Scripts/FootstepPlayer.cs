using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Footsteps for every player near you, local to each client (nothing synced). Built by CampsiteFoley.Setup()
// (Assets/Foley/Editor). Ten times a second it measures how far each nearby player walked on the ground and plays
// one step per stride from a small pool of 3D sources at their feet. The surface comes from what the step lands on:
//  - the terrain: a baked 2 m surface map (forest floor, trail, gravel road, grass; no steps in the lake),
//  - anything else (bridges, the pier, decks, cabin and bus floors): wood, or gravel where the map says road
//    (the road meshes lie on road cells).
// Sounds: Benjamin Kirk, Forest Floor Foley Vol. 1 (free to use, not redistributable: Assets/Foley/Audio is gitignored).
// Cor 12-03 r31 ("double the sound of footsteps", "hear other people's footsteps as well", "trails a little too much"):
// your own steps x2 (0.22 -> 0.44); other players' steps 0.5 -> 0.8 from sources whose full-volume radius grew from
// 1.5 to 2.5 m and that fade out by 24 m (was 20; R9LightSound sets the pool's Near/Far), heard out to `reach` 24 m, so
// someone walking a few metres away is about as loud as your own feet; the takes were cut round their impact with a
// short fade (foley_fetch.py: at most ~0.3 s, was up to 0.9 s of rustle).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FootstepPlayer : UdonSharpBehaviour
{
    public const int Forest = 0, Trail = 1, Gravel = 2, Grass = 3, Wood = 4, None = 255;

    public float pollSeconds = 0.1f;
    public float reach = 24f;               // remote players farther than this are skipped (the sources' Far)
    public float groundRay = 0.45f;         // feet must be this close to a surface to count as walking
    public float strideMin = 0.62f, strideMax = 1.15f, stridePerSpeed = 0.11f;
    public float localVolume = 0.44f, remoteVolume = 0.8f;   // r31: x2 / x1.6 (remote also got a wider full-volume radius)
    public float pitchJitter = 0.07f;
    public float volGain = 1f;              // the player's Footsteps volume (set by CampVolume): yours and everyone else's
    [Range(0f, 1f)] public float pineconeChance = 0.06f;

    [Header("Surface map (baked)")]
    public byte[] surface;                  // gridW x gridH, row-major from (gridX, gridZ), values above
    public float gridX, gridZ, cell = 2f;
    public int gridW, gridH;
    public Collider terrainCollider;

    [Header("Clips per surface")]
    public AudioClip[] forest, trail, gravel, grass, wood, pinecone;
    public AudioSource[] pool;              // 3D one-shot sources, reused round-robin

    VRCPlayerApi[] players = new VRCPlayerApi[90];
    int count;
    int[] ids = new int[90];
    Vector3[] last = new Vector3[90];
    float[] walked = new float[90];
    bool[] seen = new bool[90];
    int next;
    int lastClip = -1;
    int mask;

    void Start()
    {
        // everything but players, pickups, UI, mirrors and triggers' own layer (Ignore Raycast)
        mask = ~((1 << 2) | (1 << 5) | (1 << 9) | (1 << 10) | (1 << 13) | (1 << 18));
        Refresh();
        SendCustomEventDelayedSeconds(nameof(_Poll), pollSeconds);
    }

    public override void OnPlayerJoined(VRCPlayerApi player) { Refresh(); }
    public override void OnPlayerLeft(VRCPlayerApi player) { SendCustomEventDelayedFrames(nameof(Refresh), 1); }

    public void Refresh()
    {
        int n = VRCPlayerApi.GetPlayerCount();
        if (n > players.Length) n = players.Length;
        VRCPlayerApi.GetPlayers(players);
        count = n;
        for (int i = 0; i < count; i++)
        {
            VRCPlayerApi p = players[i];
            if (!Utilities.IsValid(p)) { seen[i] = false; continue; }
            if (ids[i] != p.playerId) { ids[i] = p.playerId; seen[i] = false; walked[i] = 0f; }
        }
    }

    public void _Poll()
    {
        SendCustomEventDelayedSeconds(nameof(_Poll), pollSeconds);
        VRCPlayerApi me = Networking.LocalPlayer;
        if (!Utilities.IsValid(me)) return;
        Vector3 mine = me.GetPosition();
        for (int i = 0; i < count; i++)
        {
            VRCPlayerApi p = players[i];
            if (!Utilities.IsValid(p)) continue;
            Vector3 pos = p.GetPosition();
            bool local = p.isLocal;
            if (!local && (pos - mine).sqrMagnitude > reach * reach) { seen[i] = false; continue; }
            if (!seen[i]) { seen[i] = true; last[i] = pos; walked[i] = 0f; continue; }
            Vector3 d = pos - last[i];
            last[i] = pos;
            d.y = 0f;
            float step = d.magnitude;
            if (step > 3f) { walked[i] = 0f; continue; }       // teleport or respawn
            float speed = step / pollSeconds;
            if (speed < 0.25f) { walked[i] *= 0.5f; continue; } // standing (room-scale shuffle fades out)
            walked[i] += step;
            float stride = Mathf.Clamp(strideMin + speed * stridePerSpeed, strideMin, strideMax);
            if (walked[i] < stride) continue;
            walked[i] = 0f;
            Step(pos, local);
        }
    }

    void Step(Vector3 pos, bool local)
    {
        RaycastHit hit;
        if (!Physics.Raycast(pos + Vector3.up * 0.3f, Vector3.down, out hit, 0.3f + groundRay, mask, QueryTriggerInteraction.Ignore)) return;   // airborne, swimming
        int s = MapAt(hit.point.x, hit.point.z);
        bool terrain = hit.collider == terrainCollider;
        if (terrain) { if (s == None) return; }                 // in the lake
        else s = s == Gravel ? Gravel : Wood;

        AudioClip[] set = forest;
        if (s == Trail) set = trail; else if (s == Gravel) set = gravel; else if (s == Grass) set = grass; else if (s == Wood) set = wood;
        if (s == Forest && pinecone != null && pinecone.Length > 0 && Random.value < pineconeChance) set = pinecone;
        if (set == null || set.Length == 0) set = forest;
        if (set == null || set.Length == 0 || pool == null || pool.Length == 0) return;

        int k = Random.Range(0, set.Length);
        if (set.Length > 1 && k == lastClip) k = (k + 1) % set.Length;   // never the same take twice in a row
        lastClip = k;
        AudioSource a = pool[next];
        next = (next + 1) % pool.Length;
        a.transform.position = hit.point + Vector3.up * 0.05f;
        a.clip = set[k];
        a.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
        a.volume = (local ? localVolume : remoteVolume) * Random.Range(0.85f, 1f) * volGain;
        a.Play();
    }

    int MapAt(float x, float z)
    {
        if (surface == null || surface.Length == 0) return Forest;
        int a = (int)((x - gridX) / cell), b = (int)((z - gridZ) / cell);
        if (a < 0 || b < 0 || a >= gridW || b >= gridH) return Forest;
        return surface[b * gridW + a];
    }
}
