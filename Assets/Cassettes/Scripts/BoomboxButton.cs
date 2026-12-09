using UdonSharp;
using UnityEngine;

// The eject button on a boombox's tape deck (a small trigger collider): Interact pops the tape out (Boombox._Eject),
// for a boombox standing somewhere (while held, the boombox's Use does it). Hidden from the pointer while empty.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class BoomboxButton : UdonSharpBehaviour
{
    public Boombox box;

    public override void Interact() { if (box != null) box._Eject(); }
}
