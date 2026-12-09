using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

// One row of the volume board by the bus (R9Volume): its slider, its percent and its mute button. Sits on the row's own
// GameObject; the slider's On Value Changed and the mute button's On Click call _Changed / _Mute here (SendCustomEvent).
// CampVolume keeps the levels and calls _Show to draw the row (on a change, on join, once the saved levels are in).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class CampVolumeRow : UdonSharpBehaviour
{
    public CampVolume vol;
    public int row;                      // CampVolume.Master .. Footsteps
    public Slider slider;
    public Text percent;
    public Image muteBg;                 // the mute button's pill
    public Text muteText;
    public Image fill;                   // the slider's filled part: dimmed while muted
    public Color onColor = new Color(0.184f, 0.486f, 0.965f);     // CampUI.Go
    public Color offColor = new Color(0.227f, 0.267f, 0.306f);    // CampUI.PillOff
    public Color mutedPill = new Color(0.949f, 0.706f, 0.353f);   // CampUI.Accent
    public Color openPill = new Color(0.227f, 0.267f, 0.306f);
    public Color mutedInk = new Color(0.071f, 0.086f, 0.102f);    // CampUI.Bg
    public Color openInk = new Color(0.945f, 0.957f, 0.969f);     // CampUI.Ink

    bool showing;                        // _Show is setting the slider: not the player's move

    public void _Changed()
    {
        if (showing || vol == null || slider == null) return;
        vol.SetLevel(row, slider.value);
    }

    public void _Mute()
    {
        if (vol != null) vol.ToggleMute(row);
    }

    public void _Show()
    {
        if (vol == null) return;
        float v = vol.Level(row);
        bool m = vol.Muted(row);
        if (slider != null && Mathf.Abs(slider.value - v) > 0.001f) { showing = true; slider.value = v; showing = false; }
        if (percent != null) percent.text = m ? "Muted" : Mathf.RoundToInt(v * 100f) + "%";
        if (muteBg != null) muteBg.color = m ? mutedPill : openPill;
        if (muteText != null) { muteText.text = m ? "Unmute" : "Mute"; muteText.color = m ? mutedInk : openInk; }
        if (fill != null) fill.color = m ? offColor : onColor;
    }
}
