using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// One button on the camp options board (a flat world-space Unity UI canvas, CampLightsSetup.Switch). The uGUI
// Button's onClick has a persistent listener UdonBehaviour.SendCustomEvent("_Click") set by the editor setup, so the
// VRChat laser / hand pointer clicks it. Either a switch: _Click sends `eventName` to CampLights (synced there, for
// everyone), and CampLights shows the state back here (`on`, then _Refresh: the pill's on / off parts are shown or
// hidden); or a teleport: _Click moves only the local player to `target` (position and facing). Nothing per frame.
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
