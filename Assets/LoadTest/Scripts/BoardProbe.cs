using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

// Test only (never in the upload scene): walks the local player through the UI boards and logs "[BoardProbe] shot <name>"
// at each step, so a window recording can be matched to what was done: stand at a board, scroll its list, press its
// buttons (by the same SendCustomEvent its Button would send). Steps are filled in by the editor that adds it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class BoardProbe : UdonSharpBehaviour
{
    public Transform[] boards;
    public float[] dist;
    public string[] names;
    public int[] board;          // index into boards
    public int[] action;         // 0 look, 1 scroll, 2 event
    public float[] scroll;
    public ScrollRect scrollRect;
    public VRC.Udon.UdonBehaviour[] target;
    public string[] ev;
    public VRC.Udon.UdonBehaviour counselor;
    public float startDelay = 20f, hold = 6f;
    int step = -1, at = -1;

    void Start() { SendCustomEventDelayedSeconds(nameof(_Begin), startDelay); }

    public void _Begin()
    {
        if (counselor != null) counselor.SendCustomEvent("_Claim");
        Debug.Log("[BoardProbe] begin t=" + Time.time.ToString("F1"));
        SendCustomEventDelayedSeconds(nameof(_Step), 2f);
    }

    public void _Step()
    {
        step++;
        if (step >= names.Length) { Debug.Log("[BoardProbe] done t=" + Time.time.ToString("F1")); return; }
        int b = board[step];
        if (b != at)
        {
            at = b;
            Transform t = boards[b];
            Vector3 f = t.forward; f.y = 0; f.Normalize();
            Vector3 p = t.position - f * dist[b];
            RaycastHit hit;
            if (Physics.Raycast(p + Vector3.up * 1f, Vector3.down, out hit, 6f, ~0, QueryTriggerInteraction.Ignore)) p = hit.point;
            else p.y -= 1.5f;
            Networking.LocalPlayer.TeleportTo(p, Quaternion.LookRotation(f));
        }
        if (action[step] == 1 && scrollRect != null) scrollRect.verticalNormalizedPosition = scroll[step];
        if (action[step] == 2 && target[step] != null) target[step].SendCustomEvent(ev[step]);
        if (action[step] == 3) { Canvas c = boards[b].GetComponent<Canvas>(); c.enabled = false; SendCustomEventDelayedFrames(nameof(_CanvasOn), 2); }
        if (action[step] == 4) { Graphic g = boards[b].Find("bg").GetComponent<Graphic>(); Color k = g.color; k.a = 0.15f; g.color = k; }
        Debug.Log("[BoardProbe] shot " + names[step] + " t=" + Time.time.ToString("F1"));
        SendCustomEventDelayedSeconds(nameof(_Dump), 1.5f);
        SendCustomEventDelayedSeconds(nameof(_Step), hold);
    }

    public void _CanvasOn() { boards[at].GetComponent<Canvas>().enabled = true; }

    // what each sampled Graphic is drawn with, as the client sees it
    public Graphic[] watch;
    public void _Dump()
    {
        if (watch == null) return;
        for (int i = 0; i < watch.Length; i++)
        {
            Graphic g = watch[i];
            if (g == null) continue;
            CanvasRenderer cr = g.canvasRenderer;
            Material m = g.material, mr = g.materialForRendering;
            Material cm = cr.materialCount > 0 ? cr.GetMaterial(0) : null;
            Debug.Log("[BoardProbe] g " + names[step] + " " + g.transform.parent.name + "/" + g.name + " act=" + g.gameObject.activeInHierarchy
                + " cull=" + cr.cull + " depth=" + cr.absoluteDepth + " a=" + cr.GetAlpha()
                + " mat=" + (m != null ? m.name + ":" + m.renderQueue : "null") + " mfr=" + (mr != null ? mr.name + ":" + mr.renderQueue : "null")
                + " crMat=" + (cm != null ? cm.name + ":" + cm.renderQueue + " sh=" + cm.shader.name : "none") + " n=" + cr.materialCount);
        }
    }
}
