using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// 12-05 perf (editor profile: ClipperRegistry.Cull ~1.2 ms a frame, the shack board's scroll list of ~500 UI pieces
// clipped every frame wherever you stood): a world-space board's Canvas only runs while the local player is within
// `near` metres of it. Looks once a second (staggered), so it costs nothing per frame. Every client decides for itself.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CanvasNear : UdonSharpBehaviour
{
    public Canvas canvas;
    public float near = 20f;
    // r10b (12-06 editor ablation: ClipperRegistry.Cull still ~1 ms with the canvas off): a disabled Canvas keeps its
    // RectMask2D clipping its children every frame. Far away, the canvas's direct children are switched off too (what
    // was on is remembered and put back), so the scroll lists' masks unregister.
    public GameObject[] parts;
    // 12-06 (Cor: "Can you handle ui clipping?"; the shack board's list, 479 clipped pieces, still cost 0.9 editor ms
    // a frame from the camp 19 m away): the masked insides only run this close, the rest of the board up to `near`
    public float partsNear = 20f;
    bool[] wasOn; bool hidden;

    void Start() { SendCustomEventDelayedSeconds(nameof(_Look), 1f + (transform.GetSiblingIndex() % 10) * 0.1f); }

    public void _Look()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (canvas != null && Utilities.IsValid(me))
        {
            float d2 = (me.GetPosition() - transform.position).sqrMagnitude;
            bool on = d2 < near * near;
            if (canvas.enabled != on) canvas.enabled = on;
            bool partsOn = on && d2 < partsNear * partsNear;
            if (parts != null)
            {
                if (!partsOn && !hidden)
                {
                    hidden = true;
                    if (wasOn == null || wasOn.Length != parts.Length) wasOn = new bool[parts.Length];
                    for (int i = 0; i < parts.Length; i++) { GameObject g = parts[i]; wasOn[i] = g != null && g.activeSelf; if (wasOn[i]) g.SetActive(false); }
                }
                else if (partsOn && hidden)
                {
                    hidden = false;
                    for (int i = 0; i < parts.Length; i++) if (wasOn[i] && parts[i] != null) parts[i].SetActive(true);
                }
            }
        }
        SendCustomEventDelayedSeconds(nameof(_Look), 1f);
    }
}
