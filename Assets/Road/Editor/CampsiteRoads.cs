using System.Collections.Generic;
using UnityEngine;

// The campground road network, in the same metres as CampsiteLayout (x east, z north). Laid out like a small
// NPS / Forest Service campground: a two-lane park road crosses the south of the map; the campground road
// turns north off it, passes the registration kiosk and the host site, sends a stub into the one-way
// A loop (back-in sites angled against the flow), crosses the trail and ends at a turnaround that is the
// parking for the walk-in camp. Python mirror for plan pictures: Campsite/road/tools/design.py.
public static class CampsiteRoads
{
    public class Road
    {
        public string name; public CampsiteLayout.Line line; public float half; public bool closed;
        public int paint;               // 0 none, 1 double yellow centre, 2 double yellow centre + white edges
        public float paintUntil = 1e9f; // along-road metres where the paint stops
        public float lift;              // small height offset against z-fighting where pavements overlap
        public List<float> s = new List<float>();   // arc length at each sample
        public float Length => s[s.Count - 1];
    }
    public class Site { public string name; public Vector2 roadPt, travel, padA, padB, padDir, centre, tentPad; public int side; public float along; }

    public static readonly Road[] Roads;
    public static readonly List<Site> Sites = new List<Site>();
    public static readonly Vector2 Turnaround = new Vector2(-127, -122);   // walk-in parking at the road's end; CampsiteLayout.Footpath leaves it
    public const float TurnaroundR = 8.5f;
    public static readonly Vector2 ToiletA = new Vector2(-183, -155);

    // registration: the kiosk sits on the right of the inbound lane, a pull-off lane in front of it
    public const float RegFrom = 36, RegTo = 70;     // along CampRoad
    public const float KioskAlong = 54, HostAlong = 30;
    const float RegHalf = 1.7f, RegWiden = 2.7f;   // pull-off lane half width; how far its outer edge stands past the road edge
    // the camp host's pad: straight back from the inbound (east) side, first thing past the entrance
    public static (Vector2 a, Vector2 b) HostPad()
    {
        int i = IndexAt(Camp, HostAlong); var p = Camp.line.pts[i]; var r = Right(Dir(Camp, i));
        return (p + r * (Camp.half + 0.3f), p + r * (Camp.half + 12f));
    }
    public static Road Park => Roads[0];
    public static Road Camp => Roads[1];
    public static Road Stub => Roads[2];
    public static Road LoopA => Roads[3];
    public static Road RegLane => Roads[4];

    static Road Make(string name, Vector2[] ctrl, bool closed, float half, int paint, float lift = 0, float paintUntil = 1e9f)
    {
        var r = new Road { name = name, line = new CampsiteLayout.Line(ctrl, closed), half = half, closed = closed, paint = paint, lift = lift, paintUntil = paintUntil };
        float acc = 0; r.s.Add(0);
        for (int i = 1; i < r.line.pts.Count; i++) { acc += (r.line.pts[i] - r.line.pts[i - 1]).magnitude; r.s.Add(acc); }
        return r;
    }

    // sample i's unit direction of travel
    public static Vector2 Dir(Road r, int i)
    {
        var p = r.line.pts; int n = p.Count;
        int a = r.closed ? (i - 1 + n) % n : Mathf.Max(0, i - 1), b = r.closed ? (i + 1) % n : Mathf.Min(n - 1, i + 1);
        return (p[b] - p[a]).normalized;
    }
    public static int IndexAt(Road r, float along)
    {
        int best = 0; float bd = 1e9f;
        for (int i = 0; i < r.s.Count; i++) { float d = Mathf.Abs(r.s[i] - along); if (d < bd) { bd = d; best = i; } }
        return best;
    }
    public static Vector2 Right(Vector2 dir) => new Vector2(dir.y, -dir.x);
    public static Vector2 At(Road r, float along) => r.line.pts[IndexAt(r, along)];

