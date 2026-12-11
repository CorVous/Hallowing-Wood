using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// The camp chalkboard (r31, Cor: "the camp counselor should be able to click on the chalkboard so that they can write
// text on it"). Each face of the board carries a world-space canvas with one uGUI InputField over the slate, in white
// chalk-ish letters. A counselor points the laser at the board and clicks: VRChat opens its keyboard on the field, and
// when the typing ends (Enter, or the keyboard closes) the field's onEndEdit calls _EndEdit here (a persistent
// listener set by the patch, R9Chalkboard). Only counselors can write: the faces' laser colliders are CampCounselor
// staff colliders (off on everyone else's client), and _EndEdit checks again and puts the board's text back if someone
// else got a field to change. Nothing runs per frame.
// r35 (Cor 12-04: "make both sides independently editable"): each face has its own synced text (message for face 0,
// message1 for face 1; Manual sync, at most `maxLength` letters each), so the two sides can say different things.
// 12-11 (Cor: no admin panels): anyone can write; the faces' laser colliders are no longer staff colliders.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CampChalkboard : UdonSharpBehaviour
{
    public CampCounselor counselor;
    public InputField[] fields;                 // one per face of the board; fields[i] shows face i's text
    public int maxLength = 300;
    [UdonSynced] public string message = "";    // face 0 (the name is kept so the scene's saved text carries over)
    [UdonSynced] public string message1 = "";   // face 1

    void Start() { Show(); }

    string Text(int i) { string s = i == 0 ? message : message1; return s == null ? "" : s; }

    public void _EndEdit()
    {
        if (fields == null) return;
        // the field that was written in is the one whose text differs from its face's
        int face = -1;
        for (int i = 0; i < fields.Length && i < 2; i++)
            if (fields[i] != null && fields[i].text != Text(i)) { face = i; break; }
        if (face < 0) return;
        string s = fields[face].text;
        var me = Networking.LocalPlayer;
        if (me == null) { Show(); return; }
        if (s.Length > maxLength) s = s.Substring(0, maxLength);
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(me, gameObject);
        if (face == 0) message = s; else message1 = s;
        RequestSerialization();
        Show();
        Debug.Log("[Counselor] " + me.displayName + " wrote on the chalkboard, side " + face + " (" + s.Length + " letters)");
    }

    public override void OnDeserialization() { Show(); }

    void Show()
    {
        if (fields == null) return;
        for (int i = 0; i < fields.Length && i < 2; i++)
        {
            string s = Text(i);
            if (fields[i] != null && fields[i].text != s) fields[i].text = s;
        }
    }
}
