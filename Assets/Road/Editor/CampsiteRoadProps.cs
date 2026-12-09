using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// What stands along the campground road: MUTCD traffic signs on galvanised posts, routed brown park signs on
// timber posts, the registration kiosk (bulletin board with the campground map, fee tube), the host's pad,
// Loop A's sites (number post, picnic table, fire ring, food locker, timber tent pad), the vault toilet,
// bollards round the walk-in turnaround and the park shuttle stop. Sign faces come from one atlas made by
// Campsite/road/tools/make_signs.py (Assets/Road/Textures/road_signs.png + .txt).
public static class CampsiteRoadProps
{
    const string Dir = CampsiteRoadBuild.Dir, Gen = CampsiteRoadBuild.Gen;
    static Dictionary<string, float[]> atlas;
    static Material signMat, woodMat, metalMat, lockerMat, roofMat, wallMat, doorMat, concreteMat, trimMat;
    static Transform root;
    static System.Func<float, float, float> ground;

    static float Y(Vector2 p) => ground(p.x, p.y);
    static Vector3 P3(Vector2 p, float lift = 0) => new Vector3(p.x, Y(p) + lift, p.y);
    static Quaternion Face(Vector2 dir) => Quaternion.LookRotation(new Vector3(-dir.x, 0, -dir.y));   // the sign's face looks along dir

    static Material M(string name, string shader, System.Action<Material> set)
    {
        string path = Gen + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find(shader); set(m); m.enableInstancing = true; EditorUtility.SetDirty(m);
        return m;
    }
    static Texture2D T(string f) => AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Textures/" + f);

