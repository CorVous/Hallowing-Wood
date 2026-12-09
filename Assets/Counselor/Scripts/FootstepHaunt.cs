using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// Footsteps in the forest (Cor 12-03: "make it so that camp counselor can make it so that specific people in the instance
// can hear random footsteps in the forest very rarely"). One Manual-sync behaviour (Supply/Haunt, made by R9Haunt):
//  - `chosen` holds the player ids that hear them (at most Cap). A counselor presses a player's row on the footsteps
//    board beside the counselor board (HauntButton -> _Toggle): they take ownership, change the list and send it. The
//    board is counselor-only like the other staff boards (its canvas and laser collider are in CampCounselor's
//    staffCanvases / staffColliders), and _Toggle asks CampCounselor.IsCounselor as well. Players who leave drop out
//    (the owner prunes them, as CampCounselor does).
//  - On a chosen player's own client one slow timer runs (nothing at all on anyone else's): every few minutes
//    (minMinutes..maxMinutes, the first time firstMinMinutes..firstMaxMinutes after being chosen) it checks the player is
//    out in the forest: standing on the terrain on forest floor, trail or moss (FootstepPlayer's surface map), no lake or
//    river within waterClear, not in a building's box or by a seat (stations: tent beds, the cart, the tube, benches),
//    nobody else within clearOfPlayers. If not, it looks again in retrySeconds. If so, someone walks behind them:
//    3-7 steps starting 6-12 m behind where their head faces, slowly coming closer or passing by to the side, a
//    hesitation now and then, then nothing. The steps are FootstepPlayer's own takes for the ground they land on, from
//    one 3D source that only this client plays (so only the chosen player hears it), at the player's Footsteps volume
//    (CampVolume.footsteps). Nothing is synced per step.
// The board's rows show the players here (sorted by join order), refreshed on join / leave; a row is a player's name and
// an On / Off pill. Colours come from the patch (CampUI's palette) so the board follows the camp theme.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class FootstepHaunt : UdonSharpBehaviour
{
    public const int Cap = 32;

    [UdonSynced] public int[] chosen = new int[0];

    [Header("Who may choose")]
    public CampCounselor counselor;

    [Header("The board (R9Haunt)")]
    public GameObject[] slotRows;           // one row per slot, hidden when nobody is in it
    public Text[] slotNames;
    public Image[] slotPills;
    public Text[] slotPillText;
    public Text status;                     // how many hear them
    public Color onColor = new Color(0.18f, 0.49f, 0.96f), offColor = new Color(0.23f, 0.27f, 0.31f);
    public Color onInk = Color.white, offInk = new Color(0.58f, 0.63f, 0.68f);

    [Header("How often (minutes)")]
    public float firstMinMinutes = 2f, firstMaxMinutes = 6f;   // after being chosen
    public float minMinutes = 4f, maxMinutes = 10f;            // between runs
    public float retrySeconds = 30f;                           // not out in the forest when it was due: look again

    [Header("Where")]
    public float clearOfPlayers = 6f;       // nobody else this close
    public float waterClear = 10f;          // no lake / river cell this close
    public Vector3[] indoorMin, indoorMax;  // buildings' boxes (world, margin included)
    public Vector3[] seats;                 // every station in the scene
    public float seatClear = 1.5f;

    [Header("The walker")]
    public int stepsMin = 3, stepsMax = 7;
    public float distMin = 6f, distMax = 12f;      // where the first step lands, behind the player
    public float behindSpread = 40f;               // degrees either side of straight behind
    public float strideMin = 0.55f, strideMax = 0.75f;
    public float paceMin = 0.6f, paceMax = 0.85f;  // seconds between steps: a slow, careful walk
    [Range(0f, 1f)] public float pauseChance = 0.2f;
    public float pauseMin = 0.7f, pauseMax = 1.4f; // a hesitation now and then
    public float stopShort = 4f;                   // never comes closer than this
    [Range(0f, 1f)] public float passChance = 0.4f;
    public float volume = 0.7f;                    // x the Footsteps volume

    [Header("Sound")]
    public FootstepPlayer steps;            // the clips, the surface map, the terrain collider
    public CampVolume campVolume;           // the player's Footsteps level
    public AudioSource source;              // 3D, local only

    VRCPlayerApi[] players = new VRCPlayerApi[100];
    int[] here = new int[100];
    int[] slotIds = new int[0];
    int shown, total;
    int mask;

    bool wasChosen, ticking, running;
    float nextAt;
    Vector3 walkPos, walkDir, anchor;
    int stepsLeft, stepIndex, lastClip = -1;

    void Start()
    {
        // what feet stand on: everything but players, pickups, UI, mirrors and Ignore Raycast (as FootstepPlayer)
        mask = ~((1 << 2) | (1 << 5) | (1 << 9) | (1 << 10) | (1 << 13) | (1 << 18));
        if (slotRows != null) slotIds = new int[slotRows.Length];
        _RefreshList();
        Changed();
    }

    bool Has(int id)
    {
        if (chosen == null) return false;
        for (int i = 0; i < chosen.Length; i++) if (chosen[i] == id) return true;
        return false;
    }

    void TakeOwner() { if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject); }

    // ---- the board -------------------------------------------------------------------------------------------------------
    // a row was pressed (HauntButton): that player in or out of the list, counselors only
    public void _Toggle(int slot)
    {
        var me = Networking.LocalPlayer;
        if (me == null || counselor == null || !counselor.IsCounselor(me.playerId)) return;
        if (slot < 0 || slot >= shown) return;
        int id = slotIds[slot];
        var p = VRCPlayerApi.GetPlayerById(id);
        if (!Utilities.IsValid(p)) return;
        TakeOwner();
        int n = chosen == null ? 0 : chosen.Length;
        if (Has(id))
        {
            var a = new int[n - 1]; int k = 0;
            for (int i = 0; i < n; i++) if (chosen[i] != id) a[k++] = chosen[i];
            chosen = a;
            Debug.Log("[Haunt] " + me.displayName + " took " + p.displayName + " off the footsteps list (" + chosen.Length + " left)");
        }
        else
        {
            if (n >= Cap) return;
            var a = new int[n + 1];
            for (int i = 0; i < n; i++) a[i] = chosen[i];
            a[n] = id;
            chosen = a;
            Debug.Log("[Haunt] " + me.displayName + " put " + p.displayName + " on the footsteps list (" + chosen.Length + " now)");
        }
        RequestSerialization();
        Changed();
    }

    // who is here, by join order (player ids go up as people join); the first slotRows.Length get a row
    public void _RefreshList()
    {
        int n = VRCPlayerApi.GetPlayerCount();
        if (n > players.Length) n = players.Length;
        VRCPlayerApi.GetPlayers(players);
        int c = 0;
        for (int i = 0; i < n; i++)
        {
            var p = players[i];
            if (!Utilities.IsValid(p)) continue;
            int id = p.playerId;
            int j = c - 1;
            while (j >= 0 && here[j] > id) { here[j + 1] = here[j]; j--; }
            here[j + 1] = id;
            c++;
        }
        if (slotRows != null && slotIds.Length != slotRows.Length) slotIds = new int[slotRows.Length];
        total = c;
        shown = Mathf.Min(c, slotIds.Length);
        for (int i = 0; i < shown; i++) slotIds[i] = here[i];
        ShowSlots();
    }

    void ShowSlots()
    {
        if (slotRows == null) return;
        for (int i = 0; i < slotRows.Length; i++)
        {
            if (slotRows[i] == null) continue;
            bool used = i < shown;
            if (slotRows[i].activeSelf != used) slotRows[i].SetActive(used);
            if (!used) continue;
            var p = VRCPlayerApi.GetPlayerById(slotIds[i]);
            bool on = Has(slotIds[i]);
            if (slotNames != null && i < slotNames.Length && slotNames[i] != null) slotNames[i].text = Utilities.IsValid(p) ? p.displayName : "...";
            if (slotPills != null && i < slotPills.Length && slotPills[i] != null) slotPills[i].color = on ? onColor : offColor;
            if (slotPillText != null && i < slotPillText.Length && slotPillText[i] != null)
            {
                slotPillText[i].text = on ? "On" : "Off";
                slotPillText[i].color = on ? onInk : offInk;
            }
        }
        if (status != null)
        {
            int heard = 0;
            if (chosen != null) for (int i = 0; i < chosen.Length; i++) if (Utilities.IsValid(VRCPlayerApi.GetPlayerById(chosen[i]))) heard++;
            string s = heard == 0 ? "Nobody hears them right now" : (heard == 1 ? "1 person hears them" : heard + " people hear them");
            if (total > shown) s += " (" + (total - shown) + " more players than rows)";
            status.text = s;
        }
    }

    void Changed()
    {
        ShowSlots();
        Arm();
    }

    // ---- sync ------------------------------------------------------------------------------------------------------------
    public override void OnDeserialization() { Changed(); }

    public override void OnPlayerJoined(VRCPlayerApi player) { _RefreshList(); }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (player != null && Networking.IsOwner(gameObject) && Has(player.playerId)) Remove(player.playerId);
        SendCustomEventDelayedFrames(nameof(_RefreshList), 1);          // the one leaving is still in the list now
        SendCustomEventDelayedSeconds(nameof(_Prune), 1.5f);            // whoever owns it by then (the owner may be the one who left)
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        if (player != null && player.isLocal) SendCustomEventDelayedSeconds(nameof(_Prune), 0.5f);
    }

    // the owner drops ids of players no longer here
    public void _Prune()
    {
        if (!Networking.IsOwner(gameObject) || chosen == null) return;
        int keep = 0;
        for (int i = 0; i < chosen.Length; i++) if (Utilities.IsValid(VRCPlayerApi.GetPlayerById(chosen[i]))) keep++;
        if (keep == chosen.Length) return;
        var a = new int[keep]; int k = 0;
        for (int i = 0; i < chosen.Length; i++) if (Utilities.IsValid(VRCPlayerApi.GetPlayerById(chosen[i]))) a[k++] = chosen[i];
        chosen = a;
        RequestSerialization();
        Changed();
    }

    void Remove(int id)
    {
        int n = 0;
        for (int i = 0; i < chosen.Length; i++) if (chosen[i] != id) n++;
        var a = new int[n]; int k = 0;
        for (int i = 0; i < chosen.Length; i++) if (chosen[i] != id) a[k++] = chosen[i];
        chosen = a;
        RequestSerialization();
        Changed();
    }

    // ---- the chosen player's timer ---------------------------------------------------------------------------------------
    // one pending _Tick at most: it stops by itself once the local player is off the list
    void Arm()
    {
        var me = Networking.LocalPlayer;
        bool now = me != null && Has(me.playerId);
        if (now && !wasChosen)
        {
            nextAt = Time.time + Random.Range(firstMinMinutes, firstMaxMinutes) * 60f;
            Debug.Log("[Haunt] you are on the footsteps list: the first run in about " + Mathf.RoundToInt((nextAt - Time.time) / 60f) + " min (if you are out in the forest then)");
        }
        if (!now && wasChosen) Debug.Log("[Haunt] you are off the footsteps list");
        wasChosen = now;
        if (now && !ticking)
        {
            ticking = true;
            SendCustomEventDelayedSeconds(nameof(_Tick), Mathf.Max(1f, nextAt - Time.time));
        }
    }

    public void _Tick()
    {
        if (!wasChosen) { ticking = false; return; }
        float wait = nextAt - Time.time;
        if (wait > 0.5f) { SendCustomEventDelayedSeconds(nameof(_Tick), wait); return; }   // chosen again since: a later time
        if (running || !Ready()) { SendCustomEventDelayedSeconds(nameof(_Tick), Mathf.Max(5f, retrySeconds)); return; }
        StartRun();
        nextAt = Time.time + Random.Range(minMinutes, maxMinutes) * 60f;
        SendCustomEventDelayedSeconds(nameof(_Tick), Mathf.Max(5f, nextAt - Time.time));
    }

    // out in the forest, alone, on their feet
    bool Ready()
    {
        var me = Networking.LocalPlayer;
        if (!Utilities.IsValid(me) || steps == null || source == null) return false;
        if (!me.IsPlayerGrounded()) return false;
        Vector3 p = me.GetPosition();

        // the terrain under the feet (not a floor, deck, bridge or the bus), on forest floor, trail or moss
        RaycastHit hit;
        if (!Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out hit, 1.05f, mask, QueryTriggerInteraction.Ignore)) return false;
        if (hit.collider != steps.terrainCollider) return false;
        int s = Surface(p.x, p.z);
        if (s != FootstepPlayer.Forest && s != FootstepPlayer.Trail && s != FootstepPlayer.Grass) return false;

        // no water near: lake and river cells of the surface map, two rings of eight
        for (int k = 0; k < 8; k++)
        {
            float a = k * 45f * Mathf.Deg2Rad;
            float dx = Mathf.Cos(a), dz = Mathf.Sin(a);
            if (Surface(p.x + dx * waterClear, p.z + dz * waterClear) == FootstepPlayer.None) return false;
            if (Surface(p.x + dx * waterClear * 0.5f, p.z + dz * waterClear * 0.5f) == FootstepPlayer.None) return false;
        }

        // not in or right by a building
        if (indoorMin != null && indoorMax != null)
            for (int i = 0; i < indoorMin.Length && i < indoorMax.Length; i++)
            {
                Vector3 lo = indoorMin[i], hi = indoorMax[i];
                if (p.x >= lo.x && p.x <= hi.x && p.y >= lo.y && p.y <= hi.y && p.z >= lo.z && p.z <= hi.z) return false;
            }

        // not sitting or lying anywhere (stations: tent beds, the cart, the tube, benches)
        if (seats != null)
        {
            float r2 = seatClear * seatClear;
            for (int i = 0; i < seats.Length; i++) if ((seats[i] - p).sqrMagnitude < r2) return false;
        }

        // alone
        int n = VRCPlayerApi.GetPlayerCount();
        if (n > players.Length) n = players.Length;
        VRCPlayerApi.GetPlayers(players);
        float c2 = clearOfPlayers * clearOfPlayers;
        for (int i = 0; i < n; i++)
        {
            var o = players[i];
            if (!Utilities.IsValid(o) || o.isLocal) continue;
            if ((o.GetPosition() - p).sqrMagnitude < c2) return false;
        }
        return true;
    }

    // ---- the walker ------------------------------------------------------------------------------------------------------
    void StartRun()
    {
        var me = Networking.LocalPlayer;
        Vector3 p = me.GetPosition();
        Vector3 f = me.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).rotation * Vector3.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 0.01f) { f = me.GetRotation() * Vector3.forward; f.y = 0f; }
        f.Normalize();
        Vector3 back = Quaternion.Euler(0f, Random.Range(-behindSpread, behindSpread), 0f) * -f;
        walkPos = p + back * Random.Range(distMin, distMax);
        anchor = p;
        Vector3 toward = p - walkPos; toward.y = 0f; toward.Normalize();
        bool pass = Random.value < passChance;
        if (pass)
        {   // across, a little inward: passes by to one side
            Vector3 side = Vector3.Cross(Vector3.up, toward);
            if (Random.value < 0.5f) side = -side;
            walkDir = (side + toward * 0.35f).normalized;
        }
        else walkDir = toward;
        stepsLeft = Random.Range(stepsMin, stepsMax + 1);
        stepIndex = 0;
        running = true;
        Debug.Log("[Haunt] footsteps: " + stepsLeft + " steps from " + Mathf.RoundToInt(Vector3.Distance(walkPos, p)) + " m behind, " + (pass ? "passing by" : "coming closer"));
        _Step();
    }

    public void _Step()
    {
        if (!running) return;
        Vector3 off = walkPos - anchor; off.y = 0f;
        if (stepsLeft <= 0 || off.magnitude < stopShort) { running = false; return; }
        // left, right: the feet a little either side of the line walked
        Vector3 side = Vector3.Cross(Vector3.up, walkDir);
        Vector3 foot = walkPos + side * (stepIndex % 2 == 0 ? 0.12f : -0.12f);
        if (!PlayAt(foot)) { running = false; return; }   // off the terrain or into water: whoever it was stops
        stepsLeft--; stepIndex++;
        walkPos += walkDir * Random.Range(strideMin, strideMax);
        if (stepsLeft <= 0) { running = false; return; }
        float wait = Random.Range(paceMin, paceMax);
        if (Random.value < pauseChance) wait += Random.Range(pauseMin, pauseMax);
        SendCustomEventDelayedSeconds(nameof(_Step), wait);
    }

    // one step on the terrain at (x, z): FootstepPlayer's take for that ground, at the player's Footsteps volume
    bool PlayAt(Vector3 foot)
    {
        Collider terrain = steps.terrainCollider;
        if (terrain == null) return false;
        Vector3 from = new Vector3(foot.x, foot.y + 15f, foot.z);
        RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, 40f, 1 << terrain.gameObject.layer, QueryTriggerInteraction.Ignore);
        bool found = false;
        Vector3 at = foot;
        float best = float.MaxValue;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider != terrain || hits[i].distance >= best) continue;
            best = hits[i].distance; at = hits[i].point; found = true;
        }
        if (!found) return false;
        int s = Surface(at.x, at.z);
        if (s == FootstepPlayer.None) return false;

        AudioClip[] set = steps.forest;
        if (s == FootstepPlayer.Trail) set = steps.trail;
        else if (s == FootstepPlayer.Gravel) set = steps.gravel;
        else if (s == FootstepPlayer.Grass) set = steps.grass;
        if (s == FootstepPlayer.Forest && steps.pinecone != null && steps.pinecone.Length > 0 && Random.value < steps.pineconeChance) set = steps.pinecone;
        if (set == null || set.Length == 0) set = steps.forest;
        if (set == null || set.Length == 0) return false;

        int k = Random.Range(0, set.Length);
        if (set.Length > 1 && k == lastClip) k = (k + 1) % set.Length;
        lastClip = k;
        float gain = campVolume != null ? campVolume.footsteps : steps.volGain;
        source.transform.position = at + Vector3.up * 0.05f;
        source.clip = set[k];
        source.pitch = 1f + Random.Range(-steps.pitchJitter, steps.pitchJitter);
        source.volume = volume * Random.Range(0.85f, 1f) * gain;
        source.Play();
        return true;
    }

    // FootstepPlayer's baked surface map (its MapAt): Forest off the map
    int Surface(float x, float z)
    {
        byte[] map = steps.surface;
        if (map == null || map.Length == 0) return FootstepPlayer.Forest;
        float c = steps.cell;
        if (c <= 0f) return FootstepPlayer.Forest;
        int a = (int)((x - steps.gridX) / c), b = (int)((z - steps.gridZ) / c);
        if (a < 0 || b < 0 || a >= steps.gridW || b >= steps.gridH) return FootstepPlayer.Forest;
        return map[b * steps.gridW + a];
    }
}
