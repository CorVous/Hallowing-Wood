using UdonSharp;
using UnityEngine;

// The eject button on a boombox's tape deck: Interact pops the tape out (Boombox._Eject).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class BoomboxButton : UdonSharpBehaviour
{
    public Boombox box;

    public override void Interact() { if (box != null) box._Eject(); }
}
