using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Round 22 huts (Cor 12-03, from inside a cabin): "cabins aren't rendering walls from the inside, and erm, perhaps put the
// items on the shelves, and maybe tuck some away in the corners and under the bed", "put some of the random supplies on the
// tables in the cabins". Applied IN PLACE to the open scene (Assets/Campsite/TestForestVRC.unity); does not save it.
//   Walls      every enterable building of BuildingsKit (the four huts, the ranger cabin, the maintenance shed, the woodshed,
//              the outhouse): each building mesh (from its model FBX, R6Shack's cut body, R9CabinLogs' re-mapped logs, or
//              already ours) is split into connected pieces (vertices welded by position); the pieces that are open sheets
//              (boundary edges), or closed shells round the room that face away from it, get inward copies of their
//              triangles (flipped winding, flipped normals, tangent w flipped) in the SAME submesh, so every material keeps
//              its slot (the pier cabin's log ends stay cabin_log_end). Closed solids are left single-sided. The result is
//              Assets/Campsite/Generated/r9_<building>_<mesh>_2s.asset, swapped into the MeshFilter (colliders keep their
//              meshes). Meshes already named *_2s are skipped; transparent submeshes are not doubled.
//   Colliders  the R6Shack furniture (bed, table, chair, bookshelf, stove) loses its one box round the whole piece for a
//              MeshCollider of its own mesh (static, so concave is fine: the shelves, the space under the bed and the table
//              top are real); each split log of the log stacks gets a convex MeshCollider instead of the stack's box.
//   Stock      R9Condiments' supplies under <hut>/R15Stock (sardine tins with their fish, bottles, cup noodles, potatoes
//              with their pieces, the matchbox with its matches; each kept with its hidden parts) are put again: supplies
//              (not the condiments) on the table top, a couple under the bed, the condiment bottles on the bookshelf's
//              shelves and in the room's corners, the rest wherever is left of those. Every spot is found by rays against
//              the real colliders, the item seated on it by its MeshRenderer bounds (never particles), its box clear of
//              every collider and colliderless small prop, all four corners standing on the same surface, a random turn
//              (System.Random seeded per hut: the same every run). Lore (buckets, lanterns, tapes, LoreKit) never moves.
//              A placement log is written to the path Apply takes.
public static class R9Huts
{
    const string Gen = "Assets/Campsite/Generated/", FurnDir = "Assets/Buildings/Furniture/";
    const string DefaultLog = "D:/VRChat Worlds/Campsite/mech/r22huts/huts_placement.txt";
    const int PickupLayer = 13;
    static readonly string[] Buildings = { "PierCabin", "OldHut", "TrailCaretaker_1", "TrailMossHut_1", "RangerCabin", "MaintenanceShed", "Woodshed", "Outhouse" };
    static bool forceAll;   // OldHut: its walls are thin closed boxes seen from inside only through gaps; double them all (Cor saw the back wall missing)
    static readonly string[] Huts = { "PierCabin", "OldHut", "TrailCaretaker_1", "TrailMossHut_1" };
    static readonly string[] Pieces = { "bed", "table", "chair", "bookshelf", "stove" };
    static List<string> log, plog;

    [MenuItem("Campsite/Patches/R9Huts (cabin walls from inside, furniture colliders, hut supplies on shelves)")]
    static void Menu() { Debug.Log(Apply()); }

    public static string Apply(string logPath = DefaultLog)
    {
        log = new List<string>(); plog = new List<string> { "hut\titem\tsurface\tposition\tyaw" };
        var kit = Root("BuildingsKit");
        if (kit == null) return "[R9Huts] no BuildingsKit in the open scene: nothing done";
        Step("walls", () => Walls(kit));
        Step("colliders", () => Colliders(kit));
        Physics.SyncTransforms();
        foreach (var h in Huts)
        {
            var hut = kit.Find(h);
            if (hut == null) { log.Add(h + ": not in the scene"); continue; }
            Step("stock " + h, () => Stock(hut));
        }
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(kit.gameObject.scene);
        if (!string.IsNullOrEmpty(logPath))
        {
            logPath = logPath.Replace('\\', '/');
            try
            {
                var dir = System.IO.Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllLines(logPath, plog);
                log.Add("placement log: " + logPath + " (" + (plog.Count - 1) + " rows)");
            }
            catch (System.Exception e) { log.Add("WARNING placement log not written: " + e.Message); }
        }
        string s = "[R9Huts] " + string.Join("\n  ", log);
        Debug.Log(s);
        return s;
    }

    static void Step(string what, System.Action a)
    {
        try { a(); }
        catch (System.Exception e) { log.Add(what + ": FAILED " + e.Message); Debug.LogException(e); }
    }

    static Transform Root(string name)
    {
        var g = GameObject.Find(name);
        if (g != null && g.transform.parent == null) return g.transform;
        var scene = EditorSceneManager.GetActiveScene();
        return scene.GetRootGameObjects().Where(r => r.name == name).Select(r => r.transform).FirstOrDefault();
    }