    static void Materials()
    {
        var ti = AssetImporter.GetAtPath(Dir + "Textures/road_signs.png") as TextureImporter;
        if (ti != null && (ti.alphaIsTransparency == false || ti.mipmapEnabled == false)) { ti.alphaIsTransparency = true; ti.mipmapEnabled = true; ti.SaveAndReimport(); }
        var gi = AssetImporter.GetAtPath(Dir + "Textures/gravel_road_nor_gl_2k.jpg") as TextureImporter;
        if (gi != null && gi.textureType != TextureImporterType.NormalMap) { gi.textureType = TextureImporterType.NormalMap; gi.SaveAndReimport(); }
        signMat = M("road_signs", "Standard", m =>
        {
            m.SetTexture("_MainTex", T("road_signs.png")); m.SetFloat("_Mode", 1); m.SetFloat("_Cutoff", 0.5f); m.EnableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "TransparentCutout"); m.renderQueue = (int)RenderQueue.AlphaTest; m.SetFloat("_Glossiness", 0.35f);
        });
        woodMat = M("road_wood", "Standard", m => { m.SetTexture("_MainTex", T("dark_wooden_planks_diff_2k.jpg")); m.color = new Color(1.05f, 0.85f, 0.7f); m.SetFloat("_Glossiness", 0.15f); });
        metalMat = M("road_metal", "Standard", m => { m.color = new Color(0.55f, 0.56f, 0.55f); m.SetFloat("_Metallic", 0.7f); m.SetFloat("_Glossiness", 0.45f); });
        // bear-proof food lockers and bins: brown powder-coated steel (12-02: the old dark green at metallic 0.5 read as a
        // black cube under the overcast; painted steel is a dielectric, so low metallic and a lighter colour)
        lockerMat = M("road_locker", "Standard", m => { m.color = new Color(0.4f, 0.31f, 0.2f); m.SetFloat("_Metallic", 0.1f); m.SetFloat("_Glossiness", 0.38f); });
        trimMat = M("road_locker_trim", "Standard", m => { m.color = new Color(0.12f, 0.1f, 0.08f); m.SetFloat("_Metallic", 0.1f); m.SetFloat("_Glossiness", 0.3f); });
        roofMat = M("road_roof", "Standard", m => { m.color = new Color(0.2f, 0.26f, 0.2f); m.SetFloat("_Metallic", 0.6f); m.SetFloat("_Glossiness", 0.5f); });
        wallMat = M("road_wall", "Standard", m => { m.SetTexture("_MainTex", T("dark_wooden_planks_diff_2k.jpg")); m.color = new Color(1.25f, 1.0f, 0.78f); m.SetTextureScale("_MainTex", new Vector2(0.6f, 0.6f)); m.SetFloat("_Glossiness", 0.1f); });
        doorMat = M("road_door", "Standard", m => { m.color = new Color(0.33f, 0.24f, 0.16f); m.SetFloat("_Glossiness", 0.25f); });
        concreteMat = M("road_concrete", "Standard", m => { m.SetTexture("_MainTex", T("gravel_road_diff_2k.jpg")); m.color = new Color(0.75f, 0.73f, 0.7f); m.SetFloat("_Glossiness", 0.1f); });
        atlas = new Dictionary<string, float[]>();
        foreach (var l in File.ReadAllLines(Dir + "Textures/road_signs.txt"))
        {
            var p = l.Split(' '); if (p.Length < 7) continue;
            atlas[p[0]] = p.Skip(1).Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        }
    }

    // a sign face: a quad with the atlas cell on the front and a plain back, 6 mm thick
    static readonly Dictionary<string, Mesh> signMeshes = new Dictionary<string, Mesh>();
    static Mesh SignMesh(string name, bool woodBack)
    {
        string key = name + (woodBack ? "_w" : "_m");
        if (signMeshes.TryGetValue(key, out var have)) return have;
        var a = atlas[name]; var b = atlas[woodBack ? "back_wood" : "back_metal"];
        float w = a[4] / 2, h = a[5], t = woodBack ? 0.04f : 0.006f;
        var m = new Mesh { name = "sign_" + key };
        // front faces +Z... the sign's front looks toward -Z in local space so Face(dir) aims it along dir
        m.vertices = new[] { new Vector3(-w, 0, -t), new Vector3(w, 0, -t), new Vector3(w, h, -t), new Vector3(-w, h, -t),
                             new Vector3(w, 0, 0), new Vector3(-w, 0, 0), new Vector3(-w, h, 0), new Vector3(w, h, 0) };
        float bu0 = b[0] + 0.002f, bu1 = b[2] - 0.002f, bv0 = b[1] + 0.002f, bv1 = b[3] - 0.002f;
        m.uv = new[] { new Vector2(a[0], a[1]), new Vector2(a[2], a[1]), new Vector2(a[2], a[3]), new Vector2(a[0], a[3]),
                       new Vector2(bu0, bv0), new Vector2(bu1, bv0), new Vector2(bu1, bv1), new Vector2(bu0, bv1) };
        m.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 6, 5, 4, 7, 6 };
        m.RecalculateNormals(); m.RecalculateBounds();
        // the back takes the front's outline (cut-out shapes) by sharing the front's UVs where it is not rectangular
        if (!woodBack && (name == "stop" || name == "donotenter" || name == "trailx")) m.uv = new[] { m.uv[0], m.uv[1], m.uv[2], m.uv[3], m.uv[1], m.uv[0], m.uv[3], m.uv[2] };
        AssetDatabase.CreateAsset(m, Gen + "sign_" + key + ".asset");
        signMeshes[key] = m;
        return m;
    }

    static GameObject Box(string name, Vector3 pos, Vector3 size, Quaternion rot, Material mat, Transform parent = null, bool collider = false)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = name;
        if (!collider) Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(parent ?? root, false); g.transform.SetPositionAndRotation(pos, rot); g.transform.localScale = size;
        var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off;
        GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
        return g;
    }
    static GameObject Cyl(string name, Vector3 pos, float dia, float height, Material mat, Transform parent = null)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cylinder); g.name = name; Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(parent ?? root, false); g.transform.position = pos + Vector3.up * height / 2; g.transform.localScale = new Vector3(dia, height / 2, dia);
        var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off;
        GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic);
        return g;
    }

    // a sign: face(s) mounted at 'bottom' metres up, looking along faceDir, on one metal post or two timber posts
    static Transform Sign(string name, Vector2 at, Vector2 faceDir, float bottom, bool park, params (string sign, float dy)[] extra)
    {
        at = OffThePavement(name, at, faceDir, park, extra);
        var g = new GameObject("Sign_" + name).transform; g.SetParent(root, false);
        float gy = Y(at); g.SetPositionAndRotation(new Vector3(at.x, gy, at.y), Face(faceDir));
        var a = atlas[name]; float w = a[4], h = a[5];
        void Face1(string n, float y)
        {
            var f = new GameObject(n); f.transform.SetParent(g, false); f.transform.localPosition = new Vector3(0, y, park ? -0.17f : -0.035f);
            f.AddComponent<MeshFilter>().sharedMesh = SignMesh(n, park);
            var r = f.AddComponent<MeshRenderer>(); r.sharedMaterial = signMat; r.shadowCastingMode = ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(f, StaticEditorFlags.BatchingStatic);
        }
        Face1(name, bottom);
        float top = bottom + h;
        foreach (var (n, dy) in extra) { Face1(n, bottom + dy); top = Mathf.Max(top, bottom + dy + atlas[n][5]); }
        if (park)
        {
            float px = Mathf.Min(w / 2 - 0.12f, 0.9f), sz = w > 2 ? 0.2f : 0.1f;
            foreach (float s in w < 0.5f ? new[] { 0f } : new[] { -px, px })
                Box("post", g.TransformPoint(new Vector3(s, (top + 0.05f) / 2 - 0.3f, 0)), new Vector3(sz, top + 0.65f, sz), g.rotation, woodMat, g, true);
        }
        else Box("post", g.TransformPoint(new Vector3(0, (top - 0.05f) / 2 - 0.25f, 0)), new Vector3(0.05f, top + 0.4f, 0.05f), g.rotation, metalMat, g);
        return g;
    }

    // 12-02 Cor: "the sign here should be back off of the road". Every sign keeps its posts and the ends of its
    // face(s) at least SignClear metres off the pavement (roads, turnaround, junction fillets), pushed straight away
    // from the nearest paved edge when it is closer.
    const float SignClear = 1.0f;
    static Vector2 OffThePavement(string name, Vector2 at, Vector2 faceDir, bool park, (string sign, float dy)[] extra)
    {
        var rot = Face(faceDir); var ax = rot * Vector3.right; var x = new Vector2(ax.x, ax.z).normalized;
        float w = atlas[name][4];
        foreach (var (n, _) in extra) w = Mathf.Max(w, atlas[n][4]);
        float px = Mathf.Min(w / 2 - 0.12f, 0.9f);
        var offs = new List<float> { -w / 2, w / 2, 0 };
        if (park && w >= 0.5f) { offs.Add(-px); offs.Add(px); }
        var start = at;
        for (int it = 0; it < 16; it++)
        {
            float worst = 99; Vector2 wp = at;
            foreach (float o in offs) { var q = at + x * o; float e = CampsiteRoads.PavedEdge(q.x, q.y); if (e < worst) { worst = e; wp = q; } }
            if (worst >= SignClear) break;
            var gr = new Vector2(CampsiteRoads.PavedEdge(wp.x + 0.1f, wp.y) - CampsiteRoads.PavedEdge(wp.x - 0.1f, wp.y),
                                 CampsiteRoads.PavedEdge(wp.x, wp.y + 0.1f) - CampsiteRoads.PavedEdge(wp.x, wp.y - 0.1f));
            if (gr.sqrMagnitude < 1e-8f) break;
            at += gr.normalized * (SignClear - worst + 0.05f);
        }
        if ((at - start).magnitude > 0.01f) Debug.Log($"[Road] sign {name} moved {(at - start).magnitude:F2} m off the pavement");
        return at;
    }

    public static void Build(Transform parent, System.Func<float, float, float> groundY)
    {
        ground = groundY; Materials(); signMeshes.Clear();
        root = new GameObject("RoadProps").transform; root.SetParent(parent, false);
        var camp = CampsiteRoads.Camp; var park = CampsiteRoads.Park; var loop = CampsiteRoads.LoopA;
        float hw = camp.half;
        Vector2 C(float s) => CampsiteRoads.At(camp, s);
        Vector2 D(float s) => CampsiteRoads.Dir(camp, CampsiteRoads.IndexAt(camp, s));
        Vector2 Rt(float s) => CampsiteRoads.Right(D(s));
        float leave = camp.s[Enumerable.Range(0, camp.line.pts.Count).First(i => park.line.Dist(camp.line.pts[i].x, camp.line.pts[i].y) > park.half + 2.5f)];

        // --- the turn-off: entrance sign on the east corner facing the park road; stop sign for the way out
        Sign("entrance", C(leave + 7) + Rt(leave + 7) * (hw + 3.4f), -D(leave + 7), 0.7f, true);   // faces the park road
        Sign("stop", C(leave + 1.5f) - Rt(leave) * (hw + 1.8f), D(leave), 1.5f, false);
        Sign("speed15", C(leave + 13) + Rt(leave + 13) * (hw + 1.8f), -D(leave + 13), 1.5f, false);
        // park shuttle stop on the park road, east of the turn-off, campground side (the bus itself waits at the walk-in turnaround since 12-02)
        var pj = CampsiteRoads.IndexAt(park, 0); float pa = 0, bd = 1e9f;
        for (int i = 0; i < park.line.pts.Count; i++) { float d = (park.line.pts[i] - C(0)).magnitude; if (d < bd) { bd = d; pa = park.s[i]; } }
        var stopAt = CampsiteRoads.At(park, pa + 30); var pd = CampsiteRoads.Dir(park, CampsiteRoads.IndexAt(park, pa + 30));
        var north = -CampsiteRoads.Right(pd);   // park road runs east: its left is north
        Sign("shuttle", stopAt + north * (park.half + 1.6f), -pd, 1.6f, false);
        var pad = Box("shuttle_pad", P3(stopAt + north * (park.half + 1.6f), 0.02f), new Vector3(1.6f, 0.08f, 6f), Quaternion.LookRotation(new Vector3(pd.x, 0, pd.y)), concreteMat, null, true);
        CampsiteSeat.Seat(pad.transform, ground, pad.transform.rotation, 8, 0.03f);

        // --- registration: kiosk beside the pull-off lane, host pad opposite
        Kiosk(C(CampsiteRoads.KioskAlong) + Rt(CampsiteRoads.KioskAlong) * (hw + 4.6f), -Rt(CampsiteRoads.KioskAlong));
        Sign("registration", C(CampsiteRoads.RegFrom - 2) + Rt(CampsiteRoads.RegFrom - 2) * (hw + 2.4f), -D(CampsiteRoads.RegFrom - 2), 0.9f, true);
        var (ha, hb) = CampsiteRoads.HostPad();
        Sign("host", ha + (ha - hb).normalized * -1.5f + D(CampsiteRoads.HostAlong) * -3.2f, -D(CampsiteRoads.HostAlong) * 0.5f + (ha - hb).normalized * 0.8f, 0.6f, true);
        SiteFurniture("Host", hb + (hb - ha).normalized * 1.5f + D(CampsiteRoads.HostAlong) * 3f, (hb - ha).normalized, false);

        // --- Loop A: sign before the stub, one-way across the T, do-not-enter on the exit lane
        float stubAt = camp.s[CampsiteRoads.IndexAt(camp, 0)]; { float b2 = 1e9f; for (int i = 0; i < camp.line.pts.Count; i++) { float d = (camp.line.pts[i] - CampsiteRoads.Stub.line.pts[0]).magnitude; if (d < b2) { b2 = d; stubAt = camp.s[i]; } } }
        Sign("loopa", C(stubAt - 16) - Rt(stubAt - 16) * (hw + 2.0f), -D(stubAt - 16), 0.8f, true);
        var stub = CampsiteRoads.Stub; var e = stub.line.pts[stub.line.pts.Count - 1]; var sd = (e - stub.line.pts[0]).normalized;
        Sign("oneway_r", e + sd * (loop.half + 2.2f), -sd, 1.5f, false);
        int li = CampsiteRoads.IndexAt(loop, loop.Length - 7); var ld = CampsiteRoads.Dir(loop, li);
        Sign("donotenter", loop.line.pts[li] - CampsiteRoads.Right(ld) * (loop.half + 1.4f) + ld * 0, ld, 1.5f, false);
        Sign("oneway_l", CampsiteRoads.At(loop, loop.Length * 0.5f) + CampsiteRoads.Right(CampsiteRoads.Dir(loop, CampsiteRoads.IndexAt(loop, loop.Length * 0.5f))) * (loop.half + 1.6f),
             -CampsiteRoads.Dir(loop, CampsiteRoads.IndexAt(loop, loop.Length * 0.5f)), 1.5f, false);

        // --- trail crossing: warning signs 30 m out on both approaches
        float cross = CampsiteRoadBuild.CrossAlong();
        if (cross >= 0)
        {
            Sign("trailx", C(cross - 30) + Rt(cross - 30) * (hw + 1.8f), -D(cross - 30), 1.5f, false, ("trailx_plaque", -0.5f));
            Sign("trailx", C(cross + 30) - Rt(cross + 30) * (hw + 1.8f), D(cross + 30), 1.5f, false, ("trailx_plaque", -0.5f));
        }

        // --- walk-in turnaround: bollards round the edge, sign at the path. The footpath starts inside the circle:
        // the trailhead is where it leaves the pavement (rim); no bollards there or across the road in and its fillets
        var ta = CampsiteRoads.Turnaround; float tr = CampsiteRoads.TurnaroundR;
        var fpts = CampsiteLayout.Footpath.pts; var rim = fpts[fpts.Count - 1];
        for (int i = 0; i < fpts.Count; i++) if (CampsiteRoads.PavedEdge(fpts[i].x, fpts[i].y) > 0) { rim = fpts[i]; break; }
        var outDir = (rim - ta).normalized;
        // the shuttle waits in the walk-in turnaround by the trailhead sign (Cor 12-02 round 3 #17), parked across the
        // circle on the trail side with its door side (bus-local +X, US layout) toward the trailhead and the door end
        // nearer the sign; the in-bus spawns (CampsiteRoadSeats) follow the bus. Fits: 12 x 2.55 m in the 8.5 m circle.
        var busFwd = new Vector2(-outDir.y, outDir.x);   // right of this heading = outDir
        Bus(ta + outDir * 2.6f - busFwd * 1.5f, -busFwd);
        for (int k = 0; k < 22; k++)
        {
            float ang = k * Mathf.PI * 2 / 22; var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)); var q = ta + dir * (tr + 0.5f);
            if (CampsiteRoads.PavedEdge(q.x, q.y) < 0.3f) continue;                       // the road in and its curb returns
            if ((q - rim).magnitude < 1.8f) continue;                                     // the path out
            Box("bollard", P3(q, 0.3f), new Vector3(0.2f, 0.75f, 0.2f), Quaternion.Euler(0, ang * Mathf.Rad2Deg, 0), woodMat, null, true);
        }
        Sign("walkin", rim + outDir * 0.8f + CampsiteRoads.Right(outDir) * 1.7f, -outDir, 0.6f, true);   // reads from the turnaround

        // --- sites
        foreach (var s in CampsiteRoads.Sites)
        {
            var q = new Vector2(-s.padDir.y, s.padDir.x); if (Vector2.Dot(q, s.travel) < 0) q = -q;
            var toSite = CampsiteRoads.Right(s.travel) * s.side;   // from the road toward the site
            Sign("site_" + s.name, s.roadPt + toSite * (loop.half + 1.1f) + s.travel * 3.2f, (-toSite * 0.6f - s.travel * 0.8f).normalized, 0.85f, true);
            SiteFurniture(s.name, s.centre, (s.centre - s.roadPt).normalized, true);
            TentPad(s.name, s.tentPad, (s.centre - s.roadPt).normalized);
        }
        Toilet(CampsiteRoads.ToiletA, (CampsiteRoads.Stub.line.pts[1] - CampsiteRoads.ToiletA).normalized);
        Debug.Log($"[Road] props: {root.GetComponentsInChildren<Renderer>().Length} renderers, {CampsiteRoads.Sites.Count} sites");
    }

    // the park shuttle waiting at its stop: Blend Swap 24695 "Transit Bus | One Service Door" by KurtisC, CC-BY 4.0,
    // cut down to ~45k tris (rig, bolts and hidden parts gone, subdivision at level 1) by Campsite/road/tools/bus_reduce.py. Its front is local +Z (checked in renders); 'back' points from its front to its rear.
    static void Bus(Vector2 at, Vector2 back)
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "Models/bus_kurtisc.fbx");
        if (model == null) { Debug.LogWarning("[Road] bus model missing"); return; }
        // colours from the .blend's own materials; glass clear so the seats show; the destination sign lit
        var cols = new Dictionary<string, (Color c, float metal, float smooth, string tex)> {
            { "paint", (new Color(0.9f, 0.9f, 0.9f), 0.1f, 0.8f, null) }, { "glass", (new Color(0.5f, 0.56f, 0.6f, 0.14f), 0.0f, 0.97f, null) },
            { "seat", (new Color(0.42f, 0.13f, 0.11f), 0, 0.2f, null) }, { "seatbase", (new Color(0.55f, 0.6f, 0.62f), 0.2f, 0.4f, null) },
            { "floor", (new Color(0.28f, 0.28f, 0.29f), 0, 0.3f, null) }, { "wood", (new Color(0.62f, 0.55f, 0.45f), 0, 0.3f, null) },
            { "pole", (new Color(0.85f, 0.72f, 0.18f), 0.3f, 0.7f, null) }, { "plate", (Color.white, 0, 0.6f, "bus_plates.png") },
            { "light_red", (new Color(0.6f, 0.04f, 0.03f), 0, 0.85f, null) }, { "light_amber", (new Color(0.85f, 0.45f, 0.05f), 0, 0.85f, null) },
            { "light_white", (new Color(0.9f, 0.9f, 0.85f), 0, 0.85f, null) }, { "metal", (new Color(0.62f, 0.62f, 0.63f), 0.85f, 0.6f, null) },
            { "sign", (Color.black, 0, 0.6f, "bus_sign_emit.png") }, { "rubber", (new Color(0.06f, 0.06f, 0.06f), 0, 0.3f, null) },
            { "trim", (new Color(0.03f, 0.03f, 0.035f), 0.1f, 0.6f, null) }, { "cabin_light", (new Color(1f, 0.97f, 0.9f), 0, 0.5f, null) } };
        var g = (GameObject)PrefabUtility.InstantiatePrefab(model, root); g.name = "ShuttleBus";
        var gp = P3(at); gp.y = Mathf.Min(Y(at), Y(at + back * 5), Y(at - back * 5)) + CampsiteRoads.Park.lift + 0.02f;
        g.transform.SetPositionAndRotation(gp, Quaternion.LookRotation(new Vector3(-back.x, 0, -back.y)));
        foreach (var r in g.GetComponentsInChildren<MeshRenderer>())
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                string k = mats[i] != null ? mats[i].name.Replace("bus_", "").Split('.')[0] : "trim";
                var v = cols.ContainsKey(k) ? cols[k] : cols["trim"];
                mats[i] = M("road_bus_" + k, k == "glass" ? "Standard" : "Campsite/Vertex AO", m =>   // AO baked into vertex colours
                {
                    m.color = v.c; m.SetFloat("_Metallic", v.metal); m.SetFloat("_Glossiness", v.smooth);
                    if (v.tex != null)
                    {
                        var tx = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "Models/" + v.tex);
                        if (k == "sign") { m.EnableKeyword("_EMISSION"); m.SetTexture("_EmissionMap", tx); m.SetColor("_EmissionColor", Color.white * 1.6f); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
                        else m.SetTexture("_MainTex", tx);
                    }
                    if (k == "light_white" || k == "cabin_light") { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", v.c * (k == "cabin_light" ? 2.2f : 1.4f)); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
                    else if (k.StartsWith("light_")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", v.c * 0.35f); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
                    if (k == "glass")
                    {   // Standard "Transparent" mode
                        m.SetFloat("_Mode", 3); m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
                        m.EnableKeyword("_ALPHAPREMULTIPLY_ON"); m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = (int)RenderQueue.Transparent;
                    }
                });
            }
            r.sharedMaterials = mats; r.shadowCastingMode = ShadowCastingMode.Off;
        }
        // the glass needs something to reflect: a small realtime probe rendered once when the world loads
        var rp = new GameObject("ShuttleBus_Reflections").AddComponent<ReflectionProbe>(); rp.transform.SetParent(root, false);
        rp.transform.position = gp + Vector3.up * 1.6f; rp.mode = ReflectionProbeMode.Realtime; rp.refreshMode = ReflectionProbeRefreshMode.OnAwake;
        rp.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces; rp.resolution = 128; rp.size = new Vector3(16, 8, 16); rp.boxProjection = false; rp.importance = 2;
        rp.cullingMask = ~0; rp.farClipPlane = 120; rp.intensity = 1f;
        foreach (var t in g.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
        var bc = g.AddComponent<BoxCollider>(); bc.center = new Vector3(0, 1.5f, 0); bc.size = new Vector3(2.55f, 2.95f, 12f);
    }

    static void Kiosk(Vector2 at, Vector2 faceDir)
    {
        var g = new GameObject("Kiosk").transform; g.SetParent(root, false);
        g.SetPositionAndRotation(P3(at), Face(faceDir));
        float W = 2.6f;
        foreach (float x in new[] { -W / 2, W / 2 }) Box("post", g.TransformPoint(new Vector3(x, 1.25f, 0)), new Vector3(0.18f, 2.7f, 0.18f), g.rotation, woodMat, g, true);
        // shed roof, high at the front
        Box("roof", g.TransformPoint(new Vector3(0, 2.62f, 0.15f)), new Vector3(W + 0.8f, 0.06f, 1.5f), g.rotation * Quaternion.Euler(-12, 0, 0), roofMat, g);
        Box("beam", g.TransformPoint(new Vector3(0, 2.45f, 0)), new Vector3(W + 0.3f, 0.16f, 0.14f), g.rotation, woodMat, g);
        Box("backboard", g.TransformPoint(new Vector3(0, 1.45f, 0.05f)), new Vector3(W - 0.2f, 1.3f, 0.05f), g.rotation, woodMat, g);
        // bulletin board (map and rules) left, envelope box and fee tube right
        var bf = new GameObject("board"); bf.transform.SetParent(g, false); bf.transform.localPosition = new Vector3(-0.45f, 1.05f, -0.01f);
        bf.AddComponent<MeshFilter>().sharedMesh = SignMesh("board", true); bf.AddComponent<MeshRenderer>().sharedMaterial = signMat;
        var rs = new GameObject("registration_sign"); rs.transform.SetParent(g, false); rs.transform.localPosition = new Vector3(0, 1.88f, -0.08f);
        rs.AddComponent<MeshFilter>().sharedMesh = SignMesh("registration", true); rs.AddComponent<MeshRenderer>().sharedMaterial = signMat;
        Box("envelopes", g.TransformPoint(new Vector3(0.85f, 1.25f, -0.1f)), new Vector3(0.32f, 0.4f, 0.16f), g.rotation, metalMat, g);
        Cyl("fee_tube", g.TransformPoint(new Vector3(0.85f, 0, -0.55f)), 0.16f, 1.05f, metalMat, g);
        var ff = new GameObject("fees"); ff.transform.SetParent(g, false); ff.transform.localPosition = new Vector3(0.85f, 0.78f, -0.64f);
        ff.AddComponent<MeshFilter>().sharedMesh = SignMesh("fees", true); ff.AddComponent<MeshRenderer>().sharedMaterial = signMat;
        foreach (var r in g.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic);
        // a bear-proof trash bin beside it (12-02: was a plain dark box)
        TrashBin(at + faceDir * -0.2f + CampsiteRoads.Right(faceDir) * 2.4f, g.rotation);
    }

    // bear-proof trash bin: brown steel body on a dark skid, a hood over a dark deposit slot on the front (local -Z,
    // the side the kiosk faces), a latch bar
    static void TrashBin(Vector2 at, Quaternion rot)
    {
        var g = new GameObject("trash_bin").transform; g.SetParent(root, false);
        g.SetPositionAndRotation(P3(at, -0.02f), rot);
        Vector3 W(float x, float y, float z) => g.TransformPoint(new Vector3(x, y, z));
        Box("skid", W(0, 0.02f, 0), new Vector3(0.94f, 0.2f, 0.84f), rot, trimMat, g);
        Box("body", W(0, 0.55f, 0), new Vector3(0.9f, 0.9f, 0.8f), rot, lockerMat, g, true);
        Box("hood", W(0, 1.06f, -0.03f), new Vector3(0.96f, 0.14f, 0.9f), rot * Quaternion.Euler(-6, 0, 0), lockerMat, g);
        Box("slot", W(0, 0.9f, -0.401f), new Vector3(0.62f, 0.13f, 0.01f), rot, trimMat, g);
        Box("latch", W(0, 0.72f, -0.415f), new Vector3(0.3f, 0.04f, 0.03f), rot, metalMat, g);
        foreach (var r in g.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic);
    }

    // table, fire ring, food locker around a site's living area; 'away' points from the road into the site
    static GameObject tablePrefab, pitPrefab;
    static void SiteFurniture(string name, Vector2 c, Vector2 away, bool locker)
    {
        if (tablePrefab == null) tablePrefab = CampsiteGround.BuildProps("wooden_picnic_table", 0.02f, 0.006f, false, true).parts[0];
        if (pitPrefab == null) pitPrefab = CampsiteGround.BuildProps("stone_fire_pit", 0.02f, 0.005f, false, true).parts[0];
        var side = new Vector2(-away.y, away.x);
        var t = (GameObject)PrefabUtility.InstantiatePrefab(tablePrefab, root); t.name = name + "_table";
        t.transform.SetPositionAndRotation(P3(c - side * 1.2f), Quaternion.LookRotation(new Vector3(away.x, 0, away.y)) * Quaternion.Euler(0, 90, 0));
        var f = (GameObject)PrefabUtility.InstantiatePrefab(pitPrefab, root); f.name = name + "_firering";
        var fp = c + side * 2.6f + away * 1.0f; f.transform.SetPositionAndRotation(P3(fp, -0.05f), Quaternion.Euler(0, name.GetHashCode() % 360, 0)); f.transform.localScale = Vector3.one * 0.95f;
        // all four table legs and the whole ring on the ground where the site slopes a little
        CampsiteSeat.Seat(t.transform, ground, t.transform.rotation, 0, 0.01f);
        CampsiteSeat.Seat(f.transform, ground, f.transform.rotation, 8, 0.05f);
        if (locker) FoodLocker(name, c - side * 3.8f - away * 1.6f, side);
    }

    // the site's bear-proof food locker (12-02 Cor: "what is this black cube"): a brown steel box on a dark skid, a
    // door panel in a dark seam on the side facing the table, two latch handles, a rolled lid edge
    static void FoodLocker(string name, Vector2 at, Vector2 front)
    {
        var g = new GameObject(name + "_food_locker").transform; g.SetParent(root, false);
        var rot = Quaternion.LookRotation(new Vector3(front.x, 0, front.y));
        float gy = 1e9f;
        foreach (var o in new[] { new Vector3(-0.6f, 0, -0.38f), new Vector3(0.6f, 0, -0.38f), new Vector3(-0.6f, 0, 0.38f), new Vector3(0.6f, 0, 0.38f) })
        { var q = new Vector3(at.x, 0, at.y) + rot * o; gy = Mathf.Min(gy, ground(q.x, q.z)); }
        g.SetPositionAndRotation(new Vector3(at.x, gy - 0.02f, at.y), rot);
        Vector3 W(float x, float y, float z) => g.TransformPoint(new Vector3(x, y, z));
        Box("skid", W(0, 0.02f, 0), new Vector3(1.24f, 0.2f, 0.79f), rot, trimMat, g);
        Box("body", W(0, 0.565f, 0), new Vector3(1.2f, 0.89f, 0.75f), rot, lockerMat, g, true);
        Box("lid_edge", W(0, 1.02f, 0), new Vector3(1.23f, 0.035f, 0.78f), rot, lockerMat, g);
        Box("door_seam", W(0, 0.58f, 0.378f), new Vector3(1.06f, 0.74f, 0.01f), rot, trimMat, g);
        Box("door", W(0, 0.58f, 0.386f), new Vector3(1.02f, 0.7f, 0.02f), rot, lockerMat, g);
        foreach (float x in new[] { -0.38f, 0.38f })
        {
            Box("latch", W(x, 0.84f, 0.41f), new Vector3(0.14f, 0.05f, 0.035f), rot, metalMat, g);
            Box("latch_hasp", W(x, 0.8f, 0.4f), new Vector3(0.05f, 0.09f, 0.02f), rot, metalMat, g);
        }
        Box("hinge", W(0, 0.24f, 0.4f), new Vector3(0.96f, 0.03f, 0.03f), rot, metalMat, g);
        foreach (var r in g.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic);
    }

    static void TentPad(string name, Vector2 c, Vector2 away)
    {
        var rot = Quaternion.LookRotation(new Vector3(away.x, 0, away.y)); float h = 3.6f / 2;
        var right = new Vector2(away.y, -away.x);
        foreach (var (o, len, along) in new[] { (away * h, 3.8f, false), (-away * h, 3.8f, false), (right * h, 3.4f, true), (-right * h, 3.4f, true) })
        {
            var tb = Box(name + "_tentpad_timber", P3(c + o, 0.06f), new Vector3(along ? 0.16f : len, 0.16f, along ? len : 0.16f), rot, woodMat, null, true);
            CampsiteSeat.Seat(tb.transform, ground, rot, 15, 0.04f);   // a 3.8 m timber follows the slope instead of bridging it
        }
    }

    static void Toilet(Vector2 at, Vector2 faceDir)
    {
        var g = new GameObject("VaultToilet").transform; g.SetParent(root, false);
        g.SetPositionAndRotation(P3(at), Face(faceDir));
        Box("slab", g.TransformPoint(new Vector3(0, 0.05f, -0.4f)), new Vector3(3.4f, 0.2f, 3.6f), g.rotation, concreteMat, g, true);
        Box("walls", g.TransformPoint(new Vector3(0, 1.25f, 0.2f)), new Vector3(2.8f, 2.4f, 2.4f), g.rotation, wallMat, g, true);
        Box("roof", g.TransformPoint(new Vector3(0, 2.62f, 0.2f)), new Vector3(3.4f, 0.1f, 3.0f), g.rotation * Quaternion.Euler(8, 0, 0), roofMat, g);
        foreach (float x in new[] { -0.7f, 0.7f })
        {
            Box("door", g.TransformPoint(new Vector3(x, 1.05f, -1.01f)), new Vector3(0.85f, 2.0f, 0.04f), g.rotation, doorMat, g);
            Box("handle", g.TransformPoint(new Vector3(x + 0.28f, 1.0f, -1.05f)), new Vector3(0.04f, 0.18f, 0.04f), g.rotation, metalMat, g);
        }
        Cyl("vent", g.TransformPoint(new Vector3(1.0f, 2.3f, 1.0f)), 0.25f, 1.6f, lockerMat, g);
        var s = new GameObject("restroom_sign"); s.transform.SetParent(g, false); s.transform.localPosition = new Vector3(0, 2.12f, -1.07f);
        s.AddComponent<MeshFilter>().sharedMesh = SignMesh("restroom", true); s.AddComponent<MeshRenderer>().sharedMaterial = signMat;
        foreach (var r in g.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic);
    }
}
