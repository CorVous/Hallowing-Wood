using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// Camp counselors (Cor 12-03 round 7 #29, #31, #35, #36). One Manual-sync behaviour holds who the counselors are
// (`ids`, VRChat player ids) and whether the role is open to claim (`locked`). A "Claim camp counselor" row on the
// counselor board in the supply shack adds the presser and closes the role again (the row disappears for everyone);
// any counselor can open it again ("Unlock") so more people can claim it. When no counselor is left in the instance
// (they all left), the role is open again. Whoever changes it takes ownership and sends the state (late joiners get
// it too); the owner drops players who left (OnPlayerLeft, and a check shortly after, whoever owns it by then).
// What a counselor gets is local: on a counselor's client the staff boards (the shack's spawner and tape boards, the
// camp options board, the teleport boards at every teleport spot) show and take the laser; on everyone else's their
// canvases and laser colliders are off (Canvas.enabled, through the board's CanvasNear where it has one / Collider.enabled, not SetActive: the options board's switch
// rows are refreshed by CampLights and must stay initialised). The counselor board's own cards are toggled with
// SetActive (only CounselorButtons live there). "Reset all tents" (two presses) calls _CounselorReset on every tent.
// r31: "Empty the trash cans" (LitterManager._EmptyCans: every can's trash goes back where it lay), and the camp
// chalkboard (CampChalkboard) asks IsCounselor before it takes what was written; its laser colliders are staff colliders.
// r33 #7 (Cor 12-04, 4:17): the trash row empties ONE can and deletes its trash (LitterManager._EmptyCan: the pieces
// leave the world for good). The row shows one can at a time, only cans with trash in them: "Can near the bus stop",
// how many pieces, and < > to go through the others; Empty asks for a second press. The row refreshes every 2 s
// while this player is a counselor (cans move, trash goes in), and not at all for anyone else.
// Nothing runs per frame.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class CampCounselor : UdonSharpBehaviour
{
    [UdonSynced] public int[] ids = new int[0];
    [UdonSynced] public bool locked = false;

    public Canvas[] staffCanvases;              // counselor-only boards
    public Collider[] staffColliders;           // their laser colliders
    public Canvas boardCanvas;                  // the counselor board: shown to counselors, and to others while the role is open
    public Collider boardCollider;
    public GameObject claimCard;                // "Claim camp counselor"
    public GameObject staffCard;                // the counselors' controls
    public Text status;                         // who the counselors are
    public Text lockLabel, lockSub, lockGo;     // the Unlock / Lock row
    public Text resetLabel, resetGo;            // the tent reset row (asks for a second press)
    public VRC.Udon.UdonBehaviour[] tents;      // TentManager: _CounselorReset
    public LitterManager litter;                // r31: "Empty the trash cans"
    public Text trashSub, trashGo;              // that row's second line and its pill (shows how many went out for a moment)
    public Text trashLabel;                     // r33: which can ("Can near the bus stop")
    public Transform[] places;                  // r33: named places, to say where a can is
    public string[] placeNames;                 // ... "the bus stop"
    public GameObject trashPrev, trashNext;     // r33: the < > plates (hidden when there is one can or none)

    bool mine, armed;
    int trashSel = -1;                          // r33: the shown can (index into litter.bags)
    bool trashArmed, trashTicking, trashShowingDone;
    int trashArmSerial;
    int armSerial;
    float claimUntil;   // r25b: our claim is still being sent: if another claim overwrote it, ours is added back

    void Start() { Apply(); }

    bool Has(int id)
    {
        if (ids == null) return false;
        for (int i = 0; i < ids.Length; i++) if (ids[i] == id) return true;
        return false;
    }

    // for other behaviours (the chalkboard): is this player a counselor?
    public bool IsCounselor(int playerId) { return Has(playerId); }

    bool IsOpen() { return ids == null || ids.Length == 0 || !locked; }

    void TakeOwner() { if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }

    // ---- buttons (CounselorButton) ------------------------------------------------------------------------------------
    public void _Claim()
    {
        var me = Networking.LocalPlayer;
        if (me == null || Has(me.playerId) || !IsOpen()) return;
        claimUntil = Time.time + 6f;
        AddMe(me);
    }

    void AddMe(VRCPlayerApi me)
    {
        TakeOwner();
        int n = ids == null ? 0 : ids.Length;
        var a = new int[n + 1];
        for (int i = 0; i < n; i++) a[i] = ids[i];
        a[n] = me.playerId;
        ids = a; locked = true;
        RequestSerialization();
        Debug.Log("[Counselor] " + me.displayName + " claimed camp counselor (" + ids.Length + " now)");
        Apply();
    }

    public void _ToggleLock()
    {
        var me = Networking.LocalPlayer;
        if (me == null || !Has(me.playerId)) return;
        TakeOwner();
        locked = !locked;
        RequestSerialization();
        Debug.Log("[Counselor] role " + (locked ? "closed" : "open to claim"));
        Apply();
    }

    public void _ResetTents()
    {
        var me = Networking.LocalPlayer;
        if (me == null || !Has(me.playerId)) return;
        if (!armed)
        {   // first press: ask again for 4 s
            armed = true; armSerial++;
            ShowReset();
            SendCustomEventDelayedSeconds(nameof(_Disarm), 4f);
            return;
        }
        armed = false; ShowReset();
        int n = 0;
        if (tents != null)
            for (int i = 0; i < tents.Length; i++)
                if (tents[i] != null) { tents[i].SendCustomEvent("_CounselorReset"); n++; }
        Debug.Log("[Counselor] reset " + n + " tent(s)");
    }

    // r33 #7: the shown can's trash is deleted (two presses)
    public void _EmptyTrash()
    {
        var me = Networking.LocalPlayer;
        if (me == null || !Has(me.playerId) || litter == null || trashShowingDone) return;   // r35: no second can armed under "Done"
        ValidTrashSel();
        if (trashSel < 0) { ShowTrash(); return; }
        if (!trashArmed)
        {
            trashArmed = true; trashArmSerial++;
            ShowTrash();
            SendCustomEventDelayedSeconds(nameof(_TrashDisarm), 4f);
            return;
        }
        trashArmed = false;
        string where = Where(trashSel);
        int n = litter._EmptyCan(trashSel);
        Debug.Log("[Counselor] emptied the can " + where + " (" + n + " piece(s))");
        trashShowingDone = true;
        if (trashLabel != null) trashLabel.text = "Emptied the can " + where;
        if (trashSub != null) trashSub.text = n + (n == 1 ? " piece of trash is gone" : " pieces of trash are gone");
        if (trashGo != null) trashGo.text = "Done";
        SendCustomEventDelayedSeconds(nameof(_TrashShown), 3f);
    }

    public void _TrashShown() { trashShowingDone = false; trashSel = -1; ShowTrash(); }

    public void _TrashDisarm()
    {
        trashArmSerial--;
        if (trashArmSerial > 0) return;
        trashArmSerial = 0;
        if (trashArmed) { trashArmed = false; ShowTrash(); }
    }

    public void _TrashPrev() { StepTrash(-1); }
    public void _TrashNext() { StepTrash(1); }

    void StepTrash(int d)
    {
        var me = Networking.LocalPlayer;
        if (me == null || !Has(me.playerId) || litter == null || litter.bags == null) return;
        int n = litter.bags.Length;
        if (n == 0) return;
        int start = trashSel < 0 ? 0 : trashSel;
        for (int k = 1; k <= n; k++)
        {
            int b = ((start + d * k) % n + n) % n;
            if (HasTrash(b)) { trashSel = b; break; }
        }
        trashArmed = false;
        ShowTrash();
    }

    bool HasTrash(int b) { return litter != null && litter.bags[b] != null && litter.CountIn(b) > 0; }

    void ValidTrashSel()
    {
        if (litter == null || litter.bags == null) { trashSel = -1; return; }
        if (trashSel >= 0 && trashSel < litter.bags.Length && HasTrash(trashSel)) return;
        trashSel = -1;
        for (int b = 0; b < litter.bags.Length; b++) if (HasTrash(b)) { trashSel = b; return; }
    }

    // "near the bus stop", by the nearest named place
    string Where(int b)
    {
        if (places == null || placeNames == null || litter == null || litter.bags[b] == null) return "";
        Vector3 p = litter.bags[b].transform.position;
        float best = float.MaxValue; int bi = -1;
        for (int i = 0; i < places.Length && i < placeNames.Length; i++)
        {
            if (places[i] == null) continue;
            float d = Vector3.Distance(p, places[i].position);
            if (d < best) { best = d; bi = i; }
        }
        if (bi < 0) return "";
        if (best > 80f) return "out in the forest";
        return "near " + placeNames[bi];
    }

    void ShowTrash()
    {
        if (trashShowingDone || litter == null) return;
        ValidTrashSel();
        int cans = 0;
        if (litter.bags != null) for (int b = 0; b < litter.bags.Length; b++) if (HasTrash(b)) cans++;
        if (trashPrev != null) trashPrev.SetActive(cans > 1);
        if (trashNext != null) trashNext.SetActive(cans > 1);
        if (trashSel < 0)
        {
            if (trashLabel != null) trashLabel.text = "Trash cans";
            if (trashSub != null) trashSub.text = "Every can is empty";
            if (trashGo != null) trashGo.text = "Empty";
            return;
        }
        int n = litter.CountIn(trashSel);
        string w = Where(trashSel);
        if (trashLabel != null) trashLabel.text = w.Length > 0 ? "Can " + w : "Trash can";
        if (trashSub != null) trashSub.text = trashArmed ? "Press again: its trash is deleted"
            : n + (n == 1 ? " piece" : " pieces") + " in it" + (cans > 1 ? ", " + cans + " cans with trash" : "");
        if (trashGo != null) trashGo.text = trashArmed ? "Sure?" : "Empty";
    }

    public void _TrashTick()
    {
        trashTicking = false;
        if (!mine) return;
        ShowTrash();
        trashTicking = true;
        SendCustomEventDelayedSeconds(nameof(_TrashTick), 2f);
    }

    public void _Disarm()
    {
        armSerial--;
        if (armSerial > 0) return;   // a later first press re-armed it: its own timer disarms
        armSerial = 0;
        if (armed) { armed = false; ShowReset(); }
    }

    // ---- sync ----------------------------------------------------------------------------------------------------------
    public override void OnDeserialization()
    {
        // two claims at the same moment: the later one's list replaced ours, so ours goes back on (on top of theirs)
        var me = Networking.LocalPlayer;
        if (me != null && claimUntil > 0f)
        {
            if (Has(me.playerId) || Time.time > claimUntil) claimUntil = 0f;
            else { AddMe(me); return; }
        }
        Apply();
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (player != null && Networking.IsOwner(gameObject) && Has(player.playerId)) Remove(player.playerId);
        SendCustomEventDelayedSeconds(nameof(_Prune), 1.5f);   // whoever owns it by then (the owner may be the one who left)
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        if (player != null && player.isLocal) SendCustomEventDelayedSeconds(nameof(_Prune), 0.5f);
    }

    // the owner drops ids of players no longer here
    public void _Prune()
    {
        if (!Networking.IsOwner(gameObject) || ids == null) { Apply(); return; }
        int keep = 0;
        for (int i = 0; i < ids.Length; i++) if (Here(ids[i])) keep++;
        if (keep != ids.Length)
        {
            var a = new int[keep]; int k = 0;
            for (int i = 0; i < ids.Length; i++) if (Here(ids[i])) a[k++] = ids[i];
            ids = a;
            RequestSerialization();
            Debug.Log("[Counselor] " + keep + " counselor(s) left in the instance" + (keep == 0 ? ": the role is open again" : ""));
        }
        Apply();
    }

    bool Here(int id)
    {
        var p = VRCPlayerApi.GetPlayerById(id);
        return Utilities.IsValid(p);
    }

    void Remove(int id)
    {
        int n = 0;
        for (int i = 0; i < ids.Length; i++) if (ids[i] != id) n++;
        var a = new int[n]; int k = 0;
        for (int i = 0; i < ids.Length; i++) if (ids[i] != id) a[k++] = ids[i];
        ids = a;
        RequestSerialization();
        Apply();
    }

    // ---- what this client shows -------------------------------------------------------------------------------------------
    public void Apply()
    {
        var me = Networking.LocalPlayer;
        mine = me != null && Has(me.playerId);
        bool open = IsOpen();
        if (staffCanvases != null) for (int i = 0; i < staffCanvases.Length; i++) Show(staffCanvases[i], mine);
        if (staffColliders != null) for (int i = 0; i < staffColliders.Length; i++) if (staffColliders[i] != null) staffColliders[i].enabled = mine;
        bool board = mine || open;
        Show(boardCanvas, board);
        if (boardCollider != null) boardCollider.enabled = board;
        if (claimCard != null) claimCard.SetActive(!mine && open);
        if (staffCard != null) staffCard.SetActive(mine);
        if (!mine && armed) armed = false;
        if (!mine) trashArmed = false;
        if (mine && !trashTicking && litter != null) { trashTicking = true; SendCustomEventDelayedSeconds(nameof(_TrashTick), 0.5f); }

        if (status != null)
        {
            string s = "";
            int n = ids == null ? 0 : ids.Length;
            for (int i = 0; i < n; i++)
            {
                var p = VRCPlayerApi.GetPlayerById(ids[i]);
                if (!Utilities.IsValid(p)) continue;
                if (s.Length > 0) s += ", ";
                s += p.displayName;
            }
            status.text = s.Length > 0 ? "Counselors: " + s : "No counselors yet";
        }
        if (lockLabel != null) lockLabel.text = locked ? "Let others claim it" : "Others can claim it now";
        if (lockSub != null) lockSub.text = locked ? "Shows the claim button again" : "Hide the claim button again";
        if (lockGo != null) lockGo.text = locked ? "Unlock" : "Lock";
        ShowReset();
    }

    // 12-10: a board with a CanvasNear (on only within 20 m) is shown or kept off through it; CanvasNear used to switch a
    // counselor-only board back on for anyone who walked up to it (the teleport maps showed to everyone)
    void Show(Canvas c, bool show)
    {
        if (c == null) return;
        CanvasNear cn = c.GetComponent<CanvasNear>();
        if (cn != null) { cn.blocked = !show; cn._Apply(); }
        else c.enabled = show;
    }

    void ShowReset()
    {
        if (resetLabel != null) resetLabel.text = armed ? "Press again to reset" : "Reset all tents";
        if (resetGo != null) resetGo.text = armed ? "Sure?" : "Reset";
    }
}