    static CampsiteRoads()
    {
        var park = Make("ParkRoad", new[] { V(-262, -312), V(-235, -268), V(-195, -246), V(-140, -240), V(-60, -248), V(20, -250), V(100, -242), V(180, -236), V(250, -244), V(312, -256) }, false, 3.3f, 2, 0.02f);
        var camp = Make("CampRoad", new[] { V(-152, -243), V(-150, -222), V(-146, -204), V(-140, -186), V(-137, -170), V(-138, -156), V(-134, -140), V(-129, -128) }, false, 3.0f, 1, 0.025f, 92);   // ends at the walk-in parking (Cor 12-02: trail from there)
        var stub = Make("LoopStub", new[] { V(-136, -156), V(-150, -152) }, false, 3.0f, 0, 0.025f);
        var loop = Make("LoopA", new[] { V(-150, -150), V(-152, -128), V(-166, -114), V(-188, -112), V(-208, -122), V(-218, -144), V(-216, -170), V(-202, -190), V(-180, -198), V(-160, -190), V(-151, -172) }, true, 2.0f, 0, 0.03f);
        // registration pull-off: a lane beside the inbound (east) side, tapering in and out
        var reg = new List<Vector2>();
        // (12-02 Cor: "the road widens unnaturally": the lane used to start 1.1 m proud of the edge; now its outer edge
        // leaves the road edge at zero and tapers out over 14 m, like a real pull-off)
        for (float a = RegFrom; a <= RegTo + 0.01f; a += 2)
        {
            int i = IndexAt(camp, a); float t = Mathf.Min(Mathf.InverseLerp(RegFrom, RegFrom + 14, a), Mathf.InverseLerp(RegTo, RegTo - 14, a));
            reg.Add(camp.line.pts[i] + Right(Dir(camp, i)) * (camp.half + RegWiden * Mathf.SmoothStep(0, 1, t) - RegHalf));
        }
        // it lies just under the campground road (whose strip keeps its centre line and drops its right-hand dirt edge
        // where the lane carries the pavement on: CampsiteRoadBuild.Strip)
        var regLane = Make("RegLane", reg.ToArray(), false, RegHalf, 0, 0.015f);
        Roads = new[] { park, camp, stub, loop, regLane };
        BuildSites();
        BuildKeeps();
        BuildJunctions();
        BuildGrid();
    }
    static Vector2 V(float x, float z) => new Vector2(x, z);

    // back-in sites off the one-way loop: pads angled against the flow, living area (table, fire ring, tent pad)
    // beside the pad on the side the car came from; outer sites every 17 m, a few inner ones, the vault toilet central
    static void BuildSites()
    {
        var loop = LoopA; float L = loop.Length;
        var cands = new List<(float d, int side)>();
        for (float d = 14; d < L - 10; d += 17) cands.Add((d, 1));
        for (float d = 30; d < L - 10; d += 34) cands.Add((d, -1));
        var others = new[] { Park, Camp, Stub };
        float OtherDist(Vector2 q) { float m = 99; foreach (var r in others) m = Mathf.Min(m, r.line.Dist(q.x, q.y)); return m; }
        foreach (var (d, side) in cands)
        {
            int i = IndexAt(loop, d); var p = loop.line.pts[i]; var t = Dir(loop, i);
            var sd = Right(t) * side; var dv = (sd * 0.8f - t * 0.6f).normalized;
            var a = p + dv * 1.5f; var b = p + dv * 13f;
            var q = new Vector2(-dv.y, dv.x); if (Vector2.Dot(q, t) < 0) q = -q;
            var c = p + dv * 8 + q * 5.5f;
            bool ok = CampsiteLayout.River.Dist(c.x, c.y) > 26 && CampsiteLayout.Trail.Dist(c.x, c.y) > 12 && OtherDist(c) > 12 && OtherDist(b) > 8
                      && loop.line.Dist(c.x, c.y) > 6 && loop.line.Dist(b.x, b.y) > 6;
            foreach (var o in Sites) if ((o.centre - c).magnitude < 13 || (o.padB - b).magnitude < 9) ok = false;
            if (side < 0 && (c - ToiletA).magnitude < 12) ok = false;
            if (ok) Sites.Add(new Site { roadPt = p, travel = t, padA = a, padB = b, padDir = dv, centre = c, tentPad = c + (c - p).normalized * 4.2f, side = side, along = d });
        }
        Sites.Sort((x, y) => x.along.CompareTo(y.along));   // numbered in driving order
        for (int k = 0; k < Sites.Count; k++) Sites[k].name = "A" + (k + 1);
    }

