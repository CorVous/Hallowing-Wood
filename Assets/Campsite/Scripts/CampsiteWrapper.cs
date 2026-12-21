using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// "Lost in the woods": walk out past the wrap line on any side and you come back in on the opposite side, same facing
// and speed (local only). The last 15 m of each side copy the other side's ground, so nothing around the player changes.
// Near the line the fog thickens for this player, and the patched RED_SIM resolve adds a white-out band along every
// line from the shader globals set in _EdgeFog (0 = off, also what the shader sees if this never runs).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampsiteWrapper : UdonSharpBehaviour
{
    [Header("Wrap (set by CampsiteWrap.Build)")]
    public float line = 285f;          // |x| or |z| past line + hysteresis wraps
    public float hysteresis = 1f;      // lands 1 m inside the other line: 2 m of walking back before it wraps again
    public float period = 570f;        // 2 x line
    public float liftX = 17.1f;        // the west band is this much higher than the east one
    public float liftZ = 0f;           // the north band minus the south one

    [Header("Edge fog (RED_SIM VolumetricFogManager)")]
    public UdonBehaviour fog;
    public float fogNearVis = 10f;     // metres seen (5 % left) standing on the line
    public float fogBandVis = 40f;     // ...and fogBand metres inside it (linear in between)
    public float fogBand = 60f;
    public float fogFadeEnd = 160f;    // from fogBand to here the extra fog eases out (log scale) to nothing
    public float fogFloor = 0.004f;    // the eased density ends under any authored one, so the authored fog takes over

    [Header("White-out band (needs Tools/redsim_fog_edgefog.py on the RED_SIM resolve shader)")]
    public bool edgeOn = true;
    public float edgeRamp = 24f;       // metres inside the line where the band starts
    public float edgeSigma = 12f;      // extinction per metre at the line: 95 % gone in 25 cm
    public Color edgeColor = new Color(0.35f, 0.37f, 0.35f, 1f); // linear; only when the fog has no medium (it uses the medium's own colour)
    public float edgeBright = 1f;      // the band's colour x this: raise it if the band reads darker than the lit fog in front of it

    // The poll only sets a target; _Ease moves the density there frame by frame (time constant `ease`), and CampLights /
    // CampGraphics call _Refog() right after they write a density, so the fog manager only sees the combined value.
    public float ease = 0.35f;

    // Performance (set by CampGraphics) has only Unity's exponential fog: this drives RenderSettings.fogDensity from the
    // eye (perfBase above the lake basin's layer split, perfLake in it, at least the edge curve near a line). Unity's fog
    // never reaches the skybox, so the edge's share also goes to skyDome through the global _UdonCampSkyFog.
    [Header("Performance fog (Unity exponential)")]
    public bool performance;
    public float perfBase = 0.06f, perfLake = 0.12f;
    // 12-20 Cor: Performance fog matched by eye to the volumetric fog. That one fades like exp(-(k d)^2) (black test
    // cards at 3 to 120 m, k about 0.035), so Unity fog runs in ExponentialSquared and every density from here is
    // scaled by PerfScale (0.035 / 0.06). The volumetric fog also looks darker than its BottomColor: PerfTint.
    const float PerfScale = 0.583f, PerfTintR = 0.82f, PerfTintG = 0.83f, PerfTintB = 0.81f;
    public Color _PerfFogColor(Color c) { return new Color(c.r * PerfTintR, c.g * PerfTintG, c.b * PerfTintB, 1f); }
    public float perfNearVis = 1f, perfBandVis = 40f;
    public GameObject skyDome;

    float baseTop, baseBottom, wroteTop = -1f, wroteBottom = -1f;
    float tgtS, curS, tgtP, curP = -1f, tgtE, curE, layerY = -6.9f, layerFade = 6f;
    int skyFogId = -1, skyHorizonId = -1;
    bool easing, layerRead;
    bool applied, pending;
    Vector3 lastFrom;
    float pauseUntil;

    void Start()
    {
        _EdgeFog();
        SendCustomEventDelayedSeconds(nameof(_Poll), 1f);
    }

    // the band's numbers for the patched fog shader; call again after changing the fields at runtime
    public void _EdgeFog()
    {
        VRCShader.SetGlobalVector(VRCShader.PropertyToID("_UdonCampEdgeFog"), new Vector4(line, Mathf.Max(edgeRamp, 0.5f), edgeSigma, edgeOn ? 1f : 0f));
        VRCShader.SetGlobalVector(VRCShader.PropertyToID("_UdonCampEdgeFogColor"), new Vector4(edgeColor.r, edgeColor.g, edgeColor.b, Mathf.Max(edgeBright, 0.01f)));
    }

    public void _Poll()
    {
        float next = 1f;
        VRCPlayerApi lp = Networking.LocalPlayer;
        if (Utilities.IsValid(lp))
        {
            Vector3 p = lp.GetPosition();
            Wrap(lp, p);
            p = lp.GetPosition();
            float a = line - Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.z));   // metres inside the nearest line
            Targets(a, lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position.y);
            next = a < fogFadeEnd + 10f ? 0.2f : (performance ? 0.5f : (a < 230f ? 1f : 2f));
        }
        SendCustomEventDelayedSeconds(nameof(_Poll), next);
    }

    void Targets(float a, float eyeY)
    {
        tgtS = EdgeSigma(a, fogNearVis, fogBandVis);
        if (performance)
        {
            if (!layerRead && fog != null)
            {
                object bh = fog.GetProgramVariable("BetweenHeight"); object bf = fog.GetProgramVariable("BetweenFade");
                if (bh != null) layerY = (float)bh; if (bf != null) layerFade = Mathf.Max((float)bf, 0.5f);
                layerRead = true;
            }
            float w = Mathf.SmoothStep(0f, 1f, (eyeY - layerY) / layerFade);   // 0 in the lake's basin, 1 above it
            tgtE = EdgeSigma(a, perfNearVis, perfBandVis);
            tgtP = Mathf.Max(Mathf.Lerp(perfLake, perfBase, w), tgtE);
            if (fog != null) { object bc = fog.GetProgramVariable("BottomColor"); if (bc != null) RenderSettings.fogColor = _PerfFogColor((Color)bc); }
        }
        else tgtE = 0f;
        if (!easing && (tgtS != curS || tgtE != curE || (performance && tgtP != curP)))
        {
            easing = true;
            SendCustomEventDelayedFrames(nameof(_Ease), 1);
        }
    }

    public void _Ease()
    {
        float k = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(ease, 0.01f));
        curS = Near(curS, tgtS, k);
        ApplyFog(curS);
        if (performance)
        {
            curP = curP < 0f ? tgtP : Near(curP, tgtP, k);
            RenderSettings.fogDensity = curP * PerfScale;
        }
        curE = Near(curE, tgtE, k);
        SkyFog();
        easing = curS != tgtS || curE != tgtE || (performance && curP != tgtP);
        if (easing) SendCustomEventDelayedFrames(nameof(_Ease), 1);
    }

    // eased step that lands exactly on the target once within 0.5 %
    float Near(float c, float t, float k)
    {
        float n = c + (t - c) * k;
        return Mathf.Abs(t - n) <= 0.005f * Mathf.Max(t, c) + 1e-6f ? t : n;
    }

    // CampLights (day / night) and CampGraphics (mode) call this right after writing a fog density, so the edge's share
    // goes back on in the same frame. _Snap (a graphics mode switch) lands both densities at once instead of easing.
    public void _Refog() { ApplyFog(curS); }
    public void _Snap()
    {
        VRCPlayerApi lp = Networking.LocalPlayer;
        if (!Utilities.IsValid(lp)) return;
        Vector3 p = lp.GetPosition();
        Targets(line - Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.z)), lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position.y);
        curS = tgtS; curP = tgtP; curE = tgtE;
        ApplyFog(curS);
        if (performance) RenderSettings.fogDensity = curP * PerfScale;
        SkyFog();
    }

    void SkyFog()
    {
        if (skyFogId < 0) skyFogId = VRCShader.PropertyToID("_UdonCampSkyFog");
        float e = performance ? curE : 0f;
        VRCShader.SetGlobalFloat(skyFogId, e);
        // 12-20 Cor: the horizon band is on in every mode; the dome draws in unity_FogColor, so keep that set
        if (skyHorizonId < 0) skyHorizonId = VRCShader.PropertyToID("_UdonCampSkyHorizon");
        VRCShader.SetGlobalFloat(skyHorizonId, 1f);
        if (!performance && fog != null) { object bc = fog.GetProgramVariable("BottomColor"); if (bc != null) RenderSettings.fogColor = _PerfFogColor((Color)bc); }
        bool on = true;
        if (skyDome != null && skyDome.activeSelf != on) skyDome.SetActive(on);
    }

    void Wrap(VRCPlayerApi lp, Vector3 p)
    {
        if (Time.time < pauseUntil) return;
        float lim = line + hysteresis;
        Vector3 d = Vector3.zero;
        if (p.x > lim) { d.x = -period; d.y += liftX; }
        else if (p.x < -lim) { d.x = period; d.y -= liftX; }
        if (p.z > lim) { d.z = -period; d.y -= liftZ; }
        else if (p.z < -lim) { d.z = period; d.y += liftZ; }
        if (d.x == 0f && d.z == 0f) { pending = false; return; }
        if (pending)
        {   // still outside where the last wrap left from: the teleport did not take (a station, a seat): leave them be
            pending = false;
            if ((p - lastFrom).sqrMagnitude < 9f) { pauseUntil = Time.time + 10f; return; }
        }
        // the playspace origin moved by the offset: head, hands and facing stay exactly where they were (VR and desktop)
        VRCPlayerApi.TrackingData origin = lp.GetTrackingData(VRCPlayerApi.TrackingDataType.Origin);
        Vector3 v = lp.GetVelocity();
        lp.TeleportTo(origin.position + d, origin.rotation, VRC_SceneDescriptor.SpawnOrientation.AlignRoomWithSpawnPoint, false);
        lp.SetVelocity(v);
        lastFrom = p;   // the next poll finds them ~570 m from here if the teleport took
        pending = true;
    }

    // extinction per metre the edge wants here (0: no say)
    float EdgeSigma(float a, float nearVis, float bandVis)
    {
        if (a >= fogFadeEnd) return 0f;
        if (a <= fogBand)
        {
            float vis = nearVis + (bandVis - nearVis) * Mathf.Max(a, 0f) / fogBand;
            return 3f / vis;
        }
        float t = Mathf.SmoothStep(0f, 1f, (a - fogBand) / (fogFadeEnd - fogBand));
        return Mathf.Exp(Mathf.Lerp(Mathf.Log(3f / bandVis), Mathf.Log(fogFloor), t));
    }

    // Both layers' densities raised to at least the edge's, the authored (or day/night, CampLights) values kept as the
    // base: a value someone else wrote since our last write becomes the new base.
    void ApplyFog(float s)
    {
        if (fog == null || performance) return;   // Performance: the volumetric fog is off
        if (s <= 0f && !applied) return;
        object ot = fog.GetProgramVariable("TopDensity");
        object ob = fog.GetProgramVariable("BottomDensity");
        if (ot == null || ob == null) return;
        float curT = (float)ot, curB = (float)ob;
        if (!applied || curT != wroteTop) baseTop = curT;
        if (!applied || curB != wroteBottom) baseBottom = curB;
        float t, b;
        if (s <= 0f) { t = baseTop; b = baseBottom; applied = false; }
        else { t = Mathf.Max(baseTop, s); b = Mathf.Max(baseBottom, s); applied = true; }
        if (t != curT || b != curB)
        {
            fog.SetProgramVariable("TopDensity", t);
            fog.SetProgramVariable("BottomDensity", b);
            fog.SendCustomEvent("MarkFogSettingsDirty");
        }
        wroteTop = t; wroteBottom = b;
    }
}
