using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCLightVolumes;

// A flashlight from the supply shack (Cor 12-02 round 6 #12): a synced pickup whose Use button switches its beam on and
// off for everyone. The beam is a VRC Light Volumes spot light child (dynamic, follows the torch, aimed out of the lens);
// the lens glass shows lit while it is on. Sits on the same GameObject as its VRC Pickup and VRCObjectSync, so its sync
// mode is Continuous (Manual next to an ObjectSync is not allowed), like CampLantern. Nothing runs per frame.
// 12-06 ItemSync (Cor: one item sync script, a type script for the rest): the pose and the state ride on the item's ItemSync
// (s0); _Apply sends a change made here, _ItemNet takes one from another client.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ShackFlashlight : UdonSharpBehaviour
{
    public GameObject beam;                     // the spot light's GameObject (shown only while on)
    public PointLightVolumeInstance beamLight;
    public float intensity = 400f;              // set by the patch (R6Shack)
    public Renderer body;
    public int lensSlot = 1;                    // the lens submesh
    public Material lensOn, lensOff;
    public bool on;                             // synced through ItemSync.s0
    // Cor 12-04 (31:58-35:39): while you hold it lit, the lights' fog close to you is only very faint out to the beam's
    // reach (the lantern alone keeps the usual near fade). This client only: a shader global (redsim_fog_nearfloor.py).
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
