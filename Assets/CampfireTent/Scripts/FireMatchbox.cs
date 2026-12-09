using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The matchbox holds its matches. Use while holding it (trigger in VR, click on desktop) and the next match pops
// out and drops, ready to pick up and strike on the box's sides. The box's pose is synced by its
// VRCObjectSync; which matches are still inside is each match's own synced `stowed`.
// Round 6 #32: the open drawer shows the matches still inside, red heads up, one fewer each time one pops out
// (`inBox`, one small model per match; checked a few times a second, so every client's box shows the same count).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]   // 12-06: its pose is ItemSync's; no state of its own
public class FireMatchbox : UdonSharpBehaviour
{
    public FireManager manager;
    public FireMatch[] matches;
    public Vector3 dropOut = new Vector3(0f, 0.035f, 0f);   // box space: just above the box, clear of its collider
    public GameObject[] inBox;            // the matches drawn in the drawer, shown while that many are still inside
    VRCPickup pickup; int shownLeft = -1;

    void Start() { pickup = (VRCPickup)GetComponent(typeof(VRCPickup)); SendCustomEventDelayedSeconds(nameof(_Count), 1f); }

    public int Left()
    {
        int n = 0;
        for (int i = 0; i < matches.Length; i++) if (matches[i] != null && matches[i].Stowed()) n++;
        return n;
    }

    public void _Count()
    {
        ShowLeft();
        SendCustomEventDelayedSeconds(nameof(_Count), 0.4f);
    }

    void ShowLeft()
    {
        if (inBox == null) return;
        int n = Left();
        if (n == shownLeft) return;
        shownLeft = n;
        for (int i = 0; i < inBox.Length; i++) if (inBox[i] != null) inBox[i].SetActive(i < n);
    }

    public override void OnPickupUseDown()
    {
        if (pickup == null || !pickup.IsHeld || pickup.currentPlayer != Networking.LocalPlayer) return;
        FireMatch m = null;
        for (int i = 0; i < matches.Length; i++) if (matches[i] != null && matches[i].Stowed()) { m = matches[i]; break; }
        if (m == null) { Debug.Log("[Fire] matchbox empty"); return; }
        Vector3 p = transform.TransformPoint(dropOut);
        Vector3 along = transform.right; along.y = 0f;
        Quaternion r = Quaternion.LookRotation(along.sqrMagnitude > 1e-4f ? along.normalized : Vector3.forward);
        m.Release(p, r, Vector3.up * 0.4f);
        ShowLeft();
        Networking.LocalPlayer.PlayHapticEventInHand(pickup.currentHand, 0.05f, 0.4f, 120f);
        Debug.Log("[Fire] match out of the box");
    }
}
