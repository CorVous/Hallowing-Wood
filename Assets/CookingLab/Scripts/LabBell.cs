using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// The bell on the table: ring it and everything is fresh again.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class LabBell : UdonSharpBehaviour
{
    public LabKitchen kitchen; public AudioSource sound;
    void Start() { if (sound != null && sound.clip != null) sound.clip.LoadAudioData(); }
    public override void Interact() { SendCustomNetworkEvent(NetworkEventTarget.All, nameof(Ding)); kitchen._Restock(); }
    public void Ding() { if (sound != null) sound.Play(); }
}
