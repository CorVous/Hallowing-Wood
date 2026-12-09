using UdonSharp;
using UnityEngine;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

// Each player's own sound levels (Cor 12-03 r31, "a board by the bus with volume sliders"). One in the scene
// (VolumeKit/CampVolume, made by R9Volume). Five rows: Master, Music, Nature, Camp, Footsteps. A row's level is
// 0..1 and the sound it lets through is Curve(level), times the Master's. r33 (Cor 12-04, 1:41: "make it so that
// everything is around 50% ... don't actually change the value, but make it so that people can make it louder or
// quieter from this default"): a row starts at 0.5, which lets the sounds through exactly as mixed (gain 1). Below the
// middle the gain is (level / 0.5) squared (half way down is about half as loud to the ear, the quiet end has room);
// above it the gain climbs straight to 2 at the top. An AudioSource can't play louder than volume 1, so a sound
// already mixed at full volume stops getting louder there; the quieter-mixed ones (most of them) can double. Local only: nothing is synced, every
// player hears their own mix. Saved in PlayerData ("camp.volume": one byte per row, the level in percent, +128 when
// muted) and put back when the player's data comes in on join (OnPlayerRestored), so it is the same next visit.
// r33: saved under "camp.volume2" (the old key held levels where 100% was the mix; read with that meaning they would
// all play twice as loud), so everyone starts at the middle once.
// How the levels reach the sounds, three ways (wired by R9Volume, nothing to do per frame):
//  - scripts that set their sources' volume themselves (AmbiencePlayer, Campfire, FireManager, CookVessel,
//    FootstepPlayer, SwimPlayer) have a float `volGain`; it is pushed into them on a change and they multiply by it
//    (their fades and loops take the new level on their next tick),
//  - every other source in the world (boomboxes, sauce bottles, the knife, dig boxes, the cabin lock) only has
//    PlayOneShot or Play called on it, never its volume set: here its volume = its scene volume x its row's gain,
//  - the rain (RED_SIM GPU Rain, paid package, by UdonBehaviour so this compiles without it): its SoundVolume =
//    its scene value x the Nature gain.
// Other scripts can also read Gain(row) or the four public gains, and watch `version` (it goes up on every change).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampVolume : UdonSharpBehaviour
{
    public const int Master = 0, Music = 1, Nature = 2, Camp = 3, Footsteps = 4, Rows = 5;
    public const string SaveKey = "camp.volume2";
    public const float Default = 0.5f;          // the middle of a slider: the sounds as mixed

    [Header("The board's rows (index = row)")]
    public CampVolumeRow[] rows;

    [Header("Scripts with a volGain field, and the row each follows")]
    public UdonBehaviour[] pushTo;
    public int[] pushRow;

    [Header("Sources nothing else sets the volume of")]
    public AudioSource[] sources;
    public int[] sourceRow;
    public float[] sourceBase;              // the volume each had in the scene

    [Header("RED_SIM rain managers: SoundVolume x Nature")]
    public UdonBehaviour[] rain;
    public float[] rainBase;

    // what the rows let through, Master included (read these, or Gain)
    [System.NonSerialized] public float music = 1f;
    [System.NonSerialized] public float nature = 1f;
    [System.NonSerialized] public float camp = 1f;
    [System.NonSerialized] public float footsteps = 1f;
    [System.NonSerialized] public int version;

    float[] level;
    bool[] muted;
    bool restored, touched, applyQueued, saveQueued;
    float saveAt;

    void Start()
    {
        Init();
        Apply();
        ShowRows();
    }

    void Init()
    {
        if (level != null) return;
        level = new float[Rows]; muted = new bool[Rows];
        for (int i = 0; i < Rows; i++) level[i] = Default;
    }

    // ---------------------------------------------------------------- the levels
    public float Level(int row) { Init(); return row >= 0 && row < Rows ? level[row] : Default; }
    public bool Muted(int row) { Init(); return row >= 0 && row < Rows && muted[row]; }

    // a row's share of its sounds, Master's included (Master's own row: just Master)
    public float Gain(int row)
    {
        Init();
        float g = Curve(Master);
        if (row > Master && row < Rows) g *= Curve(row);
        return g;
    }

    float Curve(int row)
    {
        if (muted[row]) return 0f;
        float v = level[row];
        if (v <= Default) { float q = v / Default; return q * q; }
        return 1f + (v - Default) / (1f - Default);   // 1 at the middle, 2 at the top
    }

    // a slider moved (the row's script): same value again does nothing, so setting a slider from here is harmless
    public void SetLevel(int row, float v)
    {
        Init();
        if (row < 0 || row >= Rows) return;
        v = Mathf.Clamp01(v);
        if (Mathf.Abs(v - level[row]) < 0.001f) return;
        level[row] = v;
        Changed(row);
    }

    public void ToggleMute(int row)
    {
        Init();
        if (row < 0 || row >= Rows) return;
        muted[row] = !muted[row];
        Changed(row);
    }

    void Changed(int row)
    {
        touched = true;
        if (rows != null && row < rows.Length && rows[row] != null) rows[row]._Show();
        // a drag changes the value every frame: the sounds follow a few times a second, the save a second after the last
        if (!applyQueued) { applyQueued = true; SendCustomEventDelayedSeconds(nameof(_ApplyQueued), 0.08f); }
        saveAt = Time.time + 1f;
        if (!saveQueued) { saveQueued = true; SendCustomEventDelayedSeconds(nameof(_SaveTick), 1.1f); }
    }

    public void _ApplyQueued() { applyQueued = false; Apply(); }

    // ---------------------------------------------------------------- onto the sounds
    public void Apply()
    {
        Init();
        music = Gain(Music); nature = Gain(Nature); camp = Gain(Camp); footsteps = Gain(Footsteps);
        version++;
        if (pushTo != null)
            for (int i = 0; i < pushTo.Length; i++)
            {
                if (pushTo[i] == null) continue;
                pushTo[i].SetProgramVariable("volGain", Gain(pushRow != null && i < pushRow.Length ? pushRow[i] : Camp));
            }
        if (sources != null)
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i] == null) continue;
                float b = sourceBase != null && i < sourceBase.Length ? sourceBase[i] : 1f;
                sources[i].volume = b * Gain(sourceRow != null && i < sourceRow.Length ? sourceRow[i] : Camp);
            }
        if (rain != null)
            for (int i = 0; i < rain.Length; i++)
            {
                if (rain[i] == null) continue;
                float b = rainBase != null && i < rainBase.Length ? rainBase[i] : 0.65f;
                rain[i].SetProgramVariable("SoundVolume", b * nature);
            }
    }

    void ShowRows()
    {
        if (rows == null) return;
        for (int i = 0; i < rows.Length; i++) if (rows[i] != null) rows[i]._Show();
    }

    // ---------------------------------------------------------------- saved between visits
    public void _SaveTick()
    {
        if (Time.time < saveAt) { SendCustomEventDelayedSeconds(nameof(_SaveTick), saveAt - Time.time + 0.05f); return; }
        saveQueued = false;
        if (!restored) return;   // the saved levels are not in yet: written once they are (OnPlayerRestored)
        Save();
    }

    void Save()
    {
        byte[] b = new byte[Rows];
        for (int i = 0; i < Rows; i++) b[i] = (byte)(Mathf.RoundToInt(level[i] * 100f) + (muted[i] ? 128 : 0));
        PlayerData.SetBytes(SaveKey, b);
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        Init();
        restored = true;
        // moved a slider before the saved levels came in: those moves win, and are saved now
        if (touched) { Save(); return; }
        byte[] b;
        if (!PlayerData.TryGetBytes(player, SaveKey, out b) || b == null) return;
        for (int i = 0; i < Rows && i < b.Length; i++)
        {
            int v = b[i];
            muted[i] = v >= 128;
            level[i] = Mathf.Clamp01((v & 127) / 100f);
        }
        Apply();
        ShowRows();
    }
}
