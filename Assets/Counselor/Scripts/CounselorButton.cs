using UdonSharp;
using UnityEngine;

// One row on the counselor board in the supply shack (Cor 12-03 #29, #36). The uGUI Button's onClick has a persistent
// listener UdonBehaviour.SendCustomEvent("_Click") set by the patch (R9Counsel), so the VRChat laser clicks it; it
// sends `eventName` (_Claim, _ToggleLock, _ResetTents) to the CampCounselor, which checks who may do what.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CounselorButton : UdonSharpBehaviour
{
    public CampCounselor counselor;
    public string eventName = "";

    public void _Click()
    {
        if (counselor != null && eventName != "") counselor.SendCustomEvent(eventName);
    }
}
