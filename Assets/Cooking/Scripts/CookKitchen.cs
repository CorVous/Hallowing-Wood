using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// Shared lookups for cooking: the fire, every vessel and food, and where things stack.
// No synced state of its own. With `demo` on it also runs a scripted demo on the master once two players
// are in, and every client logs what it sees, so two clients' logs can be compared.
// Heat: in the campsite world `campfires` holds the campfire kit's fire pool (fires appear wherever tinder is lit)
// and heat comes from whichever of them is burning; the cooking test scene leaves it empty and uses the fixed `fire`.
// Round 9 (Cor's 12-03 notes): every lookup skips empty slots in `vessels` / `foods` (a dish removed from the scene
// leaves a hole until the arrays are rebuilt); #19 on the cutting board food lies on the board's top (bits never
// pile, a piece only sits on another it is right on top of); #21 diced bits on a bread slice spread over it in one thin
// layer; #17 noodle cups: BowlUnder, CountIn, SpillContents.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CookKitchen : UdonSharpBehaviour
{
    public CookVessel[] vessels;   // 0 = skillet, then bowls, plate, board, egg carton, chicken tray
    public CookFood[] foods;
    public Transform fire;
    public Campfire[] campfires;
    public float fireRadius = 0.4f, coalRadius = 0.28f;
    public LayerMask groundMask = 1;
    public bool demo;
    public float logEvery = 5f;

    float logT, demoT; int demoStep;

    // ---- r31 (Cor 12-04: "once the cooking ingredients spawn, I kind of lag the hell out"): with 20 of everything the
    // shack holds ~1,500 foods and ~200 dishes, nearly all switched off in their pools. Every lookup used to walk the
    // whole of `foods` / `vessels` (several times a frame for each food or pot that is out). Now each food and dish
    // tells the kitchen when it comes on and goes off (OnEnable / OnDisable, on every client), and the lookups walk
    // only those: `live` / `vlive` hold their indices into `foods` / `vessels`. Indices themselves (vesselIdx, baseIdx,
    // synced) still point into the full arrays.
    [HideInInspector] public int[] live;
    [HideInInspector] public int liveN;
    [HideInInspector] public int[] vlive;
    [HideInInspector] public int vliveN;

    public void _FoodOn(int i)
    {
        if (i < 0 || foods == null || i >= foods.Length) return;
        if (live == null || live.Length < foods.Length) { int[] n = new int[foods.Length]; for (int k = 0; k < liveN; k++) n[k] = live[k]; live = n; }
        for (int k = 0; k < liveN; k++) if (live[k] == i) return;
        live[liveN] = i; liveN++;
    }

    public void _FoodOff(int i)
    {
        for (int k = 0; k < liveN; k++) if (live[k] == i) { liveN--; live[k] = live[liveN]; return; }
    }

    public void _VesselOn(int i)
    {
        if (i < 0 || vessels == null || i >= vessels.Length) return;
        if (vlive == null || vlive.Length < vessels.Length) { int[] n = new int[vessels.Length]; for (int k = 0; k < vliveN; k++) n[k] = vlive[k]; vlive = n; }
        for (int k = 0; k < vliveN; k++) if (vlive[k] == i) return;
        vlive[vliveN] = i; vliveN++;
    }

    public void _VesselOff(int i)
    {
        for (int k = 0; k < vliveN; k++) if (vlive[k] == i) { vliveN--; vlive[k] = vlive[vliveN]; return; }
    }

    // ---- r31b (Cor 12-04: "Should probably optimize the food in general"): asking every campfire of the pool for its heat
    // (an Udon call each, lit or not) was done for every food and pan that is out. Four times a second the kitchen
    // notes which fires are lit (`litFires`, `litN`) and whether there is any heat anywhere (`anyHeat`); HeatAt and
    // OnCoals ask only those, and a food or pan with no heat anywhere asks nothing. A fire that just caught is felt at
    // most a quarter second later; one that went out gives no heat at once (Campfire.HeatAt checks `lit` itself).
    [HideInInspector] public bool anyHeat = true;
    Campfire[] litFires; int litN;

    void Start() { _FireTick(); if (demo) _DemoFrame(); }

    public void _FireTick()
    {
        SendCustomEventDelayedSeconds(nameof(_FireTick), 0.25f);
        if (campfires == null || campfires.Length == 0) { anyHeat = fire != null; litN = 0; return; }   // the test scene's fixed fire
        if (litFires == null || litFires.Length != campfires.Length) litFires = new Campfire[campfires.Length];
        int n = 0;
        for (int i = 0; i < campfires.Length; i++)
        {
            Campfire c = campfires[i];
            if (c != null && c.lit) { litFires[n] = c; n++; }
        }
        litN = n; anyHeat = n > 0;
    }

    public float FireDist(Vector3 p)
    {
        Vector3 f = fire.position;
        return Mathf.Sqrt((p.x - f.x) * (p.x - f.x) + (p.z - f.z) * (p.z - f.z));
    }

    // 1 on the fire, falling off to 0 at twice the fire radius
    public float HeatAt(Vector3 p)
    {
        if (campfires != null && campfires.Length > 0)
        {
            float h = 0f;
            if (litFires == null) { for (int i = 0; i < campfires.Length; i++) if (campfires[i] != null) h = Mathf.Max(h, campfires[i].HeatAt(p)); }
            else for (int i = 0; i < litN; i++) h = Mathf.Max(h, litFires[i].HeatAt(p));   // r31b: only the lit ones
            return h;
        }
        if (Mathf.Abs(p.y - fire.position.y) > 0.6f) return 0f;
        float d = FireDist(p);
        if (d < fireRadius) return 1f;
        if (d < fireRadius * 2f) return (fireRadius * 2f - d) / fireRadius * 0.4f;
        return 0f;
    }

    // loose food lying in the fire itself (on the coals) chars
    public bool OnCoals(Vector3 p)
    {
        if (campfires != null && campfires.Length > 0)
        {
            int n = litFires == null ? campfires.Length : litN;   // r31b: only the lit ones
            for (int i = 0; i < n; i++)
            {
                Campfire c = litFires == null ? campfires[i] : litFires[i];
                if (c == null || !c.lit) continue;
                Vector3 q = c.pos;
                float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
                if (d < c.Radius() * 0.6f && p.y < q.y + 0.2f && c.HeatAt(p) > 0.2f) return true;
            }
            return false;
        }
        return FireDist(p) < coalRadius && p.y < fire.position.y + 0.15f;
    }

    public int IndexOfVessel(CookVessel v)
    {
        for (int i = 0; i < vessels.Length; i++) if (vessels[i] == v) return i;
        return -1;
    }

    public CookVessel VesselNear(Vector3 p, CookVessel exclude, float extra)
    {
        CookVessel best = null; float bd = 999f;
        for (int j = 0; j < vliveN; j++)
        {
            int i = vlive[j]; CookVessel v = vessels[i];
            if (v == null || v == exclude) continue;
            Vector3 q = v.transform.position;
            float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
            if (d < v.innerRadius + extra && p.y > q.y - 0.1f && p.y < q.y + 0.4f && d < bd) { bd = d; best = v; }
        }
        return best;
    }

    // where a food let go at its position goes: the nearest dish that takes it (a carton only its eggs, and only while
    // it has a free cup)
    public CookVessel VesselFor(CookFood f, float extra)
    {
        Vector3 p = f.transform.position;
        CookVessel best = null; float bd = 999f;
        for (int j = 0; j < vliveN; j++)
        {
            int i = vlive[j]; CookVessel v = vessels[i];
            if (v == null || !v.Accepts()) continue;
            if (v.only != "" && v.only != f.kind) continue;
            Vector3 q = v.transform.position;
            float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
            if (v.halfSize.x > 0f)
            {
                // the cutting board: anywhere over its whole top (round 6: food at the board's ends did not land on it)
                Vector3 lp = v.transform.InverseTransformPoint(p);
                if (Mathf.Abs(lp.x) >= v.halfSize.x + extra || Mathf.Abs(lp.z) >= v.halfSize.y + extra) continue;
                d = Mathf.Min(d, v.innerRadius);
            }
            else if (d >= v.innerRadius + extra) continue;
            if (p.y <= q.y - 0.1f || p.y >= q.y + 0.4f || d >= bd) continue;
            if (v.slots != null && v.slots.Length > 0 && FreeSlot(i, f, v.transform.InverseTransformPoint(p)) < 0) continue;
            bd = d; best = v;
        }
        return best;
    }

    // the free cup of holder `vessel` nearest `lp` (its local space), or -1 when every cup has a food in it
    public int FreeSlot(int vessel, CookFood self, Vector3 lp)
    {
        if (vessel < 0 || vessel >= vessels.Length || vessels[vessel] == null) return -1;
        Vector3[] s = vessels[vessel].slots;
        if (s == null) return -1;
        int best = -1; float bd = 999f;
        for (int k = 0; k < s.Length; k++)
        {
            bool taken = false;
            for (int j = 0; j < liveN && !taken; j++)
            {
                CookFood f = foods[live[j]];
                taken = f != null && f != self && f.vesselIdx == vessel && Vector3.Distance(f.localPos, s[k]) < 0.01f;
            }
            if (taken) continue;
            float d = Vector3.Distance(lp, s[k]);
            if (d < bd) { bd = d; best = k; }
        }
        return best;
    }

    // the dish under the rice spoon: one that takes rice (bowls, plates, the skillet), within `extra` of its rim
    public CookVessel RiceVesselNear(Vector3 p, float extra)
    {
        CookVessel best = null; float bd = 999f;
        for (int j = 0; j < vliveN; j++)
        {
            int i = vlive[j]; CookVessel v = vessels[i];
            if (v == null || !v.TakesRice()) continue;
            Vector3 q = v.transform.position;
            float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
            if (d < v.innerRadius + extra && p.y > q.y - 0.05f && p.y < q.y + 0.45f && d < bd) { bd = d; best = v; }
        }
        return best;
    }

    public int IndexOfFood(CookFood f)
    {
        for (int i = 0; i < foods.Length; i++) if (foods[i] == f) return i;
        return -1;
    }

    // ---- sandwiches (Cor 12-02 round 6 #13) ------------------------------------------------------------------------
    // the bread slice a food let go at its position lands on: a slice that is not itself on another slice, under it
    public CookFood BaseFor(CookFood f, float extra)
    {
        Vector3 p = f.transform.position;
        CookFood best = null; float bd = extra;
        for (int j = 0; j < liveN; j++)
        {
            int i = live[j]; CookFood b = foods[i];
            if (b == null || b == f || !b.isBase || !b.alive || b.baseIdx >= 0) continue;
            Vector3 q = b.PosNow();
            float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
            if (d < bd && p.y > q.y - 0.03f && p.y < q.y + 0.25f) { bd = d; best = b; }
        }
        return best;
    }

    public bool HasRiders(CookFood b)
    {
        int bi = IndexOfFood(b);
        if (bi < 0) return false;
        for (int j = 0; j < liveN; j++) { CookFood f = foods[live[j]]; if (f != null && f.baseIdx == bi) return true; }
        return false;
    }

    // height above the slice's top where a food dropped at xz (the slice's frame) sits: on whatever is stacked there.
    // Diced bits spread over the whole slice in a thin layer (#21): they count 4 mm, wherever they were dropped.
    public float StackHeight(int baseI, CookFood self, Vector2 xz)
    {
        if (baseI < 0 || baseI >= foods.Length || foods[baseI] == null) return 0f;
        float top = foods[baseI].Height(), h = 0f;
        for (int j = 0; j < liveN; j++)
        {
            int i = live[j]; CookFood f = foods[i];
            if (f == null || f == self || f.baseIdx != baseI) continue;
            if (f.IsSpread()) { h = Mathf.Max(h, f.localPos.y - top + 0.004f); continue; }
            Vector2 o = new Vector2(f.localPos.x, f.localPos.z);
            if (Vector2.Distance(o, xz) < 0.06f) h = Mathf.Max(h, f.localPos.y - top + f.Height());
        }
        return h;
    }

    // ---- the cutting board (round 6 #14) ---------------------------------------------------------------------------
    // the board whose top `p` is at (within its footprint, from `below` under the top to `above` over it), or null
    public CookVessel BoardUnder(Vector3 p, float below, float above)
    {
        for (int j = 0; j < vliveN; j++)
        {
            int i = vlive[j]; CookVessel v = vessels[i];
            if (v == null || v.kind != 3) continue;
            Vector3 lp = v.transform.InverseTransformPoint(p);
            float hx = v.halfSize.x > 0f ? v.halfSize.x : v.innerRadius, hz = v.halfSize.y > 0f ? v.halfSize.y : v.innerRadius;
            if (Mathf.Abs(lp.x) > hx || Mathf.Abs(lp.z) > hz) continue;
            if (lp.y > v.surfaceY - below && lp.y < v.surfaceY + above && v.transform.up.y > 0.7f) return v;
        }
        return null;
    }

    // the food lying on `board` nearest `p` (across), within r, that the knife can still cut
    public CookFood FoodOnBoard(CookVessel board, Vector3 p, float r)
    {
        int bi = IndexOfVessel(board);
        CookFood best = null; float bd = r;
        for (int j = 0; j < liveN; j++)
        {
            int i = live[j]; CookFood f = foods[i];
            if (f == null || f.vesselIdx != bi || !f.Cuttable()) continue;
            Vector3 q = f.transform.position;
            float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
            if (d < bd) { bd = d; best = f; }
        }
        return best;
    }

    public CookFood FoodNear(Vector3 p, float r)
    {
        CookFood best = null; float bd = r;
        for (int j = 0; j < liveN; j++)
        {
            CookFood f = foods[live[j]];
            if (f == null) continue;
            float d = Vector3.Distance(p, f.transform.position + Vector3.up * 0.02f);
            if (d < bd) { bd = d; best = f; }
        }
        return best;
    }

    // height above the vessel surface where a piled food dropped at xz should sit. On the cutting board (#19: pieces
    // and bits "snap above it and pop upward") food lies on the board's top: diced bits never pile and are never piled
    // on, and a piece only sits on another piece it is dropped right on top of (3 cm), not on everything within 7 cm.
    // r33: `floor` is the height (dish space) the caller lays the food at when nothing is under it (the dish's curved
    // floor or the rice ball right there, CookVessel.SurfaceAt); diced bits spread in the dish are a layer the food lies
    // on (Cor 12-04: food sensibly placed; before, a piece sat inside the spread bits at the dish's middle)
    public float PileHeight(int vessel, CookFood self, Vector2 xz, float floor)
    {
        if (vessel < 0 || vessel >= vessels.Length || vessels[vessel] == null) return 0f;
        CookVessel v = vessels[vessel];
        bool board = v.kind == 3;
        if (board && self.IsSpread()) return 0f;
        // floating in broth (a noodle cup, a bowl of ramen): bits and slices bob side by side, a few mm apart in height
        if (v.Liquid()) return 0.003f * CountIn(vessel);
        float h = 0f, reach = board ? 0.03f : 0.07f;
        for (int j = 0; j < liveN; j++)
        {
            int i = live[j]; CookFood f = foods[i];
            if (f == null || f == self || f.vesselIdx != vessel || !f.alive) continue;
            if (f.IsSpread())
            {
                if (!board) h = Mathf.Max(h, f.localPos.y - v.surfaceY - v.RiceLift() + 0.008f);   // over the spread layer
                continue;
            }
            Vector2 o = new Vector2(f.localPos.x, f.localPos.z);
            if (Vector2.Distance(o, xz) < reach) h = Mathf.Max(h, f.localPos.y - floor + f.Height());
        }
        return h;
    }

    public int CountSpread(int vessel, CookFood self)
    {
        int n = 0;
        for (int j = 0; j < liveN; j++) { CookFood f = foods[live[j]]; if (f != null && f != self && f.vesselIdx == vessel && f.IsSpread()) n++; }
        return n;
    }

    // ---- noodle cups (#17) -----------------------------------------------------------------------------------------
    public int CountIn(int vessel)
    {
        int n = 0;
        for (int j = 0; j < liveN; j++) { CookFood f = foods[live[j]]; if (f != null && f.alive && f.vesselIdx == vessel) n++; }
        return n;
    }

    // the bowl under a cup's mouth (`p`): within its rim, a little below to well above it
    public CookVessel BowlUnder(Vector3 p, CookVessel exclude)
    {
        CookVessel best = null; float bd = 999f;
        for (int j = 0; j < vliveN; j++)
        {
            int i = vlive[j]; CookVessel v = vessels[i];
            if (v == null || v == exclude || v.kind != 1) continue;
            Vector3 q = v.transform.position;
            float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
            if (d < v.innerRadius + 0.05f && p.y > q.y - 0.02f && p.y < q.y + 0.35f && d < bd) { bd = d; best = v; }
        }
        return best;
    }

    // the open dry cup under the cooking pot's lip `p` (ramen round 2)
    public CookVessel CupUnder(Vector3 p)
    {
        CookVessel best = null; float bd = 999f;
        for (int j = 0; j < vliveN; j++)
        {
            int i = vlive[j]; CookVessel v = vessels[i];
            if (v == null || !v.TakesWater()) continue;
            Vector3 q = v.transform.position;
            float d = Mathf.Sqrt((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z));
            if (d < v.innerRadius + 0.06f && p.y > q.y && p.y < q.y + 0.45f && d < bd) { bd = d; best = v; }
        }
        return best;
    }

    // a cup tipped out over nothing: what was in it falls out
    public void SpillContents(CookVessel from)
    {
        int fi = IndexOfVessel(from);
        for (int j = 0; j < liveN; j++) { CookFood f = foods[live[j]]; if (f != null && f.vesselIdx == fi) f.Spill(); }
    }

    // tip everything in one vessel into another (skillet onto a bowl)
    public void MoveContents(CookVessel from, CookVessel to)
    {
        if (from == null || to == null) return;
        int fi = IndexOfVessel(from);
        if (fi < 0) return;
        // r25b: the rice goes in first (the food lands on it, not under it: `pendingRice` lifts it while the AddRice
        // events are on their way to the dish's owner), and stays in `from` when `to` takes no rice
        int addRice = from.rice > 0 && to.TakesRice() ? Mathf.Min(from.rice, Mathf.Max(0, to.riceMax - to.rice)) : 0;
        to.pendingRice = addRice;
        int k = 0;
        for (int j = 0; j < liveN; j++)
        {
            CookFood f = foods[live[j]];
            if (f == null || f.vesselIdx != fi) continue;
            Vector3 p = to.transform.position + new Vector3((k % 3 - 1) * 0.025f, 0.1f, (k / 3) * 0.025f - 0.02f);
            f.MoveInto(to, p);
            k++;
        }
        to.pendingRice = 0;
        // and its rice: one AddRice per scoop to whoever owns the dish (the dropper owns `from`)
        for (int r = 0; r < addRice; r++) to.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(CookVessel.AddRice));
        if (to.TakesRice()) from.rice = 0;
        Debug.Log("[Cook] served " + k + " from " + from.name + " into " + to.name);
    }

    // was Update (r10, 12-06): only the demo used it; it runs per frame only in demo exports
    public void _DemoFrame()
    {
        if (!demo) return;
        SendCustomEventDelayedFrames(nameof(_DemoFrame), 1);
        // r31: the state log (every food and dish, every 5 s) only with the demo: with 20 of everything it was ~450
        // Debug.Log lines every 5 s on every client
        if (!demo) return;
        logT += Time.deltaTime;
        if (logT > logEvery) { logT = 0f; LogState(); }
        // the demo uses foods 0, 1 and 3 (the kit itself has no food now: it is the picnic table's or the test table's)
        if (demo && foods.Length >= 4 && Networking.IsMaster && VRCPlayerApi.GetPlayerCount() >= 2) { demoT += Time.deltaTime; RunDemo(); }
    }

    void RunDemo()
    {
        if (demoStep == 0 && demoT > 10f)
        {
            Debug.Log("[Cook] demo start");
            // campsite world: if a fire is burning (-fireDemo lights one), put the skillet on it first
            if (campfires != null)
                for (int i = 0; i < campfires.Length; i++)
                    if (campfires[i] != null && campfires[i].lit)
                    {
                        vessels[0].DemoMove(campfires[i].pos + new Vector3(0.25f, 0f, 0f));
                        Debug.Log("[Cook] demo skillet onto lit fire " + i);
                        break;
                    }
            foods[0].DemoInto(vessels[0]); demoStep++;
        }
        else if (demoStep == 1 && demoT > 12f) { foods[3].Hand(); foods[3].DemoInto(vessels[0]); demoStep++; }
        else if (demoStep == 2 && demoT > 14f) { foods[0].Cut(); demoStep++; }
        else if (demoStep == 3 && demoT > 15f) { foods[0].Cut(); demoStep++; }
        else if (demoStep == 4 && demoT > 16f) { foods[1].Cut(); foods[1].DemoInto(vessels[1]); demoStep++; }
        else if (demoStep == 5 && demoT > 28f) { MoveContents(vessels[0], vessels[1]); vessels[0].DemoMove(vessels[0].transform.position + new Vector3(-0.5f, 0f, 0f)); demoStep++; }
        else if (demoStep == 6 && demoT > 32f) { vessels[1].DemoMove(vessels[1].transform.position + new Vector3(0f, 0f, 0.35f)); demoStep++; }
        else if (demoStep == 7 && demoT > 36f) { Debug.Log("[Cook] demo done"); demoStep++; }
    }

    public void LogState()
    {
        VRCPlayerApi me = Networking.LocalPlayer;
        string who = me == null ? "?" : me.displayName;
        Debug.Log("[Cook] state from " + who + " players=" + VRCPlayerApi.GetPlayerCount() + " master=" + Networking.IsMaster);
        for (int j = 0; j < liveN; j++) if (foods[live[j]] != null && foods[live[j]].alive) Debug.Log("[Cook] " + foods[live[j]].Describe());
        for (int i = 0; i < vessels.Length; i++)
        {
            if (vessels[i] == null) continue;
            Vector3 p = vessels[i].transform.position;
            Debug.Log("[Cook] vessel " + vessels[i].name + " pos=" + p.x.ToString("F2") + "," + p.y.ToString("F2") + "," + p.z.ToString("F2") + " heat=" + HeatAt(p).ToString("F2") + " rice=" + vessels[i].rice);
        }
    }
}
