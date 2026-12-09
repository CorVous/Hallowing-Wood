using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Profiler helper (12-07, Cor: "measure performance on each mode"): an object the PerfProfiler switches off and on.
// Off: the graphics board goes to `mode` (1 Balanced, 2 Performance, 3 post-processing off, 4 sun shadows off only);
// on: back to Full, post on, shadows as they were.
// 12-07 (Cor: "get full to at least 45"): mode 5 sets one fog manager setting (varName, value; varKind 0 float, 1 int,
// 2 bool) while off; mode 6 sets the global shader float varName (an _Udon name) to value while off, 0 while on.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class GfxProbe : UdonSharpBehaviour
{
    public CampGraphics gfx;
    public int mode;
    public UdonSharpBehaviour fogManager;
    public string varName;
    public float value;
    public int varKind;
    public Texture tex;   // 12-08: varKind 3 sets this texture (fogtex: drill)
    public string dirtyEvent = "MarkFogSettingsDirty";   // 12-08: lvset: drills send RequestUpdateVolumes
    bool started; LightShadows was; object old;

    void Start() { started = true; }
    void OnDisable()
    {
        if (mode == 5) { FogSet(true); return; }
        if (mode == 6) { VRCShader.SetGlobalFloat(VRCShader.PropertyToID(varName), value); return; }
        if (gfx == null) return;
        if (mode == 1) gfx._Balanced(); else if (mode == 2) gfx._Performance(); else if (mode == 3) gfx._Post();
        else if (mode == 4 && gfx.sun != null) { was = gfx.sun.shadows; gfx.sun.shadows = LightShadows.None; }
    }
    void OnEnable()
    {
        if (!started) return;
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
}
