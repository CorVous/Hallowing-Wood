using System.Linq;
using UnityEngine;

// read-only: world-space boards with scroll masks, how many clipped UI pieces each, distance to the walkthrough spots
public static class ClipQuery
{
    public static string Apply()
    {
        var shots = CampsiteBuild.TourShots();
        var lines = new System.Collections.Generic.List<string>();
        foreach (var m in Object.FindObjectsOfType<UnityEngine.UI.RectMask2D>(true))
        {
            var root = m.GetComponentInParent<Canvas>(true); if (root != null) root = root.rootCanvas;
            int g = m.GetComponentsInChildren<UnityEngine.UI.MaskableGraphic>(true).Length;
            int gOn = m.GetComponentsInChildren<UnityEngine.UI.MaskableGraphic>(false).Length;
            var near = shots.Select(s => (s.name, d: Vector3.Distance(s.pos, m.transform.position))).Where(x => x.d < 25).Select(x => x.name + ":" + x.d.ToString("F0"));
            string path = m.transform.name; for (var t = m.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
            lines.Add($"{g} pieces ({gOn} on) | {path} | canvas {(root ? root.name : "-")} near {string.Join(",", near)}");
        }
        return string.Join("\n", lines.OrderByDescending(l => int.Parse(l.Split(' ')[0])));
    }
}
