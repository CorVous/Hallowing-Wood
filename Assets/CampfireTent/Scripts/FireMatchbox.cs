using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;

// The matchbox: Use while holding it drops the next stowed match out. The drawer shows one model per match still
// inside (`inBox`), polled a few times a second; which matches are inside is each match's own synced `stowed`.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class FireMatchbox : UdonSharpBehaviour
{
    public FireManager manager;
    public FireMatch[] matches;
    public Vector3 dropOut = new Vector3(0f, 0.035f, 0f);   // box space: just above the box, clear of its collider
    public GameObject[] inBox;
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
        // 12-19: only what the open box shows: from further than 25 m a slow look is enough
        VRCPlayerApi me = Networking.LocalPlayer;
        bool far = Utilities.IsValid(me) && (me.GetPosition() - transform.position).sqrMagnitude > 625f;
        SendCustomEventDelayedSeconds(nameof(_Count), far ? 2f + Random.value * 0.5f : 0.4f);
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
