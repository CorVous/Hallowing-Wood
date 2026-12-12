using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// A cabin door: Interact opens or closes it for everyone (synced), swinging over swingTime. A padlock (lockedBy) or
// boards (boardedBy) block it until opened / cleared.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CabinDoor : UdonSharpBehaviour
{
    public float openYaw, closedYaw;
    public float swingTime = 0.9f;
    public CabinLock lockedBy;            // null: no padlock
    public CabinBoards boardedBy;         // null: not boarded up
    public string doorText = "Door";      // the hover text once it opens
    [UdonSynced] bool open;

    bool shown, moving;
    float fromYaw, toYaw, startTime;

    void Start()
    {
        shown = open;
        transform.localRotation = Quaternion.Euler(0f, open ? openYaw : closedYaw, 0f);
        if (lockedBy != null) SetLocked(!lockedBy.IsUnlocked(), "Door");
        if (boardedBy != null) RefreshText();
    }

    public void SetLocked(bool locked, string text) { InteractionText = locked ? "Locked" : text; }

    // the hover text from the boards and the lock as they are now
    public void RefreshText()
    {
        if (boardedBy != null && !boardedBy.IsClear()) InteractionText = "Boarded up";
        else if (lockedBy != null && !lockedBy.IsUnlocked()) InteractionText = "Locked";
        else InteractionText = doorText;
    }

    public override void Interact()
    {
        if (boardedBy != null && !boardedBy.IsClear()) { boardedBy.Rattle(); return; }
        if (lockedBy != null && !lockedBy.IsUnlocked()) { lockedBy.Rattle(); return; }
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        open = !open;
        RequestSerialization();
        Show();
    }

    public override void OnDeserialization() { Show(); }

    void Show()
    {
        if (shown == open) return;
        shown = open;
        // from wherever it is now (a toggle mid-swing turns it back smoothly)
        float k = moving ? Ease(Mathf.Clamp01((Time.time - startTime) / swingTime)) : 1f;
        fromYaw = Mathf.Lerp(fromYaw, toYaw, k);
        if (!moving) fromYaw = open ? closedYaw : openYaw;
        toYaw = open ? openYaw : closedYaw;
        startTime = Time.time;
        if (!moving) { moving = true; SendCustomEventDelayedFrames("Step", 1); }
    }

    public void Step()
    {
        float k = Ease(Mathf.Clamp01((Time.time - startTime) / swingTime));
        transform.localRotation = Quaternion.Euler(0f, Mathf.Lerp(fromYaw, toYaw, k), 0f);
        if (k < 1f) SendCustomEventDelayedFrames("Step", 1);
        else moving = false;
    }

    float Ease(float t) { return t * t * (3f - 2f * t); }
}
