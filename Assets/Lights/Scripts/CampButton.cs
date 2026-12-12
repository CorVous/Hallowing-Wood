using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// One button on the camp switch board: a switch (sends `eventName` to CampLights, which shows the state back via `on`)
// or a teleport (moves the local player to `target`).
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