    static bool Under(Transform t, Transform top, params string[] names)
    {
        for (var p = t; p != null && p != top; p = p.parent) if (names.Contains(p.name)) return true;
        return false;
    }
    static bool InStock(Transform t) { for (var p = t; p != null; p = p.parent) if (p.name == "R15Stock") return true; return false; }
    static Transform FurnPiece(Transform t)
    {
        for (var p = t; p != null; p = p.parent) if (p.parent != null && p.parent.name == "R6Furnishings") return p;
        return null;
    }
    static string San(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray());
    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
    static int Seed(string s) { unchecked { uint h = 2166136261; foreach (char c in s) { h ^= c; h *= 16777619; } return (int)(h & 0x7fffffff); } }

    // ============================================================================================================ walls
    // a building mesh (not furniture, lore or our pickups): the model FBX, R6Shack's cut wall body, R9CabinLogs' logs, ours
    static bool BuildingMesh(Mesh m)
    {
        string p = AssetDatabase.GetAssetPath(m);
        if (string.IsNullOrEmpty(p)) return false;
        if (p.StartsWith("Assets/Buildings/Models/") && p.EndsWith(".fbx")) return true;
        if (p.StartsWith("Assets/Buildings/Generated/r6_") && p.EndsWith("_body.asset")) return true;
        if (p == "Assets/Campsite/Generated/r9_piercabin_meshes.asset") return true;
        return false;
    }

    // a point in the room: the middle of the furniture, a metre over the floor (or the building's middle, low)
    static Vector3 Inside(Transform g)
    {
        var furn = g.Find("R6Furnishings");
        var rs = furn != null ? furn.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToList() : new List<Renderer>();
        if (rs.Count > 0)
        {
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            return new Vector3(b.center.x, b.min.y + 1.0f, b.center.z);
        }
        var all = g.GetComponentsInChildren<MeshRenderer>(true).ToList();
        if (all.Count == 0) return g.position;
        var bb = all[0].bounds; foreach (var r in all) bb.Encapsulate(r.bounds);
        return new Vector3(bb.center.x, bb.min.y + Mathf.Min(1f, bb.size.y * 0.3f), bb.center.z);
    }

    static void Walls(Transform kit)
    {
        var made = new Dictionary<Mesh, Mesh>();          // source -> its _2s (or null: nothing open)
        var usedPaths = new HashSet<string>();
        int totalAdded = 0;
        foreach (var name in Buildings)
        {
            var g = kit.Find(name);
            if (g == null) { log.Add("walls " + name + ": not in the scene"); continue; }
            var inside = Inside(g);
            forceAll = name == "OldHut";
            int swapped = 0, already = 0, closed = 0; long before = 0, added = 0;
            foreach (var mr in g.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (Under(mr.transform, g, "R6Furnishings", "R15Stock", "R6Deck", "R6Step")) continue;
                var mf = mr.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                var src = mf.sharedMesh;
                if (src.name.EndsWith("_2s")) { already++; continue; }
                if (!BuildingMesh(src)) continue;
                if (!made.TryGetValue(src, out var dst))
                {
                    var local = mr.transform.InverseTransformPoint(inside);
                    var mats = mr.sharedMaterials;
                    string path = Gen + "r9_" + San(name) + "_" + San(src.name) + "_2s.asset";
                    for (int k = 2; usedPaths.Contains(path); k++) path = Gen + "r9_" + San(name) + "_" + San(src.name) + "_" + k + "_2s.asset";
                    dst = Double(src, mats, local, path, out int addTris);
                    if (dst != null) { usedPaths.Add(path); added += addTris; }
                    made[src] = dst;
                }
                if (dst == null) { closed++; continue; }
                before += Tris(src);
                Undo.RecordObject(mf, "R9Huts");
                mf.sharedMesh = dst;
                EditorUtility.SetDirty(mf);
                swapped++;
            }
            totalAdded += (int)added;
            log.Add($"walls {name}: {swapped} renderers made two-sided where open (+{added} tris on {before} in the swapped meshes), {closed} closed meshes left, {already} already _2s");
        }
        log.Add($"walls: +{totalAdded} triangles in all");
    }

    static long Tris(Mesh m) { long n = 0; for (int s = 0; s < m.subMeshCount; s++) n += m.GetIndexCount(s) / 3; return n; }

