using System.Collections.Generic;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

// Round 34 #2 (Cor's VR test 12-04: "Make the iron boxes pick-up-able with the contents inside them").
// Every dig box (a DigBox lid whose parent is a "MetalBox": the LoreKit/DigSites boxes and CassettesKit/GreenLightBox)
// becomes a pickup once its site is dug out (GreenLightBox: at once, it has nothing to dig), carrying what lies in it.
// Edits the open scene in place (Assets/Campsite/TestForestVRC.unity), does not save. Idempotent: components are
// got-or-added and every field is set again each run. Needs DigBoxCarry.cs (new U#, program asset
// Assets/Lore/Scripts/DigBoxCarry.asset) and the r34 DigBox.cs (its `carry` field) compiled first.
// On each MetalBox:
//   - static flags cleared on the box and everything under it (it moves now)
//   - Rigidbody (kinematic, no gravity: the box never runs physics; DigBoxCarry sets it down on drop), VRCPickup
//     ("Metal box", not pickupable in the scene: DigBox.SetReady -> DigBoxCarry.SetReady turns it on once dug out),
//     VRCObjectSync (no collision ownership transfer), HeldGhost (its five wall/floor colliders ghost while held; on
//     the PickupGroundWatch list)
//   - the walls/floor ("solid", R7Dig) on the Pickup layer (13), so a box on the ground does not block players
//   - the lid's hinge gets its own kinematic Rigidbody: its collider then belongs to the lid, not to the pickup, so
//     Use on the lid still opens the box (DigBox.Interact) instead of grabbing it
//   - DigBoxCarry: the box's inside (from the body mesh), the items in it (every top pickup under Contents, with its
//     parent and every networked object inside it), the ground mask (the ground watch's, never the Pickup layer; the
//     layer under GreenLightBox is added when it is something else)
//   - DigBox.carry set
//   - the site's LODGroup (R7Dig culls mound, patch and box together at the site) loses the box's renderers; the box
//     gets its own LODGroup (same 1.2 % screen size), so it culls where it is, not where it was dug up
// The DigSite, its scoops, the lid sync, the tapes (CassetteTape, DigLoot), the boomboxes and CabinLock are untouched.
public static class R9BoxCarry
{
    const int PickupLayer = 13;
    const float CullAt = 0.012f;
    // boxes left fixed (full paths of the MetalBox), e.g. "CassettesKit/GreenLightBox/MetalBox" to keep the pier's box
    // where it is; empty: every box is a pickup (Cor: "make the iron boxes pick-up-able")
    static readonly string[] Skip = { };

