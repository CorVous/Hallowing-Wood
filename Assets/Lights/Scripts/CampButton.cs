using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// One button (a whole row) on the camp switch board. Either a switch: Interact sends `eventName` to the board's
// CampLights (synced there, for everyone), and CampLights shows the state back here (`on`: the button's lamp
// material and its interact text); or a teleport: Interact moves only the local player to `target` (position and
// facing). Event-driven, nothing per frame.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampButton : UdonSharpBehaviour
{
    public CampLights master;
    public string eventName = "";               // switch: the CampLights event to send
    public Transform target;                    // teleport: where to stand
    public Renderer lamp;                       // the button's face
    public Material onMat, offMat;
    public string onText = "", offText = "";    // switch: interact text while on / off
    [HideInInspector] public bool on;

    public override void Interact()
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
        if (lamp != null && onMat != null && offMat != null) lamp.sharedMaterial = on ? onMat : offMat;
        if (onText != "" && offText != "") InteractionText = on ? onText : offText;
    }
}
