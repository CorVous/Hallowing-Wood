using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.Rendering;
using VRC.SDKBase;
using VRC.Udon;

// Profiling walkthrough (Cor 12-05: "a much more methodical profiler"). Test builds only (PerfProbe -perfMode profile).
// At each spot: settle, measure the baseline, then switch each system off in turn (or on, for systems that are extra
// load such as the stand-in avatars), measure, switch it back. The frame-time change is that system's cost there.
// Log lines (parsed by Campsite/tools/prof_report.py):
//   [Prof] begin spots=N systems=a,b,c
//   [Prof] spot i name
//   [Prof] m spot=i sys=<name|base> state=off|on ms=avg worst=max frames=n t=<Time.realtimeSinceStartup>
//   [Prof] done
// Systems are lists of GameObjects to SetActive and UdonBehaviours to enable/disable, flattened with start indices.
// sysKind: 0 = switch off to measure (cost = base - off), 1 = switch on to measure (cost = on - base), 2 = camera
// depth texture (VRChat screen camera) off.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PerfProfiler : UdonSharpBehaviour
{
    public Vector3[] spots;
    public Quaternion[] facing;
    public string[] spotNames;
    public string[] sysNames;
    public int[] sysKind;
    public int[] objStart;          // sysNames.Length + 1 entries
    public GameObject[] objs;
    public int[] ubStart;           // sysNames.Length + 1 entries
    public UdonBehaviour[] ubs;
    public int[] behStart;          // sysNames.Length + 1 entries: other components (VRCObjectSync, VRCPickup...) to switch
    public Behaviour[] behs;
    public int[] rendStart; public Renderer[] rends;     // renderers to switch (Renderer is not a Behaviour)
    public int[] colStart; public Collider[] cols;       // colliders to switch
    // (LODGroup is not exposed to Udon at all: no LOD group switches)
    public int[] rbStart; public Rigidbody[] rbs;        // rigidbodies: "off" = kinematic (no physics), "on" = as they were
    public float startDelay = 20f, settle = 3f, measure = 3f, switchSettle = 1.2f;

    int spot = -1, sys = -1;        // sys -1: baseline
    bool measuring; float sum, worst; int frames;

    void Start()
    {
        // load-type systems start switched off
        for (int s = 0; s < sysNames.Length; s++) if (sysKind[s] == 1) Set(s, false);
        SendCustomEventDelayedSeconds(nameof(_Begin), startDelay);
    }

    void Update()
    {
        if (!measuring) return;
        float dt = Time.unscaledDeltaTime;
        sum += dt; frames++; if (dt > worst) worst = dt;
    }

    // census: for every system with Udon behaviours, how many of them are live, by the name of their object's parent
    // and grandparent (e.g. "hidden < Potatoes"), so "what is really on at runtime" can be read from the log
    void Census()
    {
        for (int s = 0; s < sysNames.Length; s++)
        {
            if (ubStart[s + 1] - ubStart[s] == 0) continue;
            DataDictionary d = new DataDictionary();
            for (int i = ubStart[s]; i < ubStart[s + 1]; i++)
            {
                UdonBehaviour u = ubs[i];
                if (u == null || !u.enabled || !u.gameObject.activeInHierarchy) continue;
                Transform p = u.transform.parent; Transform gp = p != null ? p.parent : null;
                Transform top = u.transform; while (top.parent != null) top = top.parent;
                string k = top.name + ": " + (p != null ? p.name : "-") + " < " + (gp != null ? gp.name : "-");
                d[k] = d.ContainsKey(k) ? d[k].Int + 1 : 1;
            }
            DataList keys = d.GetKeys();
            string line = "[Prof] census sys=" + sysNames[s] + ":";
            for (int k = 0; k < keys.Count; k++) line += " " + keys[k].String + "=" + d[keys[k]].Int + ";";
            Debug.Log(line);
        }
    }

    public void _Begin()
    {
        Census();
        string all = ""; for (int s = 0; s < sysNames.Length; s++) all += (s > 0 ? "," : "") + sysNames[s];
        Debug.Log("[Prof] begin spots=" + spots.Length + " systems=" + all);
        // what is really live at runtime (pools switch their items off): active objects / active+enabled behaviours per system
        for (int s = 0; s < sysNames.Length; s++)
        {
            int ao = 0, au = 0;
            int kids = 0, kidsOn = 0;
            for (int i = objStart[s]; i < objStart[s + 1]; i++)
            {
                if (objs[i] == null) continue;
                if (objs[i].activeInHierarchy) ao++;
                Transform tr = objs[i].transform;
                for (int c = 0; c < tr.childCount; c++) { kids++; if (tr.GetChild(c).gameObject.activeSelf) kidsOn++; }
            }
            for (int i = ubStart[s]; i < ubStart[s + 1]; i++) if (ubs[i] != null && ubs[i].enabled && ubs[i].gameObject.activeInHierarchy) au++;
            Debug.Log("[Prof] live sys=" + sysNames[s] + " objs=" + ao + "/" + (objStart[s + 1] - objStart[s]) + " ubs=" + au + "/" + (ubStart[s + 1] - ubStart[s]) + " children=" + kidsOn + "/" + kids);
        }
        spot = -1; NextSpot();
    }

    void NextSpot()
    {
        spot++;
        if (spot >= spots.Length) { Debug.Log("[Prof] done"); return; }
        var me = Networking.LocalPlayer;
        if (me != null) me.TeleportTo(spots[spot], facing[spot]);
        Debug.Log("[Prof] spot " + spot + " " + spotNames[spot]);
        sys = -1;
        SendCustomEventDelayedSeconds(nameof(_StartMeasure), settle);
    }

    public void _StartMeasure()
    {
        sum = 0; worst = 0; frames = 0; measuring = true;
        SendCustomEventDelayedSeconds(nameof(_EndMeasure), measure);
    }

    public void _EndMeasure()
    {
        measuring = false;
        string name = sys < 0 ? "base" : sysNames[sys];
        string state = sys < 0 ? "on" : (sysKind[sys] == 1 ? "on" : "off");
        float avg = frames > 0 ? sum / frames : 0f;
        Debug.Log("[Prof] m spot=" + spot + " sys=" + name + " state=" + state + " ms=" + (avg * 1000f).ToString("F3") +
                  " worst=" + (worst * 1000f).ToString("F2") + " frames=" + frames + " t=" + Time.realtimeSinceStartup.ToString("F2"));
        if (sys >= 0) Restore(sys);
        sys++;
        if (sys >= sysNames.Length) { NextSpot(); return; }
        Apply(sys);
        SendCustomEventDelayedSeconds(nameof(_StartMeasure), switchSettle);
    }

    void Apply(int s) { if (sysKind[s] == 1) Set(s, true); else if (sysKind[s] == 2) Depth(false); else Set(s, false); }
    void Restore(int s) { if (sysKind[s] == 1) Set(s, false); else if (sysKind[s] == 2) Depth(true); else Set(s, true); }

    // off: remember what was on and switch it off; on: put back only what was on (pool items and ItemTicks that were
    // off stay off, so a restore never wakes parked copies)
    bool[] wasObj, wasUb, wasBeh, wasRend, wasCol, wasDyn, wasDetect, wasInterp;
    void Set(int s, bool on)
    {
        if (wasObj == null)
        {
            wasObj = new bool[objs.Length]; wasUb = new bool[ubs.Length]; wasBeh = new bool[behs != null ? behs.Length : 0];
            wasRend = new bool[rends != null ? rends.Length : 0]; wasCol = new bool[cols != null ? cols.Length : 0]; wasDyn = new bool[rbs != null ? rbs.Length : 0]; wasDetect = new bool[wasDyn.Length]; wasInterp = new bool[wasDyn.Length];
        }
        if (sysKind[s] == 1)
        {
            // load-type (avatars): plain on/off
            for (int i = objStart[s]; i < objStart[s + 1]; i++) if (objs[i] != null) objs[i].SetActive(on);
            return;
        }
        for (int i = objStart[s]; i < objStart[s + 1]; i++) if (objs[i] != null) { if (!on) { wasObj[i] = objs[i].activeSelf; objs[i].SetActive(false); } else if (wasObj[i]) objs[i].SetActive(true); }
        for (int i = ubStart[s]; i < ubStart[s + 1]; i++) if (ubs[i] != null) { if (!on) { wasUb[i] = ubs[i].enabled; ubs[i].enabled = false; } else if (wasUb[i]) ubs[i].enabled = true; }
        if (behStart != null) for (int i = behStart[s]; i < behStart[s + 1]; i++) if (behs[i] != null) { if (!on) { wasBeh[i] = behs[i].enabled; behs[i].enabled = false; } else if (wasBeh[i]) behs[i].enabled = true; }
        if (rendStart != null) for (int i = rendStart[s]; i < rendStart[s + 1]; i++) if (rends[i] != null) { if (!on) { wasRend[i] = rends[i].enabled; rends[i].enabled = false; } else if (wasRend[i]) rends[i].enabled = true; }
        if (colStart != null) for (int i = colStart[s]; i < colStart[s + 1]; i++) if (cols[i] != null) { if (!on) { wasCol[i] = cols[i].enabled; cols[i].enabled = false; } else if (wasCol[i]) cols[i].enabled = true; }
        // (LODGroup.enabled is not exposed to Udon: LOD groups cannot be switched from here)
        if (rbStart != null) for (int i = rbStart[s]; i < rbStart[s + 1]; i++) if (rbs[i] != null) { if (!on) { wasDyn[i] = !rbs[i].isKinematic; wasDetect[i] = rbs[i].detectCollisions; wasInterp[i] = rbs[i].interpolation != RigidbodyInterpolation.None; rbs[i].isKinematic = true; rbs[i].detectCollisions = false; rbs[i].interpolation = RigidbodyInterpolation.None; } else { if (wasInterp[i]) rbs[i].interpolation = RigidbodyInterpolation.Interpolate; rbs[i].detectCollisions = wasDetect[i]; if (wasDyn[i]) rbs[i].isKinematic = false; } }
    }

    void Depth(bool on)
    {
        VRCCameraSettings cam = VRCCameraSettings.ScreenCamera;
        if (cam != null) cam.DepthTextureMode = on ? DepthTextureMode.Depth : DepthTextureMode.None;
    }
}
