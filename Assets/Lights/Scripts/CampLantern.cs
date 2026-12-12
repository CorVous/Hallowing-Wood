using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;
using VRCLightVolumes;

// A lantern: a pickup whose Use toggles its VRC Light Volumes point light, fading light and glass glow together.
// `needsFlame` lanterns only light from a flame at the wick (_Ignite); Use then only puts them out.
// State rides on the item's ItemSync (s0 = lit, s1 = hung in a tent).
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public class CampLantern : UdonSharpBehaviour
{
    public CampLights master;
    public GameObject lightObject;
    public PointLightVolumeInstance pointLight;
    public float baseIntensity = 10f;           // full Intensity (set by the setup)
    public Renderer body;
    public int kind;                            // material set in master
    public bool followSwitch;                   // placed (table) lanterns: on the board's lights switch too
    public float fadeSeconds = 0.6f;
    public bool lit = true;                     // synced through ItemSync.s0
    public bool needsFlame;                     // lit only by a flame, Use only puts it out
    public FireManager fire;                    // the catch sound (may be null)
    public string useLit = "Put out", useUnlit = "Needs a flame";

    bool applied, target, fading, matsOn, blockSet;
    float fade, fadeFrom, fadeStart, shownLevel = -1f;
    MaterialPropertyBlock mpb;
    VRCPickup pickup; bool pickupSought; int shownHint = -1; float askedAt = -10f;

    ItemSync sync; bool syncSought;
    ItemSync Sync() { if (!syncSought) { syncSought = true; sync = GetComponent<ItemSync>(); } return sync; }
    bool Own() { ItemSync s = Sync(); return s != null ? s.Mine() : Networking.IsOwner(gameObject); }
    void TakeOwn() { ItemSync s = Sync(); if (s != null) s.TakeOwn(); else if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }
    public void _ItemNet() { ItemSync s = Sync(); if (s != null && !s.Mine()) lit = s.s0 != 0; _Apply(); }
    public void _ItemOwner() { }

    void Start() { _Apply(); }

    // pooled lanterns are switched off and on by their pool: never resume half way through a fade
    void OnEnable() { if (applied) _Snap(); }

    public override void OnPickupUseDown()
    {
        if (needsFlame && !lit)
        {   // no flame, no light: a small buzz so the press is felt
            var pk = Pickup();
            if (pk != null && pk.currentHand != VRC_Pickup.PickupHand.None) Networking.LocalPlayer.PlayHapticEventInHand(pk.currentHand, 0.05f, 0.15f, 120f);
            return;
        }
        TakeOwn();
        lit = !lit;
        _Apply();
        Debug.Log("[Lights] " + name + (lit ? " lit" : " out"));
    }

    // let go near a standing tent's apex hook: hangs there upright by its top (kinematic, s1 = 1 until taken down)
    public override void OnDrop() { if (master != null) SendCustomEventDelayedFrames(nameof(_Hang), 2); }   // after the drop's own settle and send

    public void _Hang()
    {
        ItemSync s = Sync();
        var pk = Pickup();
        if (pk != null && pk.IsHeld) return;
        if (master == null || s == null || !s.Mine()) return;
        int i = master.HookNear(Top());
        if (i < 0) return;
        Quaternion r = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        transform.rotation = r;
        Vector3 p = master.tents[i].HookAt() - (Top() - transform.position);
        transform.position = p;
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.position = p; rb.rotation = r; }
        s.s1 = 1;
        s.SetKinematic(true);
        Debug.Log("[Lights] " + name + " hung in " + master.tents[i].gameObject.name);
    }

    public override void OnPickup()
    {
        ItemSync s = Sync();
        if (s != null && s.s1 == 1) { s.TakeOwn(); s.s1 = 0; s.SetKinematic(false); }
    }

    // the top of the lantern (its handle), where it hangs from
    Vector3 Top()
    {
        Vector3 p = transform.position;
        if (body != null) p.y = body.bounds.max.y;
        return p;
    }

    VRCPickup Pickup()
    {
        if (!pickupSought) { pickupSought = true; pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); }
        return pickup;
    }

    // where its flame burns (the point light's spot)
    public Vector3 Wick() { return lightObject != null ? lightObject.transform.position : transform.position; }

    // a flame reached the wick on this client: light it here, or ask the holder if someone else holds it (max once a second)
    public void _Ignite()
    {
        if (lit) return;
        var pk = Pickup();
        var me = Networking.LocalPlayer;
        ItemSync s = Sync();
        if (s != null ? (s.held && !s.Mine()) : (pk != null && pk.IsHeld && pk.currentPlayer != me && !Networking.IsOwner(gameObject)))
        {
            if (Time.time - askedAt < 1f) return;
            askedAt = Time.time;
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(NetIgnite));   // the holder's client acts on it
            return;
        }
        TakeOwn();
        lit = true;
        _Apply();
        Debug.Log("[Lights] " + name + " caught a flame");
    }

    // no underscore: callable over the network
    public void NetIgnite()
    {
        if (lit || !Own()) return;
        lit = true;
        _Apply();
        Debug.Log("[Lights] " + name + " lit by another player's flame");
    }

    // the state changed (lit, or the board's lights level for a table lantern): start a fade toward `lit`, then show
    public void _Apply()
    {
        ItemSync sy = Sync();
        if (sy != null && (sy.s0 != 0) != lit && sy.Mine()) { sy.s0 = lit ? 1 : 0; sy.Send(); }
        if (!applied) { applied = true; target = lit; fade = lit ? 1f : 0f; Show(); return; }   // join / start: no fade
        if (lit != target)
        {
            if (lit && needsFlame && fire != null) fire.Sfx(FireManager.SfxIgnite, Wick(), 0.3f);
            target = lit; fadeFrom = fade; fadeStart = Time.time;
            if (!fading) { fading = true; SendCustomEventDelayedFrames(nameof(_Fade), 1); }
        }
        Show();
    }

    // straight to the end of the current fade (the crate hands a lantern out unlit)
    public void _Snap() { target = lit; fade = lit ? 1f : 0f; fading = false; Show(); }

    public void _Fade()
    {
        if (!fading) return;
        float t = fadeSeconds <= 0f ? 1f : Mathf.Clamp01((Time.time - fadeStart) / fadeSeconds);
        fade = Mathf.Lerp(fadeFrom, target ? 1f : 0f, Mathf.SmoothStep(0f, 1f, t));
        Show();
        if (t < 1f) SendCustomEventDelayedFrames(nameof(_Fade), 1);
        else fading = false;
    }

    void Show()
    {
        if (needsFlame && shownHint != (lit ? 1 : 0))
        {
            var pk = Pickup();
            if (pk != null) pk.UseText = lit ? useLit : useUnlit;
            shownHint = lit ? 1 : 0;
        }
        float sw = followSwitch && master != null ? master.lightLevel : 1f;
        float lv = fade * sw;
        bool vis = lv > 0.001f;
        // glass: lit set while any light shows, emission scaled by this lantern's own fade
        if (body != null && master != null)
        {
            if (!applied || matsOn != vis || shownLevel < 0f) { body.sharedMaterials = master.Set(kind, vis); matsOn = vis; }
            Glow(vis && fade < 0.999f ? fade : 1f);
        }
        if (lightObject != null && lightObject.activeSelf != vis) lightObject.SetActive(vis);
        if (vis && pointLight != null)
        {
            float v = baseIntensity * lv;
            // a light just switched back on re-sends even at an unchanged value (nudged)
            if (pointLight.Intensity != v) pointLight.Intensity = v;
            else if (shownLevel <= 0f) pointLight.Intensity = v * 1.0001f;
            shownLevel = v;
        }
        else shownLevel = 0f;
    }

    // per-lantern emission while it fades (MaterialPropertyBlock on the glass submesh); cleared at full brightness
    void Glow(float k)
    {
        if (body == null) return;
        if (k >= 1f && !blockSet) return;   // the usual case: nothing to do
        if (mpb == null) mpb = new MaterialPropertyBlock();
        if (k >= 1f) { mpb = new MaterialPropertyBlock(); body.SetPropertyBlock(mpb, 1); blockSet = false; return; }   // an empty block removes the override
        var mats = body.sharedMaterials;
        if (mats.Length < 2 || mats[1] == null) return;
        body.GetPropertyBlock(mpb, 1);
        mpb.SetColor("_EmissionColor", mats[1].GetColor("_EmissionColor") * k);
        body.SetPropertyBlock(mpb, 1);
        blockSet = true;
    }
}
