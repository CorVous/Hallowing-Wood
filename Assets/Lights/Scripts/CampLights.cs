using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCLightVolumes;

// The camp options board, for everyone in the instance. Two synced switches, each with its own fade:
// - day / night (`night`, 60 s): sun, ambient, sky, sky reflections, the volumetric fog's colour and the brightness of
//   the lights in it (its density stays, Cor 12-03 #22), and the rain's sky light and glint threshold (#21);
// - lights: always on since Cor 12-03 (#7, "lamps just stay on"): the street lamps, the tent lantern and the picnic-table
//   lanterns are lit day and night and nothing turns them off (the lights switch and its board row are gone);
// - rain (`raining`, 60 s): RED_SIM GPU Rain's WeatherIntensity (drops, splashes, ripples and its rain sound all
//   follow it) and the fire kit's FireManager.rain (wet fuel, rain on open fires).
// Synced (Manual): whoever switches takes ownership and sends every switch's state, the level its fade starts
// from and the server time it started, so every client (late joiners too) computes the same levels at the same
// moment. Carried lanterns (the crates' pools) are not on the lights switch: their own Use lights and puts them out.
// The green light at the end of the lake dock is always on (Cor 12-02).
// Light: every fixed VRC Light Volumes point light's Intensity = its base intensity x its switch level, and nothing
// else: no distance boost since Cor 12-02 round 3 #10 (it re-scaled every light twice a second as you moved, which
// read as shimmer; the lights' own reach is bigger instead, CampLightsSetup). Lanterns (CampLantern) drive their own
// light and fade. Glow: the switched glass/bulb materials' emission x the lights level.
// The board (a flat Unity UI canvas, Cor 12-03 #7) has two toggle rows (CampUIButton) that send _ToggleNight / _ToggleRain;
// ShowButtons sets their pills from the synced state on every client (owner on change, others in OnDeserialization,
// late joiners too). Nothing runs per frame when idle.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CampLights : UdonSharpBehaviour
{
    public float fadeSeconds = 60f;             // day / night
    public float rainFadeSeconds = 60f;         // rain on / off
    [UdonSynced] public bool night = false;
    [UdonSynced] public float fromLevel = 0f;
    [UdonSynced] public double changedAt = -1e9;
    [HideInInspector] public bool lightsOn = true;    // always (Cor 12-03): not synced, nothing switches it
    [UdonSynced] public bool raining = true;
    [UdonSynced] public float rainFrom = 1f;
    [UdonSynced] public double rainAt = -1e9;
    [HideInInspector] public float level = 0f;        // 0 day .. 1 night
    [HideInInspector] public float lightLevel = 1f;   // always 1 (CampLantern reads it for the table lanterns)
    [HideInInspector] public float rainLevel = 1f;    // 0 dry .. 1 rain

    // the sky side: day values are the scene's, night values set by the editor setup
    public Light sun;
    public Color sunDay, sunNight;
    public float sunDayIntensity, sunNightIntensity;
    public Color ambSkyDay, ambEquatorDay, ambGroundDay, ambSkyNight, ambEquatorNight, ambGroundNight;
    public float reflectDay, reflectNight;
    public Material sky;                        // the skybox material (Skybox/Panoramic): exposure and tint
    public float skyExposureDay, skyExposureNight;
    public Color skyTintDay, skyTintNight;
    public VRC.Udon.UdonBehaviour fog;          // RED_SIM VolumetricFogManager (by name: the paid package is not in git)
    public Color fogBottomDay, fogTopDay, fogBottomNight, fogTopNight;
    // how far from the viewer the fog shows lamp glow. Cor 12-02 (#6): "lights at all times should just be rendered at
    // render distance" - both are the camera's far clip (260 m) since then; by day it was 25 m, so lamps past 25 m
    // had no glow by day and only showed at night
    public float fogLightDistanceDay = 260f, fogLightDistanceNight = 260f;
    // the forest fog's density. Cor 12-02 round 3 #14 had night thin it to half; Cor 12-03 #22 ("when it is dark, make it
    // so that the light volume brightness on the fog is reduced, rather than there being reduced fog"): night keeps the
    // day's fog (CampLightsSetup sets both ends to the day value) and the lights in the fog dim instead (below)
    public float fogTopDensityDay = 0.011f, fogTopDensityNight = 0.011f;
    public CampsiteWrapper wrapper;   // 12-11: told right after a fog density write, so the edge fog goes back on in the same frame
    [System.NonSerialized] public float fogScale = 1f;   // 12-07: CampGraphics (Balanced: thicker fog hides the shorter draw distance)
    // the lights in the fog (RED_SIM PointLightsBrightness: every VRC Light Volumes point light, lamps, lanterns, the green
    // light; LightVolumesBrightness: the fog's base light, regular volumes or the ambient probe), by day and at night
    public float fogPointLightsDay = 0.5f, fogPointLightsNight = 0.25f;
    public float fogVolumesDay = 1f, fogVolumesNight = 0.4f;
    // the fog's noise scroll (RED_SIM NoiseScrolling, texture repeats per second; its default (0, 0.1, 0) slides the
    // noise down through the world, "why does the fog always look like it's falling"): a slow sideways drift instead
    public Vector3 fogNoiseScroll = new Vector3(0.012f, 0f, 0.006f);

    // rain: RED_SIM RainParticleManager(s) (by name, paid package) and the fire kit's manager
    public VRC.Udon.UdonBehaviour[] rainManagers;

    // the tents' apex hooks (Cor 12-12: "make it so that any lantern can be hung in the tent"): a camp lantern let go
    // within hookReach of a standing tent's hook hangs there (CampLantern.OnDrop)
    public TentManager[] tents;
    public float hookReach = 0.35f;

    public int HookNear(Vector3 p)
    {
        if (tents == null) return -1;
        for (int i = 0; i < tents.Length; i++)
        {
            TentManager t = tents[i];
            if (t != null && t.Up() && (t.HookAt() - p).sqrMagnitude < hookReach * hookReach) return i;
        }
        return -1;
    }
    public FireManager fire;
    // Cor 12-03 #21 ("the raindrops, when it's pitch black, still are a bit bright"): the rain's sky light (global
    // _UdonCampRainSky, read by the patched RainCommon.cginc, Tools/redsim_rain_night.py) and the rain material's Light
    // Threshold (RED_SIM's high-pass on each light before the drops' highlights: the moon and far lamps make no glints,
    // a lamp or lantern near the drops still does) follow the night level
    public float rainSkyNight = 0.3f;
    public float rainThresholdDay = 0f, rainThresholdNight = 0.06f;
    public Material rainMat;                    // the managers' RainMaterial (the editor sets it; refreshed from the manager at runtime)
    int rainSkyId;
    public float fireRainFull = 1f;             // FireManager.rain when it rains fully (the fire kit's own value)
    float rainWritten = -1f;
    [System.NonSerialized] public float rainScale = 1f;   // 12-07: CampGraphics (Balanced: lighter rain)
    public void SetRainScale(float s) { if (s == rainScale) return; rainScale = s; ApplyRain(); }

    public GameObject[] lampLights;             // switched fixed lamps: point light objects (on whenever lightLevel > 0)
    public PointLightVolumeInstance[] lights;   // the fixed point lights (street lamps, tent lantern, the green light); not the lanterns
    public float[] baseIntensity;               // their full intensities
    public bool[] alwaysOn;                     // per light: not on the lights switch (the green light)
    public Material[] kindOn, kindOff;          // material sets back to back, kindSize materials per kind
    public int[] kindSize;
    public Material[] glowMats;                 // switched lit materials whose emission fades with the lights
    public Color[] glowBase;                    // their full emission
    public CampLantern[] lanterns;              // lanterns (pools and placed): their own light and fade
    public CampUIButton dayButton, rainButton;  // the board's toggle rows
    public float testToggleAfter = -1f;         // test builds only: the instance master toggles day/night after this many seconds
    bool ticking;
    float shownNight = -1f, shownLights = -1f;

    void Start()
    {
        lightsOn = true; level = night ? 1f : 0f; lightLevel = 1f; rainLevel = raining ? 1f : 0f;
        rainSkyId = VRCShader.PropertyToID("_UdonCampRainSky");
        if (fog != null) fog.SetProgramVariable("NoiseScrolling", fogNoiseScroll);   // ApplySky marks the fog dirty
        Apply(true);
        ShowButtons();
        SendCustomEventDelayedSeconds(nameof(_RainInit), 1f);
        if (testToggleAfter > 0 && Networking.IsMaster) SendCustomEventDelayedSeconds(nameof(_TestToggle), testToggleAfter);
    }

    public void _TestToggle() { SetNight(!night); }

    // ---- switches (buttons on the board send these) -----------------------------------------------------------
    public void _ToggleNight() { SetNight(!night); }
    // the tent's old test switch (Cor 12-02; its board row is gone since 12-03, kept so CampsiteInteract still compiles)
    public TentManager tent;
    public void _TentPhantom() { if (tent != null) tent._TogglePhantomPusher(); }

    public void _ToggleRain() { SetRain(!raining); }
    public void _Night() { SetNight(true); }
    public void _Day() { SetNight(false); }
    public void _RainOn() { SetRain(true); }
    public void _RainOff() { SetRain(false); }

    void TakeOwner() { if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }

    public void SetNight(bool on)
    {
        if (on == night) return;
        TakeOwner();
        fromLevel = level; night = on; changedAt = Networking.GetServerTimeInSeconds();
        Changed("switched to " + (night ? "night" : "day") + " from level " + fromLevel.ToString("F2"));
    }

    public void SetRain(bool on)
    {
        if (on == raining) return;
        TakeOwner();
        rainFrom = rainLevel; raining = on; rainAt = Networking.GetServerTimeInSeconds();
        Changed("rain " + (on ? "starting" : "stopping") + " from level " + rainFrom.ToString("F2"));
    }

    void Changed(string what)
    {
        RequestSerialization();
        Debug.Log("[Lights] " + what);
        ShowButtons();
        StartFade();
    }

    public override void OnDeserialization() { ShowButtons(); StartFade(); }

    void ShowButtons()
    {
        if (dayButton != null) { dayButton.on = night; dayButton._Refresh(); }
        if (rainButton != null) { rainButton.on = raining; rainButton._Refresh(); }
    }

    void StartFade()
    {
        if (ticking) return;
        ticking = true;
        _Tick();
    }

    // how far a fade is (0..1) at the server time now
    // r25b: across the server clock's wrap (every ~24.8 days) the plain difference is hugely negative: use VRChat's
    // wrap-aware delta then (a small negative one, a switch stamped a hair ahead of this client's clock, stays 0)
    float T(double at, float seconds)
    {
        if (seconds <= 0) return 1f;
        double now = Networking.GetServerTimeInSeconds();
        double d = now - at;
        if (d < -100000.0 && at > -1e8) d = Networking.CalculateServerDeltaTime(now, at);
        return Mathf.Clamp01((float)d / seconds);
    }
    float Fade(float from, bool to, float t) { return Mathf.Lerp(from, to ? 1f : 0f, Mathf.SmoothStep(0f, 1f, t)); }

    public void _Tick()
    {
        float t1 = T(changedAt, fadeSeconds), t3 = T(rainAt, rainFadeSeconds);
        level = Fade(fromLevel, night, t1);
        rainLevel = Fade(rainFrom, raining, t3);
        Apply(false);
        // the 1-minute fades step 10 times a second
        if (t1 < 1f || t3 < 1f) { SendCustomEventDelayedSeconds(nameof(_Tick), 0.1f); if (Time.frameCount % 90 == 0) Debug.Log("[Lights] fading: night " + level.ToString("F2") + ", lights " + lightLevel.ToString("F2") + ", rain " + rainLevel.ToString("F2")); }
        else { ticking = false; Debug.Log("[Lights] fades done: " + (night ? "night" : "day") + ", rain " + (raining ? "on" : "off")); }
    }

    // only the parts whose level moved
    void Apply(bool all)
    {
        if (all || lightLevel != shownLights) { ApplyLights(); shownLights = lightLevel; }
        if (all || level != shownNight) { ApplySky(); shownNight = level; }
        ApplyRain();
        if (all) Debug.Log("[Lights] " + (night ? "night" : "day") + " " + level.ToString("F2") + ", lights " + lightLevel.ToString("F2") + ", rain " + rainLevel.ToString("F2") + ": " + lampLights.Length + " lamps, " + lanterns.Length + " lanterns, " + lights.Length + " point lights, " + (rainManagers != null ? rainManagers.Length : 0) + " rain managers");
    }

    float LevelOf(int i) { return alwaysOn != null && i < alwaysOn.Length && alwaysOn[i] ? 1f : lightLevel; }

    void ApplyLights()
    {
        bool any = lightLevel > 0.001f;
        for (int i = 0; i < lampLights.Length; i++) if (lampLights[i] != null && lampLights[i].activeSelf != any) lampLights[i].SetActive(any);
        for (int i = 0; i < lights.Length; i++)
            if (lights[i] != null && lights[i].gameObject.activeInHierarchy) Put(i, LevelOf(i));
        for (int i = 0; i < glowMats.Length; i++) if (glowMats[i] != null) glowMats[i].SetColor("_EmissionColor", glowBase[i] * lightLevel);
        for (int i = 0; i < lanterns.Length; i++) if (lanterns[i] != null) lanterns[i]._Apply();
    }

    void ApplySky()
    {
        float k = level;
        if (sun != null)
        {
            sun.color = Color.Lerp(sunDay, sunNight, k);
            sun.intensity = Mathf.Lerp(sunDayIntensity, sunNightIntensity, k);
        }
        RenderSettings.ambientSkyColor = Color.Lerp(ambSkyDay, ambSkyNight, k);
        RenderSettings.ambientEquatorColor = Color.Lerp(ambEquatorDay, ambEquatorNight, k);
        RenderSettings.ambientGroundColor = Color.Lerp(ambGroundDay, ambGroundNight, k);
        RenderSettings.reflectionIntensity = Mathf.Lerp(reflectDay, reflectNight, k);
        if (sky != null)
        {   // exposure on a log scale, so the sky darkens evenly through the fade
            sky.SetFloat("_Exposure", skyExposureDay * Mathf.Pow(Mathf.Max(skyExposureNight, 1e-4f) / Mathf.Max(skyExposureDay, 1e-4f), k));
            sky.SetColor("_Tint", Color.Lerp(skyTintDay, skyTintNight, k));
        }
        if (fog != null)
        {
            fog.SetProgramVariable("BottomColor", Color.Lerp(fogBottomDay, fogBottomNight, k));
            fog.SetProgramVariable("TopColor", Color.Lerp(fogTopDay, fogTopNight, k));
            fog.SetProgramVariable("TopDensity", Mathf.Lerp(fogTopDensityDay, fogTopDensityNight, k) * fogScale);
            fog.SetProgramVariable("LightRenderDistance", Mathf.Lerp(fogLightDistanceDay, fogLightDistanceNight, k));
            fog.SetProgramVariable("PointLightsBrightness", Mathf.Lerp(fogPointLightsDay, fogPointLightsNight, k));
            fog.SetProgramVariable("LightVolumesBrightness", Mathf.Lerp(fogVolumesDay, fogVolumesNight, k));
            fog.SendCustomEvent("MarkFogSettingsDirty");
            if (wrapper != null) wrapper._Refog();
        }
        ApplyRainLook();
    }

    // the rain's light by day / night (#21): sky share and light threshold
    void ApplyRainLook()
    {
        float k = level;
        VRCShader.SetGlobalFloat(rainSkyId, Mathf.Max(Mathf.Lerp(1f, rainSkyNight, k), 0.001f));
        if (rainMat != null) rainMat.SetFloat("_SpecularLightThreshold", Mathf.Lerp(rainThresholdDay, rainThresholdNight, k));
    }

    // RED_SIM rain: WeatherIntensity is its own 0..1 weather multiplier (density, splashes, ripples and the rain
    // sound follow it; at 0 it draws nothing). Written only when the level moved, once the manager is ready.
    void ApplyRain()
    {
        if (fire != null) fire.rain = fireRainFull * rainLevel;
        float want = rainLevel * rainScale;
        if (want == rainWritten || rainManagers == null) return;
        for (int i = 0; i < rainManagers.Length; i++)
        {
            var m = rainManagers[i];
            if (m == null || !m.gameObject.activeInHierarchy) continue;   // r25b: a switched-off manager never gets ready
            if (!Networking.IsObjectReady(m.gameObject)) return;   // _RainInit retries
        }
        for (int i = 0; i < rainManagers.Length; i++) if (rainManagers[i] != null) rainManagers[i].SetProgramVariable("WeatherIntensity", want);
        if (rainWritten < 0f)
        {   // first write: the material the manager really draws with (an A/B build may have swapped it)
            var rm = rainManagers.Length > 0 && rainManagers[0] != null ? rainManagers[0].GetProgramVariable("RainMaterial") : null;
            if (rm != null) { rainMat = (Material)rm; ApplyRainLook(); }
        }
        rainWritten = want;
    }

    public void _RainInit()
    {
        ApplyRain();
        if (rainWritten != rainLevel * rainScale) SendCustomEventDelayedSeconds(nameof(_RainInit), 1f);
    }

    // a light's Intensity: base x level. Setting Intensity makes the light recompute its range from it and queue itself
    // with the manager; an unchanged value is nudged so a light that was just switched back on still re-sends.
    void Put(int i, float lv)
    {
        var pl = lights[i];
        float target = baseIntensity[i] * lv;
        if (target == pl.Intensity && target > 0f) target *= 1.0001f;
        pl.Intensity = target;
    }

    public Material[] Set(int kind, bool on)
    {
        int start = 0;
        for (int k = 0; k < kind; k++) start += kindSize[k];
        var src = on ? kindOn : kindOff;
        var r = new Material[kindSize[kind]];
        for (int j = 0; j < r.Length; j++) r[j] = src[start + j];
        return r;
    }
}
