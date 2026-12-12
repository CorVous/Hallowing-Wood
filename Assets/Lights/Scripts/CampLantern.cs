using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;
using VRCLightVolumes;

// A lantern (hurricane or wooden): a synced pickup whose Use button turns it on and off. Sits on the same GameObject
// as its VRC Pickup and VRCObjectSync, so its sync mode is Continuous (Manual next to an ObjectSync is not allowed).
// The light is a VRC Light Volumes point light child (dynamic, follows the lantern). Carried lanterns (the crates'
// pools) answer only to their own Use; lanterns placed on the picnic tables (`followSwitch`) are also scaled by the
// board's lights switch (CampLights.lightLevel, which fades on its own).
// Cor 12-02 round 3 #12: lit / put out fades over fadeSeconds (light and glass glow together), stepped every frame only
// while it fades; nothing runs otherwise. #13: every lantern, spawned or placed, gets the same light (intensity and
// size from CampLightsSetup.LanternF / LanternSize) and the same glass glow; the lantern drives its own light (CampLights
// does not), so nothing else re-scales it.
// Cor 12-03 r28 ("make the wooden lantern need to be lit with a burning object"): a lantern with `needsFlame` (the wooden
// ones; R28LanternFlame wires them) only lights from a flame at its wick (the point light's spot): a lit match or the
// lighter's flame (FireManager.TryIgnite, strength 2: the fire steel's sparks don't), a campfire's flames or a burning
// piece in a fire, or another lit wooden lantern touching it (FireManager.LanternTick). Its Use only puts it out; unlit,
// Use does nothing but a small buzz and its hint reads "Needs a flame". Hurricane lanterns are unchanged (Use toggles).
// _Ignite runs on whichever client saw the flame: it takes the lantern if nobody else holds it, otherwise it asks the
// owner (the holder) to light it, so a held lantern is never pulled out of someone's hand. `lit` syncs as before.
// 12-06 ItemSync (Cor: one item sync script, a type script for the rest): the pose and the state ride on the item's ItemSync
// (s0); _Apply sends a change made here, _ItemNet takes one from another client.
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
    public bool needsFlame;                     // wooden lanterns (r28): lit only by a flame, Use only puts it out
    public FireManager fire;                    // r28: the catch sound (may be null)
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
        {   // r28: no flame, no light; a small buzz so the press is felt
            var pk = Pickup();
            if (pk != null && pk.currentHand != VRC_Pickup.PickupHand.None) Networking.LocalPlayer.PlayHapticEventInHand(pk.currentHand, 0.05f, 0.15f, 120f);
            return;
        }
        TakeOwn();
        lit = !lit;
        _Apply();
        Debug.Log("[Lights] " + name + (lit ? " lit" : " out"));
    }

    // Cor 12-12: let go near a standing tent's apex hook, it hangs there upright by its top (kinematic, s1 = 1 so whoever
    // takes it down next lets it fall again)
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

    // r28: where its flame burns (the point light's spot), for the flame checks
    public Vector3 Wick() { return lightObject != null ? lightObject.transform.position : transform.position; }

    // r28: a flame reached the wick on this client. Not held by someone else: take it and light it here; held by someone
    // else: ask its owner (the holder), at most once a second while the flame stays there.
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

    // r28: the owner lights it for a flame someone else holds to it (no underscore: callable over the network)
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
            if (lit && needsFlame && fire != null) fire.Sfx(FireManager.SfxIgnite, Wick(), 0.3f);   // r28: the wick catching (every client)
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
        {   // r28: the held hint says what Use does now
            var pk = Pickup();
            if (pk != null) pk.UseText = lit ? useLit : useUnlit;
            shownHint = lit ? 1 : 0;
        }
        float sw = followSwitch && master != null ? master.lightLevel : 1f;
        float lv = fade * sw;
        bool vis = lv > 0.001f;
        // glass: the lit set while any light shows, its emission scaled by this lantern's own fade (the switched glass of
        // a table lantern already follows the lights level through its shared material)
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