    // ---- one grid over every sample of every road, pad and area: signed distance to the nearest edge --------
    struct Sample { public Vector2 p; public float half; public int kind; }   // kind: road index, 10 pad, 11 site area, 12 turnaround / junction fillet, 13 toilet
    static readonly List<Sample> samples = new List<Sample>();
    static readonly Dictionary<(int, int), List<int>> grid = new Dictionary<(int, int), List<int>>();
    const float Cell = 10;
    static float[] gradeH;

    static void Add(Vector2 p, float half, int kind)
    {
        samples.Add(new Sample { p = p, half = half, kind = kind });
        var key = ((int)Mathf.Floor(p.x / Cell), (int)Mathf.Floor(p.y / Cell));
        if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<int>();
        l.Add(samples.Count - 1);
    }
    static void BuildGrid()
    {
        for (int r = 0; r < Roads.Length; r++) foreach (var p in Roads[r].line.pts) Add(p, Roads[r].half, r);
        foreach (var s in Sites)
        {
            int n = Mathf.CeilToInt((s.padB - s.padA).magnitude);
            for (int k = 0; k <= n; k++) Add(Vector2.Lerp(s.padA, s.padB, k / (float)n), 2.2f, 10);
            Add(s.centre, 5.0f, 11);
            Add(s.tentPad, 2.8f, 11);
        }
        Add(Turnaround, TurnaroundR, 12);
        // the curb-return fillets the junction patches add beyond the plain roads (so the terrain dips under them,
        // and plants, lamps and buildings keep off them as off any pavement): discs that stay inside the fillet
        foreach (var j in Junctions)
            for (int iz = 0; iz < j.nz; iz += 4) for (int ix = 0; ix < j.nx; ix += 4)
            {
                int k = iz * j.nx + ix; var p = new Vector2(j.x0 + ix * j.step, j.z0 + iz * j.step);
                if (j.F[k] < -0.15f && j.U[k] > 0.15f && (p - j.c).magnitude < j.cap) Add(p, -j.F[k], 12);
            }
        var (ha, hb) = HostPad();
        for (int k = 0; k <= 12; k++) Add(Vector2.Lerp(ha, hb, k / 12f), 2.4f, 10);
        Add(hb + (hb - ha).normalized * 1.5f, 5f, 11);   // the host's table and fire ring
        Add(ToiletA, 4f, 13);
    }

