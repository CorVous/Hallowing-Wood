using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

// Two-client check of ItemSync (12-06, Cor: "Can you do the 2-player test yourself?"). Only in the -perfMode itemtest
// build. Once two players are in, player 1 (the master) runs a fixed script of item actions and then player 2 takes
// some over; every client logs a snapshot of the test items every 3 s of server time ("[IT] snap <bucket> ..."), so
// the logs of the two clients can be compared bucket by bucket (tools: mech/itemsync/compare.py).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ItemSyncTest : UdonSharpBehaviour
{
    public ItemSync[] items;          // everything logged
    public ItemSync[] throwItems;     // thrown by player 1
    public ItemSync handItem;         // held in player 1's right hand (simulated grip)
    public ItemSync takeItem;         // player 2 takes it over
    public CampLantern lantern;
    public FireBucket bucket;
    public FireTinder tinder;
    public WoodPiece log, stick;
    public ShackSpawner shack;
    public Transform spot;

    int step = -1, lastBucket = -1; bool started;

    void Start() { SendCustomEventDelayedSeconds(nameof(_Wait), 5f); SendCustomEventDelayedSeconds(nameof(_SnapLoop), 1f); }

    public void _Wait()
    {
        if (VRCPlayerApi.GetPlayerCount() < 2) { SendCustomEventDelayedSeconds(nameof(_Wait), 2f); return; }
        if (started) return;
        started = true;
        VRCPlayerApi me = Networking.LocalPlayer;
        Debug.Log("[IT] go player " + me.playerId + " master " + me.isMaster);
        // both stand by the test spot (player 2 a few metres off)
        me.TeleportTo(spot.position + (me.isMaster ? new Vector3(-3f, 0f, 0f) : new Vector3(3f, 0f, 2f)), spot.rotation);
        SendCustomEventDelayedSeconds(nameof(_Step), 15f);
    }

    public void _Step()
    {
        step++;
        VRCPlayerApi me = Networking.LocalPlayer;
        bool p1 = me.isMaster;
        Debug.Log("[IT] step " + step + (p1 ? " (acting)" : ""));
        if (step == 0 && p1)
        {
            // throw four items from the spot, each a different way
            for (int i = 0; i < throwItems.Length; i++)
            {
                ItemSync s = throwItems[i]; if (s == null) continue;
                s.TakeOwn();
                Rigidbody rb = s.GetComponent<Rigidbody>();
                Vector3 at = spot.position + new Vector3(i * 0.6f, 1.2f, 0f);
                s.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, i * 40f, 0f));
                if (rb != null) { rb.isKinematic = false; rb.useGravity = true; rb.position = at; rb.velocity = new Vector3(0.5f, 2.5f, 1.5f + i * 0.5f); rb.angularVelocity = new Vector3(0f, 2f, 1f); }
                s.FlagDiscontinuity();
            }
        }
        if (step == 1 && p1 && handItem != null)
        {
            // simulated grip: in player 1's right hand, 10 cm along the bone
            handItem.TakeOwn();
            Rigidbody rb = handItem.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            handItem.held = true; handItem.ride = 1; handItem.rOff = new Vector3(0f, 0f, 0.1f); handItem.rRot = Quaternion.identity;
            handItem.Send();
        }
        if (step == 2 && p1)
        {
            if (handItem != null)
            {
                handItem.held = false; handItem.ride = -1;
                Rigidbody rb = handItem.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = false;
                handItem.TeleportTo(spot);
            }
            if (lantern != null) { ItemSync ls = lantern.GetComponent<ItemSync>(); if (ls != null) ls.TakeOwn(); lantern.lit = !lantern.lit; lantern._Apply(); }
            if (bucket != null) bucket.AddDirt(0.5f);
            if (tinder != null) tinder.Consume();
        }
        if (step == 3 && p1)
        {
            if (log != null && log.CanSplit) log.Split(Vector3.right); else Debug.Log("[IT] log can't split");
            if (stick != null) stick.Consume();
            if (shack != null) { GameObject g = shack.SpawnGet(0); Debug.Log("[IT] shack gave " + (g != null ? g.name : "nothing")); }
        }
        if (step == 4 && !p1 && takeItem != null)
        {
            // player 2 takes over a thrown item and moves it next to them
            takeItem.TakeOwn();
            Rigidbody rb = takeItem.GetComponent<Rigidbody>();
            Vector3 at = spot.position + new Vector3(3f, 1f, 3f);
            takeItem.transform.position = at;
            if (rb != null) { rb.isKinematic = false; rb.position = at; rb.velocity = new Vector3(0f, 1f, 0f); }
            takeItem.FlagDiscontinuity();
        }
        if (step < 6) SendCustomEventDelayedSeconds(nameof(_Step), 10f);
        else Debug.Log("[IT] done");
    }

    // a snapshot every 3 s of server time (the same bucket on every client)
    public void _SnapLoop()
    {
        int b = Networking.GetServerTimeInMilliseconds() / 3000;
        if (b != lastBucket && started) { lastBucket = b; Snap(b); }
        SendCustomEventDelayedSeconds(nameof(_SnapLoop), 0.1f);
    }

    void Snap(int b)
    {
        VRCPlayerApi p1 = null;
        VRCPlayerApi[] ps = new VRCPlayerApi[8]; VRCPlayerApi.GetPlayers(ps);
        for (int i = 0; i < ps.Length; i++) if (Utilities.IsValid(ps[i]) && ps[i].isMaster) p1 = ps[i];
        for (int i = 0; i < items.Length; i++)
        {
            ItemSync s = items[i]; if (s == null) continue;
            Rigidbody rb = s.GetComponent<Rigidbody>();
            string extra = "";
            if (s == handItem && Utilities.IsValid(p1)) extra = " hand=" + Vector3.Distance(s.transform.position, p1.GetBonePosition(HumanBodyBones.RightHand)).ToString("F3");
            CampLantern l = s.GetComponent<CampLantern>(); if (l != null) extra += " lit=" + l.lit;
            FireBucket bk = s.GetComponent<FireBucket>(); if (bk != null) extra += " bucket=" + bk.content + "/" + bk.amount.ToString("F2");
            WoodPiece w = s.GetComponent<WoodPiece>(); if (w != null) extra += " live=" + w.isLive + " split=" + w.isSplit;
            Debug.Log("[IT] snap " + b + " " + s.gameObject.name + "#" + i + " p=" + s.transform.position.ToString("F2")
                + " on=" + s.gameObject.activeInHierarchy + " k=" + (rb != null && rb.isKinematic) + " who=" + s.who + " held=" + s.held
                + " s0=" + s.s0 + " s1=" + s.s1 + extra);
        }
    }
}