    class UF
    {
        readonly int[] p;
        public UF(int n) { p = new int[n]; for (int i = 0; i < n; i++) p[i] = i; }
        public int Find(int a) { while (p[a] != a) { p[a] = p[p[a]]; a = p[a]; } return a; }
        public void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) p[a] = b; }
    }

    // the inward copy of every open (or room-wrapping, away-facing) piece of src; null when nothing needs it
    static Mesh Double(Mesh src, Material[] mats, Vector3 insideLocal, string path, out int addTris)
    {
        addTris = 0;
        if (src.bindposes != null && src.bindposes.Length > 0) return null;
        var v = src.vertices; int nv = v.Length;
        if (nv == 0) { log.Add("WARNING could not read " + src.name); return null; }
        float tol = Mathf.Max(src.bounds.size.magnitude * 1e-5f, 1e-6f);
        var weld = new int[nv]; var at = new Dictionary<(long, long, long), int>();
        for (int i = 0; i < nv; i++)
        {
            var key = ((long)Mathf.Round(v[i].x / tol), (long)Mathf.Round(v[i].y / tol), (long)Mathf.Round(v[i].z / tol));
            if (at.TryGetValue(key, out int w)) weld[i] = w; else { at[key] = i; weld[i] = i; }
        }
        int subs = src.subMeshCount;
        var tri = new int[subs][]; int total = 0;
        for (int s = 0; s < subs; s++) { tri[s] = src.GetTriangles(s); total += tri[s].Length / 3; }
        if (total == 0) return null;
        // triangles in one global numbering; pieces joined over shared (welded) edges
        var uf = new UF(total);
        var first = new Dictionary<long, int>(); var count = new Dictionary<long, int>();
        int t0 = 0;
        for (int s = 0; s < subs; s++)
            for (int i = 0; i < tri[s].Length; i += 3, t0++)
                for (int e = 0; e < 3; e++)
                {
                    int a = weld[tri[s][i + e]], b = weld[tri[s][i + (e + 1) % 3]];
                    if (a == b) continue;
                    long key = a < b ? (long)a * nv + b : (long)b * nv + a;
                    if (first.TryGetValue(key, out int f)) { uf.Union(t0, f); count[key]++; }
                    else { first[key] = t0; count[key] = 1; }
                }
        var edges = new Dictionary<int, int>(); var open = new Dictionary<int, int>();
        foreach (var kv in first)
        {
            int c = uf.Find(kv.Value);
            edges[c] = (edges.TryGetValue(c, out int n) ? n : 0) + 1;
            if (count[kv.Key] == 1) open[c] = (open.TryGetValue(c, out int o) ? o : 0) + 1;
        }
        // per piece: bounds, and how much of its area faces the room point
        var bmin = new Dictionary<int, Vector3>(); var bmax = new Dictionary<int, Vector3>();
        var faceIn = new Dictionary<int, float>(); var area = new Dictionary<int, float>();
        t0 = 0;
        for (int s = 0; s < subs; s++)
            for (int i = 0; i < tri[s].Length; i += 3, t0++)
            {
                int c = uf.Find(t0);
                Vector3 a = v[tri[s][i]], b = v[tri[s][i + 1]], d = v[tri[s][i + 2]];
                var mn = Vector3.Min(a, Vector3.Min(b, d)); var mx = Vector3.Max(a, Vector3.Max(b, d));
                bmin[c] = bmin.TryGetValue(c, out var m0) ? Vector3.Min(m0, mn) : mn;
                bmax[c] = bmax.TryGetValue(c, out var m1) ? Vector3.Max(m1, mx) : mx;
                var fn = Vector3.Cross(b - a, d - a); float ar = fn.magnitude * 0.5f;
                area[c] = (area.TryGetValue(c, out var a0) ? a0 : 0f) + ar;
                if (Vector3.Dot(fn, insideLocal - (a + b + d) / 3f) > 0f) faceIn[c] = (faceIn.TryGetValue(c, out var f0) ? f0 : 0f) + ar;
            }
        var dbl = new HashSet<int>();
        foreach (var c in edges.Keys)
        {
            int b = open.TryGetValue(c, out int o) ? o : 0;
            bool isOpen = b >= 3 && b / (float)edges[c] >= 0.005f;
            bool shell = false;
            if (!isOpen)
            {
                var mn = bmin[c]; var mx = bmax[c];
                bool round = insideLocal.x > mn.x && insideLocal.x < mx.x && insideLocal.y > mn.y && insideLocal.y < mx.y && insideLocal.z > mn.z && insideLocal.z < mx.z;
                // a closed shell wrapped round the room whose faces look outward (the room sees only its backs)
                shell = round && area[c] > 0f && (faceIn.TryGetValue(c, out var fi) ? fi : 0f) / area[c] < 0.2f;
            }
            if (isOpen || shell || forceAll) dbl.Add(c);
        }
        // triangles in single-sided-transparent submeshes are left alone (sorting); count what doubles
        var skipSub = new bool[subs];
        for (int s = 0; s < subs; s++) { var m = mats != null && s < mats.Length ? mats[s] : null; skipSub[s] = m != null && m.renderQueue >= 2500; }
        t0 = 0; int nAdd = 0;
        for (int s = 0; s < subs; s++)
            for (int i = 0; i < tri[s].Length; i += 3, t0++)
                if (!skipSub[s] && dbl.Contains(uf.Find(t0))) nAdd++;
        if (nAdd == 0) return null;

        // the new mesh: all the old vertices, then a flipped copy of each vertex a doubled triangle uses
        var nrm = src.normals; bool hasN = nrm.Length == nv;
        var tan = src.tangents; bool hasT = tan.Length == nv;
        var col = src.colors; bool hasC = col.Length == nv;
        var uvs = new List<Vector4>[8]; var dims = new int[8];
        for (int ch = 0; ch < 8; ch++)
        {
            var attr = UnityEngine.Rendering.VertexAttribute.TexCoord0 + ch;
            if (!src.HasVertexAttribute(attr)) continue;
            var l = new List<Vector4>(); src.GetUVs(ch, l);
            if (l.Count == nv) { uvs[ch] = l; dims[ch] = src.GetVertexAttributeDimension(attr); }
        }
        var V = new List<Vector3>(v); var N = hasN ? new List<Vector3>(nrm) : null; var T = hasT ? new List<Vector4>(tan) : null;
        var C = hasC ? new List<Color>(col) : null;
        var dup = new int[nv]; for (int i = 0; i < nv; i++) dup[i] = -1;
        int Dup(int i)
        {
            if (dup[i] >= 0) return dup[i];
            dup[i] = V.Count; V.Add(v[i]);
            if (hasN) N.Add(-nrm[i]);
            if (hasT) T.Add(new Vector4(tan[i].x, tan[i].y, tan[i].z, -tan[i].w));
            if (hasC) C.Add(col[i]);
            for (int ch = 0; ch < 8; ch++) if (uvs[ch] != null) uvs[ch].Add(uvs[ch][i]);
            return dup[i];
        }
        var outTri = new List<int>[subs];
        t0 = 0;
        for (int s = 0; s < subs; s++)
        {
            var l = new List<int>(tri[s]);
            for (int i = 0; i < tri[s].Length; i += 3, t0++)
            {
                if (skipSub[s] || !dbl.Contains(uf.Find(t0))) continue;
                int a = Dup(tri[s][i]), b = Dup(tri[s][i + 1]), c = Dup(tri[s][i + 2]);
                l.Add(a); l.Add(c); l.Add(b);
            }
            outTri[s] = l;
        }
        var m2 = new Mesh { name = System.IO.Path.GetFileNameWithoutExtension(path) };
        m2.indexFormat = V.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        m2.SetVertices(V);
        if (hasN) m2.SetNormals(N);
        if (hasT) m2.SetTangents(T);
        if (hasC) m2.SetColors(C);
        for (int ch = 0; ch < 8; ch++)
        {
            if (uvs[ch] == null) continue;
            if (dims[ch] <= 2) m2.SetUVs(ch, uvs[ch].Select(q => new Vector2(q.x, q.y)).ToList());
            else if (dims[ch] == 3) m2.SetUVs(ch, uvs[ch].Select(q => new Vector3(q.x, q.y, q.z)).ToList());
            else m2.SetUVs(ch, uvs[ch]);
        }
        m2.subMeshCount = subs;
        for (int s = 0; s < subs; s++) m2.SetTriangles(outTri[s], s, false);
        if (!hasN) m2.RecalculateNormals();
        m2.RecalculateBounds();
        addTris = nAdd;
        return SaveMesh(m2, path);
    }

    static Mesh SaveMesh(Mesh m, string path)
    {
        EnsureFolder(System.IO.Path.GetDirectoryName(path).Replace('\\', '/'));
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old != null) { EditorUtility.CopySerialized(m, old); old.name = System.IO.Path.GetFileNameWithoutExtension(path); EditorUtility.SetDirty(old); Object.DestroyImmediate(m); return old; }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }

    // ============================================================================================================ colliders
    static void Colliders(Transform kit)
    {
        // readable furniture meshes: the table is scaled non-uniformly, so its concave collider must be cookable in builds
        foreach (var k in Pieces)
        {
            var mi = AssetImporter.GetAtPath(FurnDir + k + "/" + k + ".fbx") as ModelImporter;
            if (mi != null && !mi.isReadable) { mi.isReadable = true; mi.SaveAndReimport(); log.Add("furniture " + k + ".fbx made readable"); }
        }
        int meshCols = 0, logCols = 0, boxes = 0;
        foreach (Transform b in kit)
        {
            var furn = b.Find("R6Furnishings"); if (furn == null) continue;
            foreach (Transform c in furn)
            {
                if (Pieces.Contains(c.name))
                {
                    var mf = c.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                    foreach (var bc in c.GetComponents<BoxCollider>()) { Undo.DestroyObjectImmediate(bc); boxes++; }
                    var mc = R6Ens.Get<MeshCollider>(c.gameObject);
                    mc.sharedMesh = mf.sharedMesh; mc.convex = false; mc.isTrigger = false; mc.enabled = true;
                    EditorUtility.SetDirty(mc); meshCols++;
                }
                else if (c.name == "logs")
                {
                    int n = 0;
                    foreach (var mf in c.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf.sharedMesh == null || mf.transform == c) continue;
                        var mc = R6Ens.Get<MeshCollider>(mf.gameObject);
                        mc.sharedMesh = mf.sharedMesh; mc.convex = true; mc.isTrigger = false; mc.enabled = true;
                        EditorUtility.SetDirty(mc); n++;
                    }
                    if (n > 0) { foreach (var bc in c.GetComponents<BoxCollider>()) { Undo.DestroyObjectImmediate(bc); boxes++; } logCols += n; }
                }
            }
        }
        log.Add($"colliders: {meshCols} furniture pieces on MeshColliders of their own mesh, {logCols} split logs on convex MeshColliders, {boxes} old boxes removed");
    }

    // ============================================================================================================ stock
    class Group
    {
        public Transform main; public string kind; public bool condiment;
        public List<Transform> parts = new List<Transform>();
        public List<(Transform t, Vector3 p, Quaternion r)> home = new List<(Transform, Vector3, Quaternion)>();
        public List<(Transform t, Matrix4x4 rel)> rel = new List<(Transform, Matrix4x4)>();
    }
    class Spot { public Vector3 p; public Collider surf; public string kind; public float clear, score; }

    static List<Group> Groups(Transform holder)
    {
        var kids = Enumerable.Range(0, holder.childCount).Select(i => holder.GetChild(i)).ToList();
        var mains = new List<Group>();
        foreach (var k in kids)
        {
            // a part: named after another child plus a suffix ("R15 sardine tin 2 fish a", "R15 potato 1 piece 2"), or a match
            bool part = kids.Any(o => o != k && k.name.StartsWith(o.name + " ")) || (k.name.StartsWith("R15 match ") && kids.Any(o => o.name == "R15 matchbox"));
            if (part) continue;
            string n = k.name.ToLowerInvariant();
            string kind = n.Contains("bottle") ? "bottle" : n.Contains("sardine") ? "tin" : n.Contains("matchbox") ? "matchbox" : n.Contains("cup") ? "cup" : n.Contains("potato") ? "potato" : "other";
            mains.Add(new Group { main = k, kind = kind, condiment = kind == "bottle" });
        }
        foreach (var k in kids)
        {
            if (mains.Any(g => g.main == k)) continue;
            var owner = k.name.StartsWith("R15 match ") ? mains.FirstOrDefault(g => g.main.name == "R15 matchbox")
                : mains.Where(g => k.name.StartsWith(g.main.name + " ")).OrderByDescending(g => g.main.name.Length).FirstOrDefault();
            if (owner != null) owner.parts.Add(k);
        }
        foreach (var g in mains)
        {
            foreach (var t in new[] { g.main }.Concat(g.parts)) g.home.Add((t, t.position, t.rotation));
            foreach (var t in g.parts) g.rel.Add((t, g.main.worldToLocalMatrix * t.localToWorldMatrix));
        }
        return mains;
    }

    static void MoveGroup(Group g, Vector3 pos, Quaternion rot)
    {
        g.main.SetPositionAndRotation(pos, rot);
        foreach (var (t, m) in g.rel) { var w = g.main.localToWorldMatrix * m; t.SetPositionAndRotation(w.GetColumn(3), w.rotation); }
    }

    static bool MeshBounds(GameObject g, out Bounds b)
    {
        b = default; bool any = false;
        foreach (var r in g.GetComponentsInChildren<Renderer>(false))
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer) || !r.enabled) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any;
    }

    // the room of one hut: floor height, furniture, doors, and the surfaces things can stand on
    class Room
    {
        public Transform hut; public float floorY; public Bounds region;
        public List<Vector3> doors = new List<Vector3>();
        public Dictionary<string, List<Spot>> spots = new Dictionary<string, List<Spot>>();
        public List<Bounds> smalls = new List<Bounds>();
        public List<(Vector3 p, float r)> placed = new List<(Vector3, float)>();
        public bool Mine(Collider c) => c != null && c.transform.IsChildOf(hut) && !InStock(c.transform);
        public bool Floorish(Collider c) => Mine(c) && FurnPiece(c.transform) == null && c.gameObject.layer != PickupLayer && !c.isTrigger;
    }

    static Room MakeRoom(Transform hut)
    {
        var furn = hut.Find("R6Furnishings");
        if (furn == null || furn.childCount == 0) return null;
        var rs = furn.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToList();
        if (rs.Count == 0) return null;
        var room = new Room { hut = hut };
        room.region = rs[0].bounds; foreach (var r in rs) room.region.Encapsulate(r.bounds);
        room.floorY = rs.Min(r => r.bounds.min.y);
        room.region.Expand(new Vector3(2.0f, 0f, 2.0f));
        foreach (var d in hut.GetComponentsInChildren<CabinDoor>(true))
        {
            room.doors.Add(d.transform.position);
            var bc = d.GetComponent<Collider>(); if (bc != null) room.doors.Add(bc.bounds.center);
        }
        foreach (var k in new[] { "table", "shelf", "underbed", "corner", "wall" }) room.spots[k] = new List<Spot>();
        // small colliderless props in the room (lanterns, tapes, lore): their render boxes count as taken
        var big = new Bounds(room.region.center, room.region.size + Vector3.up * 8f);
        foreach (var r in Object.FindObjectsOfType<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            if (InStock(r.transform)) continue;
            var b = r.bounds;
            if (!b.Intersects(big)) continue;
            if (Mathf.Max(b.size.x, b.size.z) > 1.2f || r.GetComponentInParent<Collider>() != null) continue;
            room.smalls.Add(b);
        }
        Furniture(room, furn);
        Floor(room);
        return room;
    }

    static void Furniture(Room room, Transform furn)
    {
        const float step = 0.04f;
        foreach (Transform piece in furn)
        {
            var col = piece.GetComponent<Collider>(); var mr = piece.GetComponent<MeshRenderer>();
            if (col == null || mr == null) continue;
            var bb = mr.bounds;
            if (piece.name == "table" || piece.name == "bookshelf")
            {
                bool shelf = piece.name == "bookshelf";
                for (float x = bb.min.x + step / 2; x < bb.max.x; x += step)
                    for (float z = bb.min.z + step / 2; z < bb.max.z; z += step)
                    {
                        var from = new Vector3(x, bb.max.y + 0.3f, z);
                        for (int layer = 0; layer < (shelf ? 10 : 1); layer++)
                        {
                            if (!col.Raycast(new Ray(from, Vector3.down), out var h, from.y - bb.min.y + 0.1f)) break;
                            from = h.point - Vector3.up * 0.003f;
                            if (h.normal.y < 0.9f) continue;
                            if (h.point.y > room.floorY + 1.75f) continue;                  // out of reach
                            float clear = col.Raycast(new Ray(h.point + Vector3.up * 0.003f, Vector3.up), out var up, 3f) ? up.distance : 3f;
                            if (!shelf && h.point.y < bb.max.y - 0.06f) continue;          // the table's top only
                            room.spots[shelf ? "shelf" : "table"].Add(new Spot { p = h.point, surf = col, kind = shelf ? "shelf" : "table", clear = clear, score = 0f });
                        }
                    }
            }
            else if (piece.name == "bed")
            {
                // under it: floor points inside its footprint (8 cm in from the edges), under its underside
                var mf = piece.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds; var sc = piece.lossyScale;
                float inX = 0.08f / Mathf.Max(1e-3f, Mathf.Abs(sc.x)), inZ = 0.08f / Mathf.Max(1e-3f, Mathf.Abs(sc.z));
                float sx = 0.05f / Mathf.Max(1e-3f, Mathf.Abs(sc.x)), sz = 0.05f / Mathf.Max(1e-3f, Mathf.Abs(sc.z));
                for (float lx = mb.min.x + inX; lx <= mb.max.x - inX; lx += sx)
                    for (float lz = mb.min.z + inZ; lz <= mb.max.z - inZ; lz += sz)
                    {
                        var w = piece.TransformPoint(new Vector3(lx, mb.min.y, lz));
                        if (!FloorHit(room, w, out var fh)) continue;
                        if (!col.Raycast(new Ray(fh.point + Vector3.up * 0.004f, Vector3.up), out var uh, 1.2f) || uh.normal.y > -0.5f) continue;
                        // deeper under is better hidden, but within an arm's reach of an edge (35 cm)
                        float ex = Mathf.Min(lx - mb.min.x, mb.max.x - lx) * Mathf.Abs(sc.x), ez = Mathf.Min(lz - mb.min.z, mb.max.z - lz) * Mathf.Abs(sc.z);
                        float edge = Mathf.Min(ex, ez);
                        if (edge > 0.35f) continue;
                        room.spots["underbed"].Add(new Spot { p = fh.point, surf = fh.collider, kind = "underbed", clear = uh.distance, score = edge * 4f });
                    }
            }
        }
    }

    // the floor under a point: the highest floor-ish hit within 15 cm of the room's floor height
    static bool FloorHit(Room room, Vector3 at, out RaycastHit best)
    {
        best = default; bool any = false;
        foreach (var h in Physics.RaycastAll(new Vector3(at.x, room.floorY + 0.22f, at.z), Vector3.down, 0.6f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!room.Floorish(h.collider) || h.normal.y < 0.85f || Mathf.Abs(h.point.y - room.floorY) > 0.15f) continue;
            if (!any || h.point.y > best.point.y) { best = h; any = true; }
        }
        return any;
    }

    // floor corners (two walls or furniture sides at an angle within 30 cm) and wall feet (one within 25 cm)
    static void Floor(Room room)
    {
        bool was = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;                    // single-sided walls and roofs seen from inside
        try
        {
            const float step = 0.06f; const int rays = 16;
            var dirs = Enumerable.Range(0, rays).Select(k => new Vector3(Mathf.Cos(k * 2f * Mathf.PI / rays), 0f, Mathf.Sin(k * 2f * Mathf.PI / rays))).ToArray();
            for (float x = room.region.min.x; x <= room.region.max.x; x += step)
                for (float z = room.region.min.z; z <= room.region.max.z; z += step)
                {
                    if (!FloorHit(room, new Vector3(x, 0f, z), out var fh)) continue;
                    var p = fh.point;
                    if (room.doors.Any(d => Flat(d - p) < 1.0f)) continue;
                    // inside: the hut overhead and its walls all round
                    if (!Physics.Raycast(p + Vector3.up * 0.05f, Vector3.up, out var up, 4f, ~0, QueryTriggerInteraction.Ignore) || !room.Mine(up.collider)) continue;
                    float clear = up.distance + 0.05f;
                    if (clear < 0.6f) continue;                                    // under the table: not a corner
                    bool walled = true;
                    foreach (var d in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
                        if (!Physics.Raycast(p + Vector3.up * 0.5f, d, out var wh, 6f, ~0, QueryTriggerInteraction.Ignore) || !room.Mine(wh.collider)) { walled = false; break; }
                    if (!walled) continue;
                    var near = new List<(Vector3 d, float dist)>();
                    foreach (var d in dirs)
                        if (Physics.Raycast(p + Vector3.up * 0.06f, d, out var hh, 0.4f, ~0, QueryTriggerInteraction.Ignore) && room.Mine(hh.collider) && hh.collider.gameObject.layer != PickupLayer)
                            near.Add((d, hh.distance));
                    if (near.Count == 0) continue;
                    float best = float.MaxValue;
                    for (int i = 0; i < near.Count; i++)
                        for (int j = i + 1; j < near.Count; j++)
                            if (Vector3.Angle(near[i].d, near[j].d) >= 60f && Mathf.Max(near[i].dist, near[j].dist) <= 0.3f)
                                best = Mathf.Min(best, near[i].dist + near[j].dist);
                    float one = near.Min(q => q.dist);
                    if (best < float.MaxValue) room.spots["corner"].Add(new Spot { p = p, surf = fh.collider, kind = "corner", clear = clear, score = 1f - best });
                    else if (one <= 0.25f) room.spots["wall"].Add(new Spot { p = p, surf = fh.collider, kind = "wall", clear = clear, score = 0.5f - one });
                }
        }
        finally { Physics.queriesHitBackfaces = was; }
    }

    // a deterministic turn about world up that keeps the item's own tilt (so a second run lands it the same way)
    static Quaternion Turned(Quaternion rot, float yaw)
    {
        var f = rot * Vector3.forward; f.y = 0f;
        if (f.sqrMagnitude < 1e-4f) { f = rot * Vector3.right; f.y = 0f; f = Quaternion.Euler(0f, -90f, 0f) * f; }
        float y0 = f.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        var tilt = Quaternion.Inverse(Quaternion.Euler(0f, y0, 0f)) * rot;
        return Quaternion.Euler(0f, yaw, 0f) * tilt;
    }

    static bool Place(Room room, Group g, string surface, System.Random rng, out string where)
    {
        where = null;
        var list = room.spots[surface];
        if (list.Count == 0) return false;
        float yaw = (float)rng.NextDouble() * 360f;
        var rot = Turned(g.home[0].r, yaw);
        MoveGroup(g, g.main.position, rot);
        if (!MeshBounds(g.main.gameObject, out var b)) return false;
        float r = Mathf.Max(b.extents.x, b.extents.z);
        // shelves: spread over the levels (fewer things already on a level first)
        var order = list.Select(s => (s, key: s.score + (float)rng.NextDouble() * 1.5f
                - (surface == "shelf" ? 0.8f * room.placed.Count(q => Mathf.Abs(q.p.y - s.p.y) < 0.05f && Flat(q.p - s.p) < 1.5f) : 0f)))
            .OrderByDescending(x => x.key).Select(x => x.s).ToList();
        float headroom = surface == "underbed" ? 0.015f : surface == "shelf" ? 0.04f : 0.12f;
        foreach (var s in order)
        {
            if (s.clear < b.size.y + headroom) continue;
            if (room.placed.Any(q => Mathf.Abs(q.p.y - s.p.y) < 0.15f && Flat(q.p - s.p) < q.r + r + 0.03f)) continue;
            // all four corners (and the middle) stand on the same surface, level
            float top = s.p.y; bool held = true;
            foreach (var dc in new[] { Vector2.zero, new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) })
            {
                var q = new Vector3(s.p.x + dc.x * (b.extents.x + 0.01f), s.p.y + 0.04f, s.p.z + dc.y * (b.extents.z + 0.01f));
                if (!Physics.Raycast(q, Vector3.down, out var hh, 0.08f, ~0, QueryTriggerInteraction.Ignore)) { held = false; break; }
                bool same = hh.collider == s.surf || (s.kind != "table" && s.kind != "shelf" && room.Floorish(hh.collider));
                if (!same || hh.normal.y < 0.85f || Mathf.Abs(hh.point.y - s.p.y) > 0.012f) { held = false; break; }
                top = Mathf.Max(top, hh.point.y);
            }
            if (!held) continue;
            var ext = new Vector3(Mathf.Max(0.005f, b.extents.x - 0.002f), Mathf.Max(0.005f, b.extents.y - 0.002f), Mathf.Max(0.005f, b.extents.z - 0.002f));
            var c = new Vector3(s.p.x, top + 0.004f + b.extents.y, s.p.z);
            var mine = new HashSet<Transform>(new[] { g.main }.Concat(g.parts));
            bool hit = Physics.OverlapBox(c, ext, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
                .Any(col => !mine.Any(m => col.transform.IsChildOf(m)));
            if (hit) continue;
            var box = new Bounds(c, ext * 2f);
            if (room.smalls.Any(q => q.Intersects(box))) continue;
            // seat: the render box's base centre onto the spot
            var off = g.main.position - new Vector3(b.center.x, b.min.y, b.center.z);
            MoveGroup(g, new Vector3(s.p.x, top + 0.0015f, s.p.z) + off, rot);
            Physics.SyncTransforms();
            room.placed.Add((s.p, r));
            room.smalls.Add(box);
            where = surface;
            plog.Add($"{room.hut.name}\t{g.main.name}\t{surface}\t{g.main.position.x:F3},{g.main.position.y:F3},{g.main.position.z:F3}\t{yaw:F0}");
            foreach (var t in mine) EditorUtility.SetDirty(t.gameObject);
            return true;
        }
        return false;
    }

    static void Stock(Transform hut)
    {
        var holder = hut.Find("R15Stock");
        if (holder == null || holder.childCount == 0) { log.Add(hut.name + ": no R15Stock (run R9Condiments first): nothing moved"); return; }
        var groups = Groups(holder);
        foreach (var g in groups) foreach (var (t, _, _) in g.home) Undo.RecordObject(t, "R9Huts");
        // park them all out of the way while the room is read (they must not block their own new spots)
        foreach (var g in groups) foreach (var (t, p, r) in g.home) t.position = p + Vector3.down * 300f;
        Physics.SyncTransforms();
        var room = MakeRoom(hut);
        if (room == null)
        {
            foreach (var g in groups) foreach (var (t, p, r) in g.home) t.SetPositionAndRotation(p, r);
            Physics.SyncTransforms();
            log.Add(hut.name + ": WARNING no R6Furnishings to find the room by: left as they were");
            return;
        }
        var rng = new System.Random(Seed("R9Huts/" + hut.name));
        bool hasShelf = room.spots["shelf"].Count > 0;
        var supplies = groups.Where(g => !g.condiment).OrderBy(g => g.main.name).ToList().OrderBy(_ => rng.Next()).ToList();
        var bottles = groups.Where(g => g.condiment).OrderBy(g => g.main.name).ToList().OrderBy(_ => rng.Next()).ToList();
        var plan = new List<(Group g, string[] pref)>();
        int nTable = (supplies.Count + 1) / 2, nBed = Mathf.Min(2, supplies.Count - nTable);
        for (int i = 0; i < supplies.Count; i++)
        {
            var g = supplies[i];
            if (i < nTable) plan.Add((g, new[] { "table", "shelf", "underbed", "corner", "wall" }));
            else if (i < nTable + nBed) plan.Add((g, new[] { "underbed", "corner", "shelf", "table", "wall" }));
            else plan.Add((g, hasShelf ? new[] { "shelf", "corner", "underbed", "table", "wall" } : new[] { "corner", "underbed", "table", "wall" }));
        }
        int nShelfB = hasShelf ? Mathf.CeilToInt(bottles.Count * 0.6f) : 0;
        for (int i = 0; i < bottles.Count; i++)          // condiments: shelves and corners, never the table
            plan.Add((bottles[i], i < nShelfB ? new[] { "shelf", "corner", "wall", "underbed" } : new[] { "corner", "shelf", "wall", "underbed" }));
        var counts = new Dictionary<string, int>(); var kept = new List<string>();
        foreach (var (g, pref) in plan)
        {
            string on = null;
            foreach (var surf in pref) if (Place(room, g, surf, rng, out on)) break;
            if (on == null)
            {
                foreach (var (t, p, r) in g.home) t.SetPositionAndRotation(p, r);
                Physics.SyncTransforms();
                kept.Add(g.main.name);
                plog.Add($"{hut.name}\t{g.main.name}\tKEPT (no free spot)\t{g.main.position.x:F3},{g.main.position.y:F3},{g.main.position.z:F3}\t-");
                continue;
            }
            string key = on + (g.condiment ? " (condiment)" : " (supply)");
            counts[key] = (counts.TryGetValue(key, out int n) ? n : 0) + 1;
        }
        log.Add($"{hut.name}: {groups.Count} items ({string.Join(", ", groups.GroupBy(g => g.kind).Select(q => q.Count() + " " + q.Key))}); spots: " +
                string.Join(", ", room.spots.Select(kv => kv.Value.Count + " " + kv.Key)) + "; placed: " +
                string.Join(", ", counts.OrderBy(kv => kv.Key).Select(kv => kv.Value + " " + kv.Key)) +
                (kept.Count > 0 ? "; LEFT WHERE THEY WERE: " + string.Join(", ", kept) : ""));
    }
}
