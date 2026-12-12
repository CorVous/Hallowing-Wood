using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A world-space board's Canvas only runs while the local player is within `near` metres of it. Looks once a second
// (staggered); every client decides for itself.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CanvasNear : UdonSharpBehaviour
{
    public Canvas canvas;
    public float near = 20f;
    // A disabled Canvas keeps its RectMask2D clipping children every frame, so beyond `partsNear` the canvas's direct
    // children are switched off too (what was on is remembered and put back).
    public GameObject[] parts;
    public float partsNear = 20f;
    public bool blocked;   // runtime only: set by CampCounselor for non-counselors on counselor-only boards
    // At world load the VRChat client swaps undrawn UI Graphics to its own Supersampled UI material (queue 3000), which
    // draws under the board's background (boardMat, queue 3120). A few seconds in, every Graphic gets boardMat back.
    public Material boardMat;
    bool[] wasOn; bool hidden;

    void Start()
    {
        float stagger = (transform.GetSiblingIndex() % 10) * 0.1f;
        SendCustomEventDelayedSeconds(nameof(_Look), 1f + stagger);
        SendCustomEventDelayedSeconds(nameof(_Mats), 6f + stagger);
    }

    public void _Mats()
    {
        if (boardMat == null) return;
        UnityEngine.UI.Graphic[] graphics = GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
        int n = 0;
        for (int i = 0; i < graphics.Length; i++)
        {
            UnityEngine.UI.Graphic g = graphics[i];
            if (g != null && g.material != boardMat) { g.material = boardMat; n++; }
        }
        if (n > 0) Debug.Log("[CanvasNear] " + name + ": " + n + " of " + graphics.Length + " UI pieces back on the board material");
    }

    public void _Look()
    {
        _Apply();
        SendCustomEventDelayedSeconds(nameof(_Look), 1f);
    }

    // also called by CampCounselor when `blocked` changes, so a board goes on or off at once
    public void _Apply()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        if (canvas != null && Utilities.IsValid(me))
        {
            float d2 = (me.GetPosition() - transform.position).sqrMagnitude;
            bool on = !blocked && d2 < near * near;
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
    }
}
