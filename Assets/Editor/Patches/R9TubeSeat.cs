using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cor 12-04 (20:12 video 1:00): "I can sit in the tube. I can't grab the tube anymore, and plus the hitbox is still a
// square instead of an inner tube shape." The seat's Interact ("Sit in the tube") used a box over the whole tube, so
// the hand and the pointer hit the seat instead of the rim's grab capsules (a ring of 12, already tube-shaped). The
// seat's box shrinks to the hole in the middle (a trigger, so it never pushes anything): point at the hole to sit,
// grab the rim to carry. Idempotent. Does not save.
public static class R9TubeSeat
{
    public static string Apply()
    {
        var tube = GameObject.Find("Placeholders/PH_innertube"); if (tube == null) return "[R9TubeSeat] no PH_innertube";
        var grabs = tube.GetComponentsInChildren<CapsuleCollider>(true).Where(c => c.name.StartsWith("grab_")).ToList();
        if (grabs.Count == 0) return "[R9TubeSeat] no grab capsules";
        // the hole, in the world: the rim's outer half-width (the grab ring's bounds) minus the tube's thickness (one
        // capsule's height across = its bounds' y)
        var all = grabs[0].bounds; foreach (var c in grabs) all.Encapsulate(c.bounds);
        float outer = Mathf.Min(all.extents.x, all.extents.z), tubeT = grabs[0].bounds.size.y;
        float hole = Mathf.Max(0.1f, outer - tubeT);
        float ring = outer, cr = tubeT * 0.5f, thick = 0f;
        var seats = tube.GetComponentsInChildren<BoxCollider>(true).Where(b => b.GetComponentInParent<VRC.SDK3.Components.VRCStation>(true) != null || b.name.Contains("seat")).ToList();
        if (seats.Count == 0) return "[R9TubeSeat] no seat box";
        var log = "";
        foreach (var b in seats)
        {
            var before = b.bounds.size;
            // the box lives on the seat object: size it in that object's frame so it covers the hole (a square inside the circle)
            var s = b.transform.lossyScale; float side = hole * 1.4f;   // the square inside the hole (1.41 r)
            var cWorld = all.center;
            b.center = b.transform.InverseTransformPoint(cWorld);
            b.size = new Vector3(side / Mathf.Max(Mathf.Abs(s.x), 1e-4f), 0.12f / Mathf.Max(Mathf.Abs(s.y), 1e-4f), side / Mathf.Max(Mathf.Abs(s.z), 1e-4f));
            b.isTrigger = true;
            EditorUtility.SetDirty(b);
            log += $" {b.name}: {before:F2} -> {b.bounds.size:F2} trigger;";
        }
        EditorSceneManager.MarkSceneDirty(tube.scene);
        return $"[R9TubeSeat] ring r {ring:F2}, capsule r {cr:F2}, hole r {hole:F2};{log}";
    }
}
