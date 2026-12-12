using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Footsteps for every player near you, local to each client. Ten times a second it measures how far each nearby player
// walked and plays one step per stride from a pool of 3D sources at their feet. Surface: on the terrain, a baked 2 m
// surface map; on anything else, wood (or gravel where the map says road).
// Sounds: Benjamin Kirk, Forest Floor Foley Vol. 1 (not redistributable: Assets/Foley/Audio is gitignored).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FootstepPlayer : UdonSharpBehaviour
{
    public const int Forest = 0, Trail = 1, Gravel = 2, Grass = 3, Wood = 4, None = 255;

    public float pollSeconds = 0.1f;
    public float reach = 24f;               // remote players farther than this are skipped (the sources' Far)
    public float groundRay = 0.45f;         // feet must be this close to a surface to count as walking
    public float strideMin = 0.62f, strideMax = 1.15f, stridePerSpeed = 0.11f;
    public float localVolume = 0.44f, remoteVolume = 0.8f;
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
