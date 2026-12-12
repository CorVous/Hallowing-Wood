using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// One uGUI button on the camp options board (its onClick calls _Click): a switch (sends `eventName` to CampLights, which
// shows the state back via `on` and _Refresh) or a teleport (moves the local player to `target`).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampUIButton : UdonSharpBehaviour
{
    public CampLights master;
    public string eventName = "";               // switch: the CampLights event to send
    public Transform target;                    // teleport: where to stand
    public GameObject[] showWhenOn;             // switch: the pill's lit track and its knob on the right
    public GameObject[] showWhenOff;            // switch: the grey track and its knob on the left
    [HideInInspector] public bool on;

    public void _Click()
    {
        if (target != null)
        {
            var me = Networking.LocalPlayer;
            if (me == null) return;
            me.TeleportTo(target.position, target.rotation);
            Debug.Log("[Lights] teleport to " + target.name);
            return;
        }
        if (master != null && eventName != "") master.SendCustomEvent(eventName);
    }

    public void _Refresh()
    {
        if (showWhenOn != null) for (int i = 0; i < showWhenOn.Length; i++) if (showWhenOn[i] != null) showWhenOn[i].SetActive(on);
        if (showWhenOff != null) for (int i = 0; i < showWhenOff.Length; i++) if (showWhenOff[i] != null) showWhenOff[i].SetActive(!on);
    }
}