    // ---- junctions and the turnaround (12-02, replacing round discs that bulged past the roads and a turnaround the road
    // ran straight into): the plain union of the roads meeting there (and the turnaround circle), closed by a disc of
    // radius rf (dilate, then erode). Every inside corner gets a curb-return fillet of about rf; straight and outside
    // edges stay where they were. Sampled on a 0.25 m grid: F < 0 inside, -F ~ metres to the paved edge. The patch mesh
    // (CampsiteRoadBuild) lies just under the road strips, so it only shows in the fillets and the turnaround, and the
    // strips drop their dirt edge and white edge line where the patch carries the pavement on past them.
    public class Junction
    {
        public string name; public Vector2 c; public float cap, rf, lift; public int[] roads; public bool circle;
        public float x0, z0, step; public int nx, nz;
        public float[] F, U;   // closed field, plain union field
        public float At(float[] a, float x, float z)
        {
            float fx = (x - x0) / step, fz = (z - z0) / step;
            int ix = Mathf.FloorToInt(fx), iz = Mathf.FloorToInt(fz);
            if (ix < 0 || iz < 0 || ix >= nx - 1 || iz >= nz - 1) return 99;
            float tx = fx - ix, tz = fz - iz; int k = iz * nx + ix;
            return Mathf.Lerp(Mathf.Lerp(a[k], a[k + 1], tx), Mathf.Lerp(a[k + nx], a[k + nx + 1], tx), tz);
        }
        public List<(Vector2 p, float half)> near = new List<(Vector2, float)>();   // the roads' samples that count here
        // the plain union: the roads (without the bits of a side road inside the road it joins, whose round end would
        // poke out of the far side) and the turnaround circle
        public float Union(float x, float z)
        {
            float m = 99; var q = new Vector2(x, z);
            foreach (var (p, h) in near) m = Mathf.Min(m, (p - q).magnitude - h);
            if (circle) m = Mathf.Min(m, (q - c).magnitude - TurnaroundR);
            return m;
        }
        // the patch: the closed field, cut off at the cap circle and left out under the road strips (0.3 m in from their
        // edges, and wholly where a strip's own edge and skirt are the paved edge, i.e. not in a fillet)
        public float Patch(float x, float z, out bool real)
        {
            float f = At(F, x, z), u = At(U, x, z), cut = (new Vector2(x, z) - c).magnitude - cap, hole = -99;
            foreach (int r in roads)
            {
                float d = Roads[r].line.Dist(x, z, out int i) - Roads[r].half;
                if (i < 0 || !KeptInside(r, i)) continue;
                hole = Mathf.Max(hole, -(d + 0.3f));
                if (f > u - 0.1f) hole = Mathf.Max(hole, 0.6f - d);
            }
            float g = Mathf.Max(f, Mathf.Max(cut, hole));
            real = f >= cut - 1e-4f && f >= hole - 1e-4f;   // the paved edge itself (gets a skirt), not a cut
            return g;
        }
    }
    public static readonly List<Junction> Junctions = new List<Junction>();

    // which samples of each road get a strip: a road stops where it runs into the road it joins (campground road at the
    // park road, the stub at both ends), and the campground road stops at the turnaround's rim
    static bool[][] keeps, joins;   // joins: only the road-into-road trims (used for the junctions' plain union)
    public static bool Keeps(int r, int i) => keeps[r][i];
    static void BuildKeeps()
    {
        var trim = new Dictionary<int, int[]> { { 1, new[] { 0 } }, { 2, new[] { 1, 3 } } };
        keeps = new bool[Roads.Length][]; joins = new bool[Roads.Length][];
        for (int r = 0; r < Roads.Length; r++)
        {
            var pts = Roads[r].line.pts; keeps[r] = new bool[pts.Count]; joins[r] = new bool[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                bool k = true;
                if (trim.TryGetValue(r, out var ts))
                    foreach (int t in ts) if (Roads[t].line.Dist(pts[i].x, pts[i].y) < Roads[t].half - 0.2f) k = false;
                joins[r][i] = k;
                // the campground road's strip stops 3 m short of the turnaround's rim, before the curb returns: the patch
                // carries on from there, its dirt edge following the road edge round into the circle
                if (r == 1 && (pts[i] - Turnaround).magnitude < TurnaroundR + 3f) k = false;
                keeps[r][i] = k;
            }
        }
    }
    // a kept sample with kept neighbours: its strip surely covers it (a strip's end row is left to the patch)
    static bool KeptInside(int r, int i)
    {
        var k = keeps[r]; int n = k.Length; bool cl = Roads[r].closed;
        int a = cl ? (i - 1 + n) % n : i - 1, b = cl ? (i + 1) % n : i + 1;
        return k[i] && (a < 0 || k[a]) && (b >= n || k[b]);
    }

