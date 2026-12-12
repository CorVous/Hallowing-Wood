using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCLightVolumes;

// A flashlight: a pickup whose Use switches its VRC Light Volumes spot beam and lit lens for everyone (state on
// ItemSync.s0). While held lit by this player, a shader global thins the near fog lights out to the beam's reach.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ShackFlashlight : UdonSharpBehaviour
{
    public GameObject beam;                     // the spot light's GameObject (shown only while on)
    public PointLightVolumeInstance beamLight;
    public float intensity = 400f;
    public Renderer body;
    public int lensSlot = 1;                    // the lens submesh
    public Material lensOn, lensOff;
    public bool on;                             // synced through ItemSync.s0
    // _UdonFogLightNear (this client only): near fog-light fade while held lit
    public float fogNear = 1.0f, fogReach = 12f, fogFloor = 0.12f;

    bool applied, shown, fogSet;
    int fogId;

    void Start() { fogId = VRCShader.PropertyToID("_UdonFogLightNear"); _Apply(); }

    public override void OnPickup() { _Fog(); }
    public override void OnDrop() { if (fogSet) { fogSet = false; VRCShader.SetGlobalVector(fogId, Vector4.zero); } }
    void OnDisable() { if (fogSet) { fogSet = false; VRCShader.SetGlobalVector(fogId, Vector4.zero); } }

    void _Fog()
    {
        VRC.SDK3.Components.VRCPickup pk = (VRC.SDK3.Components.VRCPickup)GetComponent(typeof(VRC.SDK3.Components.VRCPickup));
        bool mine = on && pk != null && pk.IsHeld && pk.currentPlayer != null && pk.currentPlayer.isLocal;
        if (mine) { VRCShader.SetGlobalVector(fogId, new Vector4(fogNear, fogReach, fogFloor, 0f)); fogSet = true; }
        else if (fogSet) { VRCShader.SetGlobalVector(fogId, Vector4.zero); fogSet = false; }
    }

    // pooled torches are switched off and on by their pool: show the state they come back with
    void OnEnable() { if (applied) { applied = false; _Apply(); } }

    public override void OnPickupUseDown()
    {
        ItemSync s = GetComponent<ItemSync>();
        if (s != null) s.TakeOwn();
        on = !on;
        _Apply();
    }

    public void _ItemNet() { ItemSync s = GetComponent<ItemSync>(); if (s != null && !s.Mine()) on = s.s0 != 0; _Apply(); }
    public void _ItemOwner() { }

    public void _Apply()
    {
        ItemSync sy = GetComponent<ItemSync>();
        if (sy != null && (sy.s0 != 0) != on && sy.Mine()) { sy.s0 = on ? 1 : 0; sy.Send(); }
        _Fog();
        if (applied && shown == on) return;
        applied = true; shown = on;
        if (beam != null && beam.activeSelf != on) beam.SetActive(on);
        // a light switched back on re-sends its intensity (nudged when unchanged), as CampLantern does
        if (on && beamLight != null) beamLight.Intensity = beamLight.Intensity == intensity ? intensity * 1.0001f : intensity;
        if (body != null && lensOn != null && lensOff != null)
        {
            var m = body.sharedMaterials;
            if (lensSlot >= 0 && lensSlot < m.Length) { m[lensSlot] = on ? lensOn : lensOff; body.sharedMaterials = m; }
        }
    }
}
