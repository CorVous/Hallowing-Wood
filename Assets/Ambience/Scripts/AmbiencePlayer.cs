using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Nature ambience for the campsite world, local to each player (nothing synced). Built by CampsiteAmbience.Setup()
// (Assets/Ambience/Editor). No Update: it polls the listener's head 4 times a second and
//  - fades the forest beds (2D loops): the day bed (wind and small birds) by day when dry, the wind bed (no birds) at
//    night and in the rain, by CampLights.level (0 day .. 1 night) and CampLights.rainLevel (0 dry .. 1 rain),
//  - slides the river sources to the river point nearest the listener (plus two more up and down the river),
//  - glides the lake lapping (and the night frogs) towards the nearest shore point (Cor 12-02 21:32 #5, "it kind of
//    randomly switches from my left to my right": the source used to jump to whichever shore point was nearest the
//    4 m grid cell, so standing by the water it hopped from one side of the head to the other. Now a new shore point
//    is only taken when it is clearly nearer than the current one, the source never comes closer than lakeMinDist
//    (a small step can't swing it across the head), it glides there over a couple of seconds, and the scene gives it
//    a wide volumetric radius so near the water it is a broad sound, not a point),
//  - every 20-60 s plays one bird call at a random spot 12-40 m away, up in the trees: songbirds only by day and when
//    it is not raining (Cor 12-02 round 3 #15), an owl at night (less often), rain or not.
// River and shore points and their nearest-point grids are baked by the editor setup, so a poll is a grid lookup and
// a 13-point refine. Sources out of reach are paused, so they cost nothing in the mixer.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class AmbiencePlayer : UdonSharpBehaviour
{
    public float pollSeconds = 0.25f;
    public float volGain = 1f;              // the player's Nature volume (set by CampVolume, the board by the bus): times every loop and call

    [Header("Forest beds (2D loops)")]
    public AudioSource dayBed;
    public AudioSource nightBed;            // the wind bed (bed_wind: no birds), at night and in the rain
    public float dayBedVolume = 0.2f, nightBedVolume = 0.16f;

    [Header("River: points along the water every 2 m, nearest-point grid")]
    public Vector3[] riverPts;
    public int[] riverGrid;                 // per cell: index of the river point nearest its centre, -1 when out of reach
    public float riverGridX, riverGridZ, riverCell = 8f;
    public int riverGridW, riverGridH;
    public AudioSource[] riverSources;      // [0] at the nearest point, the others offset along the river
    public int[] riverOffsets;              // in river points (2 m each)
    public float[] riverVolumes;
    public float riverReach = 75f;          // paused when the river is farther than this

    [Header("Lake: shore points, nearest-point grid")]
    public Vector3[] shorePts;
    public int[] shoreGrid;
    public float shoreGridX, shoreGridZ, shoreCell = 4f;
    public int shoreGridW, shoreGridH;
    public AudioSource lakeSource;
    public AudioSource frogSource;          // night only: tree frogs at the shore
    public float lakeVolume = 0.22f, frogVolume = 0.2f;
    public float lakeReach = 45f;
    public float lakeSwitch = 3f;           // a new nearest shore point must be this much nearer than the current one
    public float lakeMinDist = 5f;          // the source keeps at least this far from the head, on the shore point's bearing
    public float lakeGlide = 1.5f;          // seconds: how fast the source follows its target (exponential)

    [Header("Bird calls (3D one-shots)")]
    public AudioSource[] birdPool;
    public AudioClip[] dayCalls;
    public AudioClip[] nightCalls;
    public float dayGapMin = 20f, dayGapMax = 60f, nightGapMin = 35f, nightGapMax = 110f;
    public float birdVolumeMin = 0.3f, birdVolumeMax = 0.5f;
    public float birdDistMin = 12f, birdDistMax = 40f, birdHeightMin = 3f, birdHeightMax = 14f;

    [Header("Day/night and rain: CampLights (Assets/Lights), read by name")]
    public UdonBehaviour dayNight;          // its public floats `level` (0 day .. 1 night) and `rainLevel` (0 dry .. 1 rain)
    public string dayNightObject = "DayNightSwitch";

    float level, rain;
    float birdTimer;
    int birdAt;
    int lastCall = -1;
    bool lookedForDayNight;
    int lakeAt = -1;                        // the shore point the lake sound follows
    Vector3 lakePos; bool lakePlaced;

    void Start()
    {
        birdTimer = Random.Range(6f, 18f);   // the first call soon after joining
        StartLoop(dayBed); StartLoop(nightBed);
        if (riverSources != null) for (int i = 0; i < riverSources.Length; i++) StartLoop(riverSources[i]);
        StartLoop(lakeSource); StartLoop(frogSource);
        SendCustomEventDelayedSeconds(nameof(_Poll), Random.Range(0.1f, pollSeconds + 0.1f));
    }

    // every loop starts at a random point of its clip, so copies of one clip never play in step
    void StartLoop(AudioSource s)
    {
        if (s == null || s.clip == null) return;
        s.time = Random.Range(0f, s.clip.length * 0.95f);
        s.volume = 0f;
        s.Play();
        s.Pause();
    }

    public void _Poll()
    {
        SendCustomEventDelayedSeconds(nameof(_Poll), pollSeconds);
        VRCPlayerApi lp = Networking.LocalPlayer;
        if (!Utilities.IsValid(lp)) return;
        Vector3 head = lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        ReadLevel();
        float day = (1f - level) * (1f - rain);   // the birds' bed: daytime and dry
        SetLoop(dayBed, dayBedVolume * day);
        SetLoop(nightBed, nightBedVolume * (1f - day));
        River(head);
        Lake(head);
        Birds(head);
    }

    void ReadLevel()
    {
        if (dayNight == null && !lookedForDayNight)
        {
            lookedForDayNight = true;
            GameObject g = GameObject.Find(dayNightObject);
            if (g != null) dayNight = (UdonBehaviour)g.GetComponent(typeof(UdonBehaviour));
        }
        if (dayNight == null) { level = 0f; rain = 0f; return; }
        object v = dayNight.GetProgramVariable("level");
        if (v != null) level = Mathf.Clamp01((float)v);
        object r = dayNight.GetProgramVariable("rainLevel");
        if (r != null) rain = Mathf.Clamp01((float)r);
    }

    // a loop's volume; paused when silent (a paused source costs nothing), resumed where it was
    void SetLoop(AudioSource s, float v)
    {
        if (s == null) return;
        v *= volGain;
        if (v < 0.003f) { if (s.isPlaying) s.Pause(); return; }
        s.volume = v;
        if (!s.isPlaying) { s.UnPause(); if (!s.isPlaying) s.Play(); }
    }

    int GridAt(Vector3 p, int[] grid, float x0, float z0, float cell, int w, int h)
    {
        if (grid == null) return -1;
        int gx = Mathf.FloorToInt((p.x - x0) / cell), gz = Mathf.FloorToInt((p.z - z0) / cell);
        if (gx < 0 || gz < 0 || gx >= w || gz >= h) return -1;
        return grid[gz * w + gx];
    }

    void River(Vector3 head)
    {
        if (riverSources == null || riverPts == null) return;
        int i = GridAt(head, riverGrid, riverGridX, riverGridZ, riverCell, riverGridW, riverGridH);
        float best = 1e9f;
        if (i >= 0)
        {
            // the grid gives the point nearest the cell's centre: refine along the river (the points are in order)
            int n = riverPts.Length, lo = Mathf.Max(0, i - 6), hi = Mathf.Min(n - 1, i + 6);
            for (int k = lo; k <= hi; k++)
            {
                float dx = riverPts[k].x - head.x, dz = riverPts[k].z - head.z, d = dx * dx + dz * dz;
                if (d < best) { best = d; i = k; }
            }
        }
        bool near = i >= 0 && best < riverReach * riverReach;
        for (int s = 0; s < riverSources.Length; s++)
        {
            AudioSource a = riverSources[s];
            if (a == null) continue;
            if (!near) { SetLoop(a, 0f); continue; }
            int j = Mathf.Clamp(i + riverOffsets[s], 0, riverPts.Length - 1);
            a.transform.position = riverPts[j];
            // r31 (Cor 12-04: "it feels like I'm hearing it from a single point when I'm next to it"): close to the water
            // each source spreads wide and is partly unpositioned, so the river surrounds you along its length instead of
            // sitting in one spot; farther off it narrows back to a placed sound
            float ddx = riverPts[j].x - head.x, ddz = riverPts[j].z - head.z;
            float dist = Mathf.Sqrt(ddx * ddx + ddz * ddz);
            a.spread = Mathf.Lerp(220f, 70f, Mathf.Clamp01((dist - 4f) / 24f));
            a.spatialBlend = Mathf.Lerp(0.55f, 1f, Mathf.Clamp01((dist - 3f) / 14f));
            SetLoop(a, riverVolumes[s]);
        }
    }

    void Lake(Vector3 head)
    {
        if (shorePts == null) return;
        int i = GridAt(head, shoreGrid, shoreGridX, shoreGridZ, shoreCell, shoreGridW, shoreGridH);
        if (i < 0) { SetLoop(lakeSource, 0f); SetLoop(frogSource, 0f); lakeAt = -1; lakePlaced = false; return; }
        // hysteresis: keep the current shore point until the grid's pick is clearly nearer (or the current one is out of reach)
        if (lakeAt < 0 || lakeAt >= shorePts.Length) lakeAt = i;
        else if (i != lakeAt)
        {
            float dNew = Flat(shorePts[i] - head), dOld = Flat(shorePts[lakeAt] - head);
            if (dNew < dOld - lakeSwitch || dOld > lakeReach) lakeAt = i;
        }
        Vector3 p = shorePts[lakeAt];
        // not closer than lakeMinDist: pushed out along its bearing from the head (keep the last bearing when on top of it)
        Vector3 d = p - head; d.y = 0f;
        float m = d.magnitude;
        if (m < lakeMinDist)
        {
            if (m > 0.3f) p = head + d * (lakeMinDist / m);
            else if (lakePlaced)
            {
                Vector3 o = lakePos - head; o.y = 0f;
                float om = o.magnitude;
                if (om > 0.01f) p = head + o * (lakeMinDist / om);
            }
            p.y = shorePts[lakeAt].y;
        }
        // glide: exponential follow, so a change of point is a slow pan, never a jump
        if (!lakePlaced) { lakePos = p; lakePlaced = true; }
        else lakePos = Vector3.Lerp(lakePos, p, 1f - Mathf.Exp(-pollSeconds / Mathf.Max(0.05f, lakeGlide)));
        if (lakeSource != null) lakeSource.transform.position = lakePos;
        if (frogSource != null) frogSource.transform.position = lakePos;
        SetLoop(lakeSource, lakeVolume);
        SetLoop(frogSource, frogVolume * level);
    }

    float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    void Birds(Vector3 head)
    {
        birdTimer -= pollSeconds;
        if (birdTimer > 0f) return;
        bool night = level > 0.5f;
        AudioClip[] set = night ? nightCalls : dayCalls;
        birdTimer = night ? Random.Range(nightGapMin, nightGapMax) : Random.Range(dayGapMin, dayGapMax);
        if (!night && rain > 0.5f) return;   // songbirds keep quiet in the rain (owls call at night anyway)
        if (set == null || set.Length == 0 || birdPool == null || birdPool.Length == 0) return;
        int c = Random.Range(0, set.Length);
        if (c == lastCall && set.Length > 1) c = (c + 1 + Random.Range(0, set.Length - 1)) % set.Length;   // never the same call twice running
        lastCall = c;
        AudioSource a = birdPool[birdAt];
        birdAt = (birdAt + 1) % birdPool.Length;
        if (a == null || set[c] == null) return;
        float ang = Random.Range(0f, 6.2832f), d = Random.Range(birdDistMin, birdDistMax);
        a.transform.position = head + new Vector3(Mathf.Cos(ang) * d, Random.Range(birdHeightMin, birdHeightMax), Mathf.Sin(ang) * d);
        a.clip = set[c];
        a.volume = Random.Range(birdVolumeMin, birdVolumeMax) * volGain;
        a.pitch = Random.Range(0.96f, 1.04f);
        a.Play();
    }
}