    static void BuildJunctions()
    {
        var camp = Camp; int ji = 0; float bd = 1e9f;
        for (int i = 0; i < 20; i++) { float d = Park.line.Dist(camp.line.pts[i].x, camp.line.pts[i].y); if (d < bd) { bd = d; ji = i; } }
        Junctions.Add(MakeJunction("junction_park", camp.line.pts[ji], 13f, 5f, new[] { 0, 1 }, false, 0f));
        Junctions.Add(MakeJunction("junction_stub", Stub.line.pts[0], 11f, 4f, new[] { 1, 2 }, false, 0.003f));
        Junctions.Add(MakeJunction("junction_loop", Stub.line.pts[Stub.line.pts.Count - 1], 9f, 3.5f, new[] { 2, 3 }, false, 0.006f));
        Junctions.Add(MakeJunction("turnaround", Turnaround, TurnaroundR + 8f, 5f, new[] { 1 }, true, 0f));
    }

    static Junction MakeJunction(string name, Vector2 c, float cap, float rf, int[] roads, bool circle, float lift)
    {
        var j = new Junction { name = name, c = c, cap = cap, rf = rf, roads = roads, circle = circle, lift = lift, step = 0.25f };
        float win = cap + rf + 4.5f;
        j.x0 = c.x - win; j.z0 = c.y - win; j.nx = j.nz = Mathf.CeilToInt(2 * win / j.step) + 1;
        foreach (int r in roads)
            for (int i = 0; i < Roads[r].line.pts.Count; i++)
                if (joins[r][i] && (Roads[r].line.pts[i] - c).magnitude < win * 1.5f + 4) j.near.Add((Roads[r].line.pts[i], Roads[r].half));
        int N = j.nx * j.nz; j.U = new float[N]; j.F = new float[N];
        for (int iz = 0; iz < j.nz; iz++) for (int ix = 0; ix < j.nx; ix++) j.U[iz * j.nx + ix] = j.Union(j.x0 + ix * j.step, j.z0 + iz * j.step);
        // the dilated region D = {U < rf}; its boundary as points (interpolated along grid edges)
        var bnd = new List<Vector2>();
        for (int iz = 0; iz < j.nz; iz++) for (int ix = 0; ix < j.nx; ix++)
        {
            int k = iz * j.nx + ix; var p = new Vector2(j.x0 + ix * j.step, j.z0 + iz * j.step);
            if (ix + 1 < j.nx && (j.U[k] < rf) != (j.U[k + 1] < rf)) bnd.Add(p + new Vector2(j.step * (rf - j.U[k]) / (j.U[k + 1] - j.U[k]), 0));
            if (iz + 1 < j.nz && (j.U[k] < rf) != (j.U[k + j.nx] < rf)) bnd.Add(p + new Vector2(0, j.step * (rf - j.U[k]) / (j.U[k + j.nx] - j.U[k])));
        }
        // eroded by rf: F = rf - (distance to the outside of D); outside D, F = U (>= rf)
        for (int iz = 0; iz < j.nz; iz++) for (int ix = 0; ix < j.nx; ix++)
        {
            int k = iz * j.nx + ix; var p = new Vector2(j.x0 + ix * j.step, j.z0 + iz * j.step);
            if (j.U[k] >= rf || (p - c).magnitude > cap + 1.5f) { j.F[k] = Mathf.Max(j.U[k], 0.5f); continue; }
            float best = 1e9f;
            foreach (var b in bnd) { float d = (b - p).sqrMagnitude; if (d < best) best = d; }
            j.F[k] = rf - Mathf.Sqrt(best);
        }
        return j;
    }

