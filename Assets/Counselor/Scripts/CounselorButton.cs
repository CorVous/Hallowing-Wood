using UdonSharp;
using UnityEngine;

// One row on the counselor board (uGUI onClick calls _Click): sends `eventName` to CampCounselor, which checks who may.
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
