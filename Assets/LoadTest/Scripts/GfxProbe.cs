using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Profiler helper: an object PerfProfiler switches off and on. Off: applies `mode` (1 Balanced, 2 Performance, 3 post
// off, 4 sun shadows off, 5 a fog manager variable, 6 a global shader float, 7 a material float); on: restores it.
// baseMode > 0 instead puts the graphics board in that mode at start (and again after saved settings load).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class GfxProbe : UdonSharpBehaviour
{
    public CampGraphics gfx;
    public int mode;
    public UdonSharpBehaviour fogManager;
    public string varName;
    public float value;
    public int varKind;
    public Texture tex;   // varKind 3 sets this texture
    public string dirtyEvent = "MarkFogSettingsDirty";
    public int baseMode;
    public Material mat;                 // mode 7
    public GameObject swapOff, swapOn;   // mode 8: while "off" swapOff is hidden and swapOn shown (e.g. a terrain copy with other settings)
    bool started; LightShadows was; object old; float oldF;

    void Start() { started = true; if (baseMode > 0) { _Base(); SendCustomEventDelayedSeconds(nameof(_Base), 8f); SendCustomEventDelayedSeconds(nameof(_Base), 20f); } }
    public void _Base() { if (gfx == null) return; if (baseMode == 1) gfx._Balanced(); else if (baseMode == 2) gfx._Performance(); Debug.Log("[GfxProbe] base mode " + baseMode); }
    void OnDisable()
    {
        if (baseMode > 0) return;
        if (mode == 7) { if (mat != null) { oldF = mat.GetFloat(varName); mat.SetFloat(varName, value); } return; }
        if (mode == 8) { TerrainSet(true); return; }
        if (mode == 9) { if (mat != null) mat.SetShaderPassEnabled(varName, false); return; }   // a material's pass, by its LightMode tag
        if (mode == 5) { FogSet(true); return; }
        if (mode == 6) { VRCShader.SetGlobalFloat(VRCShader.PropertyToID(varName), value); return; }
        if (gfx == null) return;
        if (mode == 1) gfx._Balanced(); else if (mode == 2) gfx._Performance(); else if (mode == 3) gfx._Post();
        else if (mode == 4 && gfx.sun != null) { was = gfx.sun.shadows; gfx.sun.shadows = LightShadows.None; }
    }
    void OnEnable()
    {
        if (!started || baseMode > 0) return;
        if (mode == 7) { if (mat != null) mat.SetFloat(varName, oldF); return; }
        if (mode == 8) { TerrainSet(false); return; }
        if (mode == 9) { if (mat != null) mat.SetShaderPassEnabled(varName, true); return; }
        if (mode == 5) { FogSet(false); return; }
        if (mode == 6) { VRCShader.SetGlobalFloat(VRCShader.PropertyToID(varName), 0f); return; }
        if (gfx == null) return;
        if (mode == 3) gfx._Post(); else if (mode == 4) { if (gfx.sun != null) gfx.sun.shadows = was; } else gfx._Full();
    }
    void FogSet(bool on)
    {
        if (fogManager == null) return;
        if (on)
        {
            old = fogManager.GetProgramVariable(varName);
            if (varKind == 3) fogManager.SetProgramVariable(varName, tex);
            else if (varKind == 1) fogManager.SetProgramVariable(varName, (int)value);
            else if (varKind == 2) fogManager.SetProgramVariable(varName, value > 0.5f);
            else fogManager.SetProgramVariable(varName, value);
        }
        else if (old != null) fogManager.SetProgramVariable(varName, old);
        fogManager.SendCustomEvent(dirtyEvent);
    }
    void TerrainSet(bool on)
    {
        if (swapOff != null) swapOff.SetActive(!on);
        if (swapOn != null) swapOn.SetActive(on);
    }
}