    // the most a junction patch carries the pavement at (x, z): < 0 on a patch (99 away from every junction)
    public static float JunctionField(float x, float z)
    {
        float m = 99;
        foreach (var j in Junctions) m = Mathf.Min(m, Mathf.Max(j.At(j.F, x, z), (new Vector2(x, z) - j.c).magnitude - j.cap));
        return m;
    }

    // metres to the nearest edge of the pavement only (roads, the turnaround, junction fillets), negative on it;
    // pads, site areas and the toilet don't count. 99 when nothing is within ~20 m.
    public static float PavedEdge(float x, float z)
    {
        int gx = (int)Mathf.Floor(x / Cell), gz = (int)Mathf.Floor(z / Cell);
        float best = 99; var q = new Vector2(x, z);
        for (int a = -2; a <= 2; a++) for (int b = -2; b <= 2; b++)
            if (grid.TryGetValue((gx + a, gz + b), out var l))
                foreach (int i in l) { var s = samples[i]; if (s.kind >= 10 && s.kind != 12) continue; float d = (s.p - q).magnitude - s.half; if (d < best) best = d; }
        return best;
    }

    // signed metres to the nearest road / pad / area edge (negative inside); 99 when nothing within ~20 m
    public static float Edge(float x, float z) => Edge(x, z, out _);
    public static float Edge(float x, float z, out int nearest)
    {
        int gx = (int)Mathf.Floor(x / Cell), gz = (int)Mathf.Floor(z / Cell);
        float best = 99; nearest = -1; var q = new Vector2(x, z);
        for (int a = -2; a <= 2; a++) for (int b = -2; b <= 2; b++)
            if (grid.TryGetValue((gx + a, gz + b), out var l))
                foreach (int i in l) { var s = samples[i]; float d = (s.p - q).magnitude - s.half; if (d < best) { best = d; nearest = i; } }
        return best;
    }
    public static bool IsPavement(int nearest) => nearest >= 0 && (samples[nearest].kind < 10 || samples[nearest].kind == 12);

    // grade: every sample sits at the ground averaged over a 14 m disc, so the road climbs gently and
    // crossings and junctions meet at one height. groundNoRoad = the ground before road grading.
    public static float GradeAt(int nearest, System.Func<float, float, float> groundNoRoad)
    {
        if (gradeH == null)
        {
            var h = new float[samples.Count];
            for (int i = 0; i < samples.Count; i++)
            {
                var p = samples[i].p; float sum = 0; int n = 0;
                for (int r = 0; r <= 2; r++)
                {
                    int k = r == 0 ? 1 : 8 * r;
                    for (int j = 0; j < k; j++) { float ang = j * Mathf.PI * 2 / k; sum += groundNoRoad(p.x + Mathf.Cos(ang) * r * 7, p.y + Mathf.Sin(ang) * r * 7); n++; }
                }
                h[i] = sum / n;
            }
            gradeH = h;
        }
        return gradeH[nearest];
    }
    // the graded surface height at a point on or near the network (no terrain dip under pavement)
    // blended over the samples whose edge is within 6 m, so it is smooth along a road and across junctions
    public static float SurfaceY(float x, float z, System.Func<float, float, float> groundNoRoad)
    {
        Edge(x, z, out int i0);
        if (i0 < 0) return groundNoRoad(x, z);
        GradeAt(i0, groundNoRoad);
        int gx = (int)Mathf.Floor(x / Cell), gz = (int)Mathf.Floor(z / Cell);
        float sw = 0, sh = 0; var q = new Vector2(x, z);
        for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++)
            if (grid.TryGetValue((gx + a, gz + b), out var l))
                foreach (int i in l)
                {
                    var s = samples[i]; float d = Mathf.Max(0, (s.p - q).magnitude - s.half);
                    if (d > 6) continue;
                    float w = 1f / Mathf.Pow(d + 1f, 4); sw += w; sh += w * gradeH[i];
                }
        return sw > 0 ? sh / sw : gradeH[i0];
    }
}
