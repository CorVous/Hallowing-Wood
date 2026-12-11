using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// "Lost in the woods" (Cor 12-02): walk out past the wrap line on any side and you come back in on the opposite side,
// same facing and speed. Local only, nothing synced. The ground in the last 15 m of each side is a copy of the other
// side's (CampsiteWrap, editor), the west band 17.1 m higher (the map's west-high tilt), so the jump also lifts or
// drops the player by that much and nothing around them changes. Near the line the RED_SIM fog thickens for this
// player only (visibility ~10 m at the line, back to the authored fog ~160 m in), so the terrain's end and anyone
// popping in or out stay hidden.
// Cost: one poll, 5 Hz within ~170 m of a line, 1 Hz further in, 0.5 Hz deep inside (camp; 2 Hz in Performance);
// per-frame work only while a fog density eases to a new value.
//
// The white-out band (Cor 12-03: "make it so thick that I can't see anything at all ... can't even see a foot ahead"):
// the density above is one number for the whole fog, so standing back from the line you could still see into the edge.
// The RED_SIM fog resolve is patched (Tools/redsim_fog_edgefog.py) to add a band of its own along every line: its
// extinction rises as u^2 over the last edgeRamp metres inside the line (u 0 -> 1) to edgeSigma per metre at the line
// and stays there past it, in the fog's own colour. It is worked out in closed form along each view ray (four sides,
// a few ALU in the fog pass that runs anyway: no extra pass, no extra texture). With the defaults the fog closes in
// over ~15 m: ~9 m visibility 20 m from the line, ~1 m at 10 m, under 30 cm at the line, and from further in the band
// is opaque ~8 m into it, so nothing past the line ever shows. This behaviour only hands the band its numbers
// (shader globals, once at start; 0 = off, which is also what the shader sees if this never runs).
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

    // 12-11 (Cor: "the flickering fog by the lake is really rough again"): the lake's east half lies inside the edge
    // fade (|x| > 125). The poll used to write a new density every 0.2 s, so walking there the whole view's fog stepped
    // 5 times a second, and CampLights' day / night fade (10 Hz, authored density) and this poll (raised density)
    // overwrote each other in turn. Now the poll only sets a target, _Ease moves the density there frame by frame
    // (time constant `ease`), and CampLights / CampGraphics call _Refog() right after they write a density, in the
    // same frame, so the fog manager only ever sees the combined value.
    public float ease = 0.35f;

    // 12-11 (Cor: "the fog on performance needs to get thicker by the lake like normal as well as on the edges (super
    // duper thick)"): Performance has no volumetric fog, only Unity's exponential fog: one density for the whole view.
    // CampGraphics sets `performance` and this drives RenderSettings.fogDensity from the eye: perfBase up high,
    // perfLake down in the lake's basin (the volumetric fog's own bottom / top layer split: BetweenHeight +
    // BetweenFade, read from the fog manager), and near a wrap line at least the edge curve with perfNearVis metres
    // seen at the line and perfBandVis fogBand metres in (the same 40 m as Full there, so the dock reads as in Full).
    // Unity's fog never reaches the skybox, so the edge's share also goes to skyDome (Campsite/Sky Fog Dome, one
    // draw, on only in Performance near a line) through the global _UdonCampSkyFog, and the sky fills with fog too.
    // The fog colour follows the volumetric fog's bottom colour (day / night) on every poll.
    // Cost: the poll (2 Hz, 5 Hz near a line) and a few writes per frame only while a density is easing.
    [Header("Performance fog (Unity exponential)")]
    public bool performance;
    public float perfBase = 0.06f, perfLake = 0.12f;
    public float perfNearVis = 1f, perfBandVis = 40f;
    public GameObject skyDome;

    float baseTop, baseBottom, wroteTop = -1f, wroteBottom = -1f;
    float tgtS, curS, tgtP, curP = -1f, tgtE, curE, layerY = -6.9f, layerFade = 6f;
    int skyFogId = -1;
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
            if (fog != null) { object bc = fog.GetProgramVariable("BottomColor"); if (bc != null) RenderSettings.fogColor = (Color)bc; }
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
            RenderSettings.fogDensity = curP;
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
        if (performance) RenderSettings.fogDensity = curP;
        SkyFog();
    }

    void SkyFog()
    {
        if (skyFogId < 0) skyFogId = VRCShader.PropertyToID("_UdonCampSkyFog");
        float e = performance ? curE : 0f;
        VRCShader.SetGlobalFloat(skyFogId, e);
        bool on = e > 1e-4f;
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