    [MenuItem("Campsite/Patches/R9BoxCarry (r34: dug-out metal boxes are pickups, contents ride)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply()
    {
        var log = new List<string>();
        var watch = GameObject.Find(CampsiteInteract.WatchName)?.GetComponent<HeldGhost>();
        if (watch == null) log.Add("WARNING no PickupGroundWatch: the boxes are not on the ground watch");
        else R9Place.Pull(watch);
        int baseMask = watch != null ? (int)watch.groundMask : (1 | (1 << 11) | (1 << 17) | (1 << 23));
        baseMask &= ~(1 << PickupLayer);

        var lids = Object.FindObjectsOfType<DigBox>(true).Where(d => d.transform.parent != null && d.transform.parent.name == "MetalBox")
            .OrderBy(d => R9Place.PathOf(d.transform)).ToList();
        if (lids.Count == 0) return "[R9BoxCarry] no DigBox under a MetalBox in the open scene: nothing done";
        var ghosts = new List<HeldGhost>();
        int done = 0, items = 0;
        foreach (var db in lids)
        {
            var box = db.transform.parent; string path = R9Place.PathOf(box);
            if (Skip.Contains(path)) { log.Add(path + ": in Skip, left fixed"); continue; }
            try
            {
                R9Place.Pull(db);
                var site = db.site;
                if (site == null) { log.Add(path + ": WARNING its DigBox has no site: skipped"); continue; }
                R9Place.Pull(site);
                var contents = site.contents != null ? site.contents.transform : box.Find("Contents");
                if (contents == null) { log.Add(path + ": WARNING no Contents: skipped"); continue; }
                if (contents.parent != box) log.Add(path + ": note, Contents is not the box's child (" + R9Place.PathOf(contents) + "): it does not ride while shut");
                var solidT = box.Find("solid");

                // ---- it moves now ----
                foreach (var t in box.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                if (solidT != null) foreach (var t in solidT.GetComponentsInChildren<Transform>(true)) { t.gameObject.layer = PickupLayer; EditorUtility.SetDirty(t.gameObject); }

                // ---- pickup ----
                var rb = box.GetComponent<Rigidbody>(); if (rb == null) rb = box.gameObject.AddComponent<Rigidbody>();
                rb.isKinematic = true; rb.useGravity = false; rb.mass = 2.5f; rb.drag = 0.5f; rb.angularDrag = 0.5f;
                rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                EditorUtility.SetDirty(rb);
                var pk = box.GetComponent<VRCPickup>(); if (pk == null) pk = box.gameObject.AddComponent<VRCPickup>();
                pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = "Metal box"; pk.UseText = "";
                pk.proximity = 2f; pk.pickupable = false; pk.orientation = VRC.SDKBase.VRC_Pickup.PickupOrientation.Any;
                pk.allowManipulationWhenEquipped = false; pk.DisallowTheft = false;
                EditorUtility.SetDirty(pk);
                var os = box.GetComponent<VRCObjectSync>(); if (os == null) os = box.gameObject.AddComponent<VRCObjectSync>();
                os.AllowCollisionOwnershipTransfer = false; EditorUtility.SetDirty(os);

                // ---- the lid keeps its Use ----
                var lrb = db.GetComponent<Rigidbody>(); if (lrb == null) lrb = db.gameObject.AddComponent<Rigidbody>();
                lrb.isKinematic = true; lrb.useGravity = false; lrb.interpolation = RigidbodyInterpolation.None; EditorUtility.SetDirty(lrb);

                // ---- ghost while held, on the ground watch ----
                var solids = solidT != null ? solidT.GetComponents<Collider>().Where(c => !c.isTrigger).ToArray() : new Collider[0];
                if (solids.Length == 0) log.Add(path + ": WARNING no solid colliders: nothing to grab it by");
                var hg = box.GetComponent<HeldGhost>(); if (hg == null) hg = box.gameObject.AddUdonSharpComponent<HeldGhost>();
                R9Place.Pull(hg);
                hg.solid = solids;
                if (watch != null) { hg.terrain = watch.terrain; hg.terrainMask = watch.terrainMask; hg.groundMask = watch.groundMask; }
                R9Place.Push(hg); ghosts.Add(hg);

                // ---- what lies in it ----
                var tops = contents.GetComponentsInChildren<VRCPickup>(true).Select(p => p.transform)
                    .Where(t => { for (var x = t.parent; x != null && x != contents; x = x.parent) if (x.GetComponent<VRCPickup>() != null) return false; return true; })
                    .OrderBy(t => R9Place.PathOf(t)).ToList();
                var owned = new List<GameObject>(); var ownedItem = new List<int>();
                for (int i = 0; i < tops.Count; i++)
                    foreach (var t in tops[i].GetComponentsInChildren<Transform>(true))
                        if (t == tops[i] || t.GetComponent<VRCObjectSync>() != null || t.GetComponent<VRC.Udon.UdonBehaviour>() != null)
                        { owned.Add(t.gameObject); ownedItem.Add(i); }

                // the inside: the body mesh's bounds in the box's space, less the walls; up to 7 cm over the rim
                Vector3 lo = new Vector3(-0.152f, -0.01f, -0.082f), hi = new Vector3(0.152f, 0.19f, 0.082f);
                var body = box.Find("body")?.GetComponent<MeshFilter>();
                if (body != null && body.sharedMesh != null)
                {
                    var b = body.sharedMesh.bounds; var bl = Vector3.one * 1e9f; var bh = -bl;
                    for (int c = 0; c < 8; c++)
                    {
                        var p = box.InverseTransformPoint(body.transform.TransformPoint(new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z)));
                        bl = Vector3.Min(bl, p); bh = Vector3.Max(bh, p);
                    }
                    lo = new Vector3(bl.x + 0.006f, bl.y - 0.01f, bl.z + 0.006f); hi = new Vector3(bh.x - 0.006f, bh.y + 0.07f, bh.z - 0.006f);
                }
                else log.Add(path + ": note, no body mesh: default inside used");

                // the ground mask: the ground watch's; the pier's own layer under GreenLightBox when it is another
                int mask = baseMask; string under = "";
                Physics.SyncTransforms();
                var hits = Physics.RaycastAll(box.position + Vector3.up * 0.3f, Vector3.down, 3f, ~(1 << PickupLayer), QueryTriggerInteraction.Ignore)
                    .Where(h => !h.collider.transform.IsChildOf(box)).OrderBy(h => h.distance).ToList();
                if (hits.Count > 0)
                {
                    var h = hits[0]; int L = h.collider.gameObject.layer;
                    if ((mask & (1 << L)) == 0) { mask |= 1 << L; under = $", ground under it {h.collider.name} on layer {L} (added to its mask)"; }
                    else under = $", ground under it {h.collider.name} {box.position.y - h.point.y:F3} m down";
                }
                else under = ", WARNING nothing solid under it within 2.7 m (set down, it drops to whatever is below that)";

                var carry = box.GetComponent<DigBoxCarry>(); if (carry == null) carry = box.gameObject.AddUdonSharpComponent<DigBoxCarry>();
                R9Place.Pull(carry);
                carry.contents = contents; carry.site = site.transform;
                carry.items = tops.ToArray(); carry.homes = tops.Select(t => t.parent).ToArray();
                carry.owned = owned.ToArray(); carry.ownedItem = ownedItem.ToArray();
                carry.inMin = lo; carry.inMax = hi;
                carry.groundMask = mask; carry.checkEvery = 0.2f;
                R9Place.Push(carry);
                db.carry = carry; R9Place.Push(db);
                items += tops.Count;

                // ---- culling: the box culls where it is ----
                string lod = "";
                var slg = site.GetComponent<LODGroup>();
                if (slg != null)
                {
                    var L0 = slg.GetLODs();
                    bool changed = false;
                    for (int k = 0; k < L0.Length; k++)
                    {
                        var keep = (L0[k].renderers ?? new Renderer[0]).Where(r => r != null && !r.transform.IsChildOf(box) && !r.transform.IsChildOf(contents)).ToArray();
                        if (keep.Length != (L0[k].renderers?.Length ?? 0)) { L0[k].renderers = keep; changed = true; }
                    }
                    if (changed) { slg.SetLODs(L0); slg.RecalculateBounds(); EditorUtility.SetDirty(slg); }
                    var mine = box.GetComponentsInChildren<Renderer>(true).Where(r => !r.transform.IsChildOf(contents) && !(r is ParticleSystemRenderer)).ToArray();
                    var blg = box.GetComponent<LODGroup>(); if (blg == null) blg = box.gameObject.AddComponent<LODGroup>();
                    blg.SetLODs(new[] { new LOD(CullAt, mine) }); blg.fadeMode = LODFadeMode.None; blg.RecalculateBounds(); EditorUtility.SetDirty(blg);
                    lod = $", LOD: {mine.Length} renderers moved from the site's LODGroup to the box's" + (changed ? "" : " (already moved)");
                }
                log.Add($"{path}: pickup, {tops.Count} item(s) ride ({string.Join(", ", tops.Select(t => t.name))}), {owned.Count} networked object(s), inside {lo:F3}..{hi:F3}{under}{lod}");
                done++;
            }
            catch (System.Exception e) { log.Add(path + ": FAILED " + e.Message); Debug.LogException(e); }
        }

        if (watch != null)
        {
            var list = (watch.all ?? new HeldGhost[0]).Where(h => h != null).ToList(); int before = list.Count;
            foreach (var h in ghosts) if (h != watch && !list.Contains(h)) list.Add(h);
            if (list.Count != before) { watch.all = list.ToArray(); R9Place.Push(watch); }
            log.Add($"PickupGroundWatch.all {before} -> {list.Count}");
        }
        log.Add($"{done} of {lids.Count} boxes are pickups, {items} items in them; totals VRCPickup {Object.FindObjectsOfType<VRCPickup>(true).Length}, VRCObjectSync {Object.FindObjectsOfType<VRCObjectSync>(true).Length}");
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        var s = "[R9BoxCarry] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }
}
