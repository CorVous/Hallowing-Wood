using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;

// Woodcutting for the VRChat scene: pickup firewood rounds (each splits into two halves, then four quarters, wherever
// they lie: Cor 12-02 #4), sticks and Douglas-fir cones on the ground, the camp axe as a pickup, and stumps, rocks and
// big logs near camp get a box collider named ChopBlock* (no longer needed for splitting; firewood rests on them). Models are ours (tools/make_wood.py), textures Poly Haven bark + our own.
// Free-form physics: nothing snaps.
public static class CampsiteWood
{
    const string Dir = "Assets/Campsite/Wood/";
    static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();

    static Material Mat(string name, string tex, string nor)
    {
        if (mats.TryGetValue(name, out var m)) return m;
        string path = Dir + name + ".mat";
        m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(tex));
        if (nor != null)
        {
            var imp = AssetImporter.GetAtPath(nor) as TextureImporter;
            if (imp != null && imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; imp.SaveAndReimport(); }
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(nor)); m.EnableKeyword("_NORMALMAP");
        }
        m.SetFloat("_Glossiness", 0.15f); m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return mats[name] = m;
    }

    static Material[] MatsFor(string piece)
    {
        var bark = Mat("wood_bark", Dir + "wood_bark.png", Dir + "wood_bark_nor.png");   // Poly Haven pine_bark, browned (tools/wood_textures.py)
        if (piece == "pinecone") return new[] { Mat("wood_pinecone", Dir + "pinecone.png", null) };
        if (piece.StartsWith("stick")) return new[] { bark };
        return new[] { bark, Mat("wood_end", Dir + "wood_end.png", Dir + "wood_end_nor.png"), Mat("wood_split", Dir + "wood_split.png", Dir + "wood_split_nor.png") };
    }

    static GameObject fbx;
    static Transform Src(string n) => fbx.GetComponentsInChildren<Transform>(true).First(t => t.name == n);

    // a pickup: root with rigidbody + pickup + object sync, the mesh as a child (keeps the FBX's own rotation)
    static GameObject Piece(string n, Transform parent, float mass, bool sphere = false)
    {
        var src = Src(n);
        var root = new GameObject(n); root.transform.SetParent(parent, false);
        var g = new GameObject("mesh"); g.transform.SetParent(root.transform, false);
        g.transform.localRotation = src.localRotation; g.transform.localScale = src.localScale;
        var mesh = src.GetComponent<MeshFilter>().sharedMesh;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterials = MatsFor(n);
        r.shadowCastingMode = n == "pinecone" ? ShadowCastingMode.Off : ShadowCastingMode.On;
        // the collider sits on the pickup's own GameObject: VRChat only grabs a pickup by a collider on it (Cor 12-02: the
        // firewood and sticks could not be picked up while their convex mesh collider sat on the child "mesh")
        bool stick = n.StartsWith("stick");
        if (stick) StickCapsules(root, g, mesh);   // Cor 12-02 #2: the box round a bent stick and its twig was far too big
        else
        {
            var bc = root.AddComponent<BoxCollider>(); var bb = g.transform.TransformVector(mesh.bounds.size);
            bc.size = new Vector3(Mathf.Abs(bb.x), Mathf.Abs(bb.y), Mathf.Abs(bb.z)) * (sphere ? 0.8f : 0.95f);   // cones: a little smaller, so they don't roll away
            bc.center = g.transform.TransformPoint(mesh.bounds.center) - root.transform.position;
        }
        var rb = root.AddComponent<Rigidbody>(); rb.isKinematic = true; /* asleep until someone picks it up: no physics cost */ rb.mass = mass; rb.drag = 0.05f; rb.angularDrag = 0.3f; rb.interpolation = RigidbodyInterpolation.Interpolate;
        if (stick) rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;   // 1-3 cm capsules: don't fall through the ground when thrown
        var pk = root.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = n.StartsWith("log") ? "Firewood" : n == "pinecone" ? "Pine cone" : "Stick";
        // no VRCObjectSync: WoodPiece syncs its own pose only while held or settling (cheaper)
        return root;
    }

    // A stick's collider: a chain of capsules (2-5, one per ~22 cm) along its longest axis, each centred on the shaft in
    // that stretch and as thick as the shaft there, all on the pickup root (VRChat grabs a pickup by colliders on its own
    // GameObject; a CapsuleCollider can only lie along the root's x, y or z, so the chain steps along the bend). The
    // side twig is left out. Each stretch's centre is followed from the straightest stretch outwards, taking only
    // vertices near the previous centre, so the twig's vertices don't drag the shaft sideways (tools/make_wood.py
    // sticks, checked offline: centres within ~1 cm of the true shaft, radii 1-3 cm vs the old 4-22 cm wide boxes).
    static void StickCapsules(GameObject root, GameObject meshGo, Mesh mesh)
    {
        var toRoot = root.transform.worldToLocalMatrix * meshGo.transform.localToWorldMatrix;
        var vs = mesh.vertices.Select(v => toRoot.MultiplyPoint3x4(v)).ToArray();
        var b = new Bounds(vs[0], Vector3.zero); foreach (var v in vs) b.Encapsulate(v);
        var e = b.size;
        int ax = e.x >= e.y && e.x >= e.z ? 0 : (e.y >= e.z ? 1 : 2), u = (ax + 1) % 3, w = (ax + 2) % 3;
        float lo = b.min[ax], len = e[ax];
        int n = Mathf.Clamp(Mathf.RoundToInt(len / 0.22f), 2, 5);
        var bins = Enumerable.Range(0, n).Select(k => vs.Where(v => v[ax] >= lo + len * k / n - 1e-4f && v[ax] <= lo + len * (k + 1) / n + 1e-4f).ToArray()).ToArray();
        float Med(IEnumerable<float> xs) { var a = xs.OrderBy(x => x).ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
        float D(Vector3 v, Vector2 c) => new Vector2(v[u] - c.x, v[w] - c.y).magnitude;
        Vector2 MedC(Vector3[] sel) => new Vector2(Med(sel.Select(v => v[u])), Med(sel.Select(v => v[w])));
        var cs = new Vector2[n]; var rs = new float[n];
        int s0 = Enumerable.Range(0, n).Where(k => bins[k].Length > 0).OrderBy(k => { var c0 = MedC(bins[k]); return bins[k].Max(v => D(v, c0)); }).First();
        cs[s0] = MedC(bins[s0]); rs[s0] = Med(bins[s0].Select(v => D(v, cs[s0])));
        foreach (var order in new[] { Enumerable.Range(s0 + 1, n - s0 - 1), Enumerable.Range(0, s0).Reverse() })
        {
            Vector2 pc = cs[s0]; float pr = rs[s0];
            foreach (var k in order)
            {
                float win = Mathf.Max(2.5f * pr, 0.03f);
                var sel = bins[k].Where(v => D(v, pc) < win).ToArray(); if (sel.Length == 0) sel = bins[k].Length > 0 ? bins[k] : new[] { new Vector3() };
                var c = MedC(sel);
                var ds = sel.Select(v => D(v, c)).OrderBy(x => x).ToArray();
                cs[k] = c; rs[k] = ds[Mathf.Min(ds.Length - 1, (int)(ds.Length * 0.75f))];
                pc = c; pr = rs[k];
            }
        }
        for (int k = 0; k < n; k++)
        {
            float r = Mathf.Clamp(rs[k], 0.01f, 0.05f);
            float a0 = lo + len * k / n, a1 = lo + len * (k + 1) / n;
            if (k > 0) a0 -= r * 0.5f; if (k < n - 1) a1 += r * 0.5f;   // overlap the neighbours a little; the ends stop at the stick's ends
            var cc = root.AddComponent<CapsuleCollider>();
            cc.direction = ax; cc.radius = r; cc.height = Mathf.Max(a1 - a0, 2 * r);
            var ctr = Vector3.zero; ctr[ax] = (a0 + a1) * 0.5f; ctr[u] = cs[k].x; ctr[w] = cs[k].y;
            cc.center = ctr;
        }
    }

    static Vector3 Ground(float x, float z, float lift) => new Vector3(x, CampsiteBuild.GroundY(x, z) + lift, z);

    // centre of a split piece's mesh in the parent piece's local space (all pieces share the round's origin)
    static Vector3 MeshCentre(string n) { var s = Src(n); return s.localRotation * Vector3.Scale(s.localScale, s.GetComponent<MeshFilter>().sharedMesh.bounds.center); }

    static WoodPiece Wood(string n, Transform parent, float mass)
    {
        var go = Piece(n, parent, mass);
        return go.AddUdonSharpComponent<WoodPiece>();
    }

    static void Loose(GameObject g) { var w = g.AddUdonSharpComponent<WoodPiece>(); w.choppable = false; UdonSharpEditorUtility.CopyProxyToUdon(w); }

    public static void Setup()
    {
        fbx = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "firewood.fbx");
        if (fbx == null) { Debug.LogError("[Campsite] wood: no firewood.fbx"); return; }
        var root = new GameObject("Woodcutting").transform;
        var rnd = new System.Random(31);
        float R() => (float)rnd.NextDouble();
        var c = CampsiteLayout.Camp;

        // chopping blocks (a surface to rest firewood on; the axe no longer looks for them): the camp stump plus stumps, rocks and big logs within 70 m of camp. Since CampsiteBuild merges
        // the forest floor's props into 24 m cells (502f4c7) these props are no longer LOD groups of their own: each
        // keeps its GameObject (named after the prop, e.g. tree_stump_01) with its LOD0 renderers under a floor_cell_*
        // group, so find them by name (the old LOD-group search found 0 blocks, so no firewood could be split)
        bool Hard(string nm) => (nm.StartsWith("tree_stump") || nm.StartsWith("rock_moss") || nm.StartsWith("dead_tree_trunk")) && !nm.Contains("_LOD");
        int blocks = 0;
        foreach (var t in Object.FindObjectsOfType<Transform>())
        {
            var n = t.name;
            if (!Hard(n) || (t.parent != null && Hard(t.parent.name))) continue;
            var p = t.position;
            if (new Vector2(p.x - c.x, p.z - c.y).magnitude > 70) continue;
            if (t.Cast<Transform>().Any(ch => ch.name.StartsWith("ChopBlock"))) continue;   // already has one
            var lg = t.GetComponent<LODGroup>();
            var rs = (lg != null ? lg.GetLODs()[0].renderers : t.GetComponentsInChildren<Renderer>()).Where(x => x != null).ToArray();
            if (rs.Length == 0) continue;
            var b = rs[0].bounds; foreach (var x in rs) b.Encapsulate(x.bounds);
            var block = new GameObject("ChopBlock_" + n); block.transform.SetParent(t, true);
            block.transform.position = b.center; block.transform.rotation = Quaternion.identity;
            var ls = block.transform.lossyScale;   // the prop's own scale: keep the box its world size
            var bc = block.AddComponent<BoxCollider>(); bc.size = new Vector3(b.size.x / ls.x, b.size.y / ls.y, b.size.z / ls.z) * 0.92f;
            blocks++;
        }

        // the camp axe becomes the splitting axe
        var oldAxe = Object.FindObjectsOfType<LODGroup>().FirstOrDefault(l => l.name.StartsWith("wooden_axe"));
        if (oldAxe != null)
        {
            var axeGo = oldAxe.gameObject;
            var rs = oldAxe.GetLODs()[0].renderers.Where(x => x != null).ToArray();
            var mf = rs[0].GetComponent<MeshFilter>();
            // head end: of the two ends along the longest axis, the one whose vertices spread widest
            var verts = mf.sharedMesh.vertices.Select(v => rs[0].transform.TransformPoint(v)).ToArray();
            var b = rs[0].bounds; var ext = b.extents;
            int ax = ext.x >= ext.y && ext.x >= ext.z ? 0 : (ext.y >= ext.z ? 1 : 2);
            var axis = Vector3.zero; axis[ax] = 1;
            float lo = b.min[ax], hi = b.max[ax], len = hi - lo;
            var endLo = verts.Where(v => v[ax] < lo + len * 0.2f).ToArray(); var endHi = verts.Where(v => v[ax] > hi - len * 0.2f).ToArray();
            float Spread(Vector3[] vs) { var bb = new Bounds(vs[0], Vector3.zero); foreach (var v in vs) bb.Encapsulate(v); var s = bb.size; s[ax] = 0; return s.magnitude; }
            var head = Spread(endLo) > Spread(endHi) ? endLo : endHi;
            var handleLine = new Bounds(verts[0], Vector3.zero); foreach (var v in verts) handleLine.Encapsulate(v);
            var hc = head.Aggregate(Vector3.zero, (a, v) => a + v) / head.Length;
            // blade edge: the head vertex farthest from the head's centre across the handle
            var edge = head.OrderByDescending(v => { var d = v - hc; d[ax] = 0; return d.sqrMagnitude; }).First();
            var bladePt = Vector3.Lerp(hc, edge, 0.8f);

            axeGo.name = "Axe";
            foreach (var t in axeGo.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            var col = axeGo.AddComponent<BoxCollider>();
            col.center = axeGo.transform.InverseTransformPoint(b.center); col.size = axeGo.transform.InverseTransformVector(b.size);
            col.size = new Vector3(Mathf.Abs(col.size.x), Mathf.Abs(col.size.y), Mathf.Abs(col.size.z)) * 0.9f;
            var rb = axeGo.AddComponent<Rigidbody>(); rb.mass = 1.6f; rb.interpolation = RigidbodyInterpolation.Interpolate;
            var pk = axeGo.AddComponent<VRCPickup>(); pk.AutoHold = VRC.SDKBase.VRC_Pickup.AutoHoldMode.Yes; pk.InteractionText = "Axe";
            axeGo.AddComponent<VRCObjectSync>();
            var blade = new GameObject("Blade"); blade.transform.SetParent(axeGo.transform, false); blade.transform.position = bladePt;
            var bs = blade.AddComponent<SphereCollider>(); bs.isTrigger = true; bs.radius = 0.05f;
            var axe = axeGo.AddUdonSharpComponent<Axe>(); axe.blade = blade.transform;
            UdonSharpEditorUtility.CopyProxyToUdon(axe);
            var ab = blade.AddUdonSharpComponent<AxeBlade>(); ab.axe = axe; UdonSharpEditorUtility.CopyProxyToUdon(ab);
        }

        // firewood: a woodpile of 8 rounds beside the fire pit, and 8 rounds out in the forest 14-44 m from camp.
        // Cor 12-02 #2: "I don't seem to be able to find any of the logs". The pile used to lie flat in two low rows at
        // camp + (-5.2..-4.4, -5.6), under the tarp behind the fire kit with the tent parts beside it: 5 m from the pit,
        // 0.45 m high, in the tarp's shade. Now it is a 4-3-1 stack 2.4 m out from the pit's centre, ends facing the
        // fire, at the first clear bearing (north-east first: seen across the fire on the way in from the bus; away
        // from the stools, the camp bucket and the spur trail on the south side).
        var spots = new List<(Vector3 pos, Quaternion rot)>();
        {
            const float rr = 0.114f, gap = 0.24f, len = 0.41f;   // round radius, spacing, length (firewood.fbx log_round; its origin is one end, on the axis)
            // camp dressing (CampsiteGround.DressCamp) the pile must keep clear of: stools, stump, axe, bucket
            var dress = new[] { new Vector2(-2.26f, -0.82f), new Vector2(-0.62f, -2.32f), new Vector2(1.54f, -1.84f), new Vector2(-3.2f, -4.2f), new Vector2(-2.4f, -3.6f), new Vector2(1.9f, -1.6f) };
            float pileR = 2.4f, angle = 50f; bool found = false;
            foreach (var a in new[] { 50f, 70f, 30f, 90f, 110f, 10f, 130f, 150f, 170f })
            {
                var dir = new Vector2(Mathf.Cos(a * Mathf.Deg2Rad), Mathf.Sin(a * Mathf.Deg2Rad));
                var at = dir * pileR;
                if (dress.Any(d => (d - at).magnitude < 1.3f)) continue;
                float gx = c.x + at.x, gz = c.y + at.y;
                float slope = Mathf.Abs(CampsiteBuild.GroundY(gx + 0.5f, gz) - CampsiteBuild.GroundY(gx - 0.5f, gz)) + Mathf.Abs(CampsiteBuild.GroundY(gx, gz + 0.5f) - CampsiteBuild.GroundY(gx, gz - 0.5f));
                if (slope > 0.25f) continue;
                Physics.SyncTransforms();
                var centre = new Vector3(gx, CampsiteBuild.GroundY(gx, gz) + 0.35f, gz);
                var hits = Physics.OverlapBox(centre, new Vector3(0.7f, 0.25f, 0.7f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore).Where(h => !(h is TerrainCollider)).ToArray();
                if (hits.Length > 0) { Debug.Log($"[Campsite] wood: woodpile bearing {a} blocked by {string.Join(", ", hits.Select(h => h.name))}"); continue; }
                angle = a; found = true; break;
            }
            var radial = new Vector3(Mathf.Cos(angle * Mathf.Deg2Rad), 0, Mathf.Sin(angle * Mathf.Deg2Rad));   // pit -> pile
            var across = new Vector3(-radial.z, 0, radial.x);
            // a round lies along its local y (Euler(90,0,0) turns that to world +z); turn it so its far end points away from the fire
            var rot = Quaternion.LookRotation(radial) * Quaternion.Euler(90, 0, 0);
            var mid = new Vector3(c.x, 0, c.y) + radial * pileR;
            int[] rows = { 4, 3, 1 };
            for (int row = 0; row < rows.Length; row++)
                for (int k2 = 0; k2 < rows[row]; k2++)
                {
                    float off = (k2 - (rows[row] - 1) * 0.5f) * gap;
                    float lift = rr + 0.01f + row * Mathf.Sqrt(gap * gap - gap * gap * 0.25f);   // nested in the row below
                    var p = mid + across * off - radial * (len * 0.5f);                       // the round's origin end nearest the fire
                    var m2 = p + radial * (len * 0.5f);                                       // ground under the round's middle
                    p.y = CampsiteBuild.GroundY(m2.x, m2.z) + lift;
                    spots.Add((p, rot));
                }
            var marker = new GameObject("CampWoodpile").transform; marker.SetParent(root, false);
            marker.position = new Vector3(mid.x, CampsiteBuild.GroundY(mid.x, mid.z), mid.z);   // CampfireSetup finds the pile by this (its rounds start dry)
            Debug.Log($"[Campsite] wood: camp woodpile of 8 rounds at {(marker.position - new Vector3(c.x, CampsiteBuild.GroundY(c.x, c.y), c.y)):F2} from the fire pit (bearing {angle} deg, {pileR} m; world {marker.position:F2}; clear spot found: {found})");
        }
        for (int i = 0; i < 8; i++)
        {
            float a = R() * 6.283f, d = 14 + R() * 30;
            spots.Add((Ground(c.x + Mathf.Cos(a) * d, c.y + Mathf.Sin(a) * d, 0.12f), Quaternion.Euler(90, R() * 360, 0)));
        }
        var rounds = new GameObject("Firewood").transform; rounds.SetParent(root, false);
        var nHalf = (MeshCentre("log_half_b") - MeshCentre("log_half_a")).normalized;
        var nQa = (MeshCentre("log_quarter_1") - MeshCentre("log_quarter_0")).normalized;
        var nQb = (MeshCentre("log_quarter_3") - MeshCentre("log_quarter_2")).normalized;
        int k = 0;
        foreach (var (pos, rot) in spots)
        {
            var set = new GameObject("FirewoodSet_" + k++).transform; set.SetParent(rounds, false);
            var round = Wood("log_round", set, 7f);
            var ha = Wood("log_half_a", set, 3.5f); var hb = Wood("log_half_b", set, 3.5f);
            var q = Enumerable.Range(0, 4).Select(i => Wood("log_quarter_" + i, set, 1.7f)).ToArray();
            foreach (var w in new[] { round, ha, hb }.Concat(q)) w.transform.SetPositionAndRotation(pos, rot);
            void Link(WoodPiece p, WoodPiece a, WoodPiece b2, Vector3 n)
            {
                p.splitInto = new[] { a, b2 }; p.restOffset = new[] { Vector3.zero, Vector3.zero };
                p.restRotation = new[] { Quaternion.identity, Quaternion.identity }; p.splitNormal = n;
            }
            Link(round, ha, hb, nHalf); Link(ha, q[0], q[1], nQa); Link(hb, q[2], q[3], nQb);
            foreach (var w in new[] { ha, hb }.Concat(q)) { w.isLive = false; w.gameObject.SetActive(false); }
            foreach (var w in new[] { round, ha, hb }.Concat(q)) UdonSharpEditorUtility.CopyProxyToUdon(w);
        }

        // sticks and cones: on the forest floor, most near the trails around camp, the rest anywhere in the woods
        // (Cor 12-03: the decorative branches are gone, so these are the only sticks and there are plenty of them)
        var bits = new GameObject("Sticks and cones").transform; bits.SetParent(root, false);
        const int StickTarget = 160, ConeTarget = 40;
        int sticks = 0, cones = 0;
        for (int i = 0; i < 4000 && (sticks < StickTarget || cones < ConeTarget); i++)
        {
            bool nearTrail = R() < 0.65f;
            float a = R() * 6.283f, d = nearTrail ? 6 + R() * 150 : 10 + Mathf.Sqrt(R()) * 190;
            float x = c.x + Mathf.Cos(a) * d, z = c.y + Mathf.Sin(a) * d;
            if (Mathf.Abs(x) > 270 || Mathf.Abs(z) > 270) continue;
            if (nearTrail && CampsiteLayout.TrailDist(x, z) > 10) continue;
            if (CampsiteLayout.TrailDist(x, z) < 1.2f) continue;   // not on the tread itself
            if (CampsiteLayout.LakeE(x, z) < 1.1f || CampsiteLayout.River.Dist(x, z) < CampsiteLayout.RiverHalfWidth + 1) continue;
            if (CampsiteBigTree.Inside(x, z, 1f)) continue;
            bool cone = cones < ConeTarget && (sticks >= StickTarget || R() < 0.2f);
            if (cone)
            {
                var g = Piece("pinecone", bits, 0.05f, true); Loose(g);
                g.transform.SetPositionAndRotation(Ground(x, z, 0.03f), Quaternion.Euler(80 + R() * 20, R() * 360, 0)); cones++;
            }
            else if (sticks < StickTarget)
            {
                var n = new[] { "stick_a", "stick_b", "stick_c" }[rnd.Next(3)];
                var g = Piece(n, bits, n == "stick_a" ? 0.15f : n == "stick_b" ? 0.3f : 0.5f); Loose(g);
                g.transform.SetPositionAndRotation(Ground(x, z, 0.04f), Quaternion.Euler(0, R() * 360, 0)); sticks++;
            }
        }
        Debug.Log($"[Campsite] wood: {blocks} chop blocks, {spots.Count} firewood rounds, {sticks} sticks, {cones} cones, axe {(oldAxe != null)}");
    }
}
