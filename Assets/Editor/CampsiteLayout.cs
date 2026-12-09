using System.Collections.Generic;
using UnityEngine;

// Cor's sketch (2026-11-29) as world coordinates, metres, x east / z north. Sketch pixels were mapped with
// x = (px - 1090) * 0.35, z = (780 - py) * 0.35. A figure-eight trail: the west loop crosses the river twice
// (two bridges) and holds the camp and the big tree; the east loop rings the lake inside the fog zone.
public static class CampsiteLayout
{
    // a polyline sampled every ~1 m, with a coarse grid for "distance up to maxD" queries
    public class Line
    {
        public readonly List<Vector2> pts = new List<Vector2>();
        readonly Dictionary<(int, int), List<int>> grid = new Dictionary<(int, int), List<int>>();
        const float Cell = 10;
        readonly bool closed;
        public Line(IList<Vector2> ctrl, bool closed, float step = 1f)
        {
            this.closed = closed;
            int n = ctrl.Count, segs = closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                Vector2 p0 = ctrl[closed ? (i - 1 + n) % n : Mathf.Max(i - 1, 0)], p1 = ctrl[i], p2 = ctrl[(i + 1) % n], p3 = ctrl[closed ? (i + 2) % n : Mathf.Min(i + 2, n - 1)];
                int k = Mathf.Max(2, Mathf.CeilToInt((p2 - p1).magnitude / step));
                for (int s = 0; s < k; s++) pts.Add(CatmullRom(p0, p1, p2, p3, s / (float)k));
            }
            if (!closed) pts.Add(ctrl[n - 1]);
            for (int i = 0; i < pts.Count; i++)
            {
                var key = ((int)Mathf.Floor(pts[i].x / Cell), (int)Mathf.Floor(pts[i].y / Cell));
                if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<int>();
                l.Add(i);
            }
        }
        static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3);
        }
        // distance to the nearest sample (exact enough at 1 m spacing); 99 when farther than ~20 m
        public float Dist(float x, float z) => Dist(x, z, out _);
        public float Dist(float x, float z, out int nearest)
        {
            int gx = (int)Mathf.Floor(x / Cell), gz = (int)Mathf.Floor(z / Cell);
            float best = 99 * 99; nearest = -1; var p = new Vector2(x, z);
            for (int a = -2; a <= 2; a++) for (int b = -2; b <= 2; b++)
                if (grid.TryGetValue((gx + a, gz + b), out var l))
                    foreach (int i in l) { float d = (pts[i] - p).sqrMagnitude; if (d < best) { best = d; nearest = i; } }
            return Mathf.Sqrt(best);
        }
        // exact distance to the polyline (its segments), not just to the nearest 1 m sample: Dist() is up to ~0.5 m
        // too long between samples, which is fine for clearings but turned the 0.6 m trail rut into a row of dots
        public float SegDist(float x, float z)
        {
            float d0 = Dist(x, z, out int i); if (i < 0) return d0;
            var p = new Vector2(x, z); int n = pts.Count; float best = d0;
            foreach (int j in new[] { i - 1, i })
            {
                int a = j, b = j + 1;
                if (closed) { a = (a + n) % n; b = (b + n) % n; } else if (a < 0 || b >= n) continue;
                var ab = pts[b] - pts[a]; float t = Mathf.Clamp01(Vector2.Dot(p - pts[a], ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
                best = Mathf.Min(best, (pts[a] + ab * t - p).magnitude);
            }
            return best;
        }
    }

    public static readonly Vector2 Camp = new Vector2(-84, -7);
    public static readonly Vector2 BigTree = new Vector2(-190, 64);
    public static readonly Vector2 LakeCenter = new Vector2(152, -17);
    public static readonly Vector2 LakeRadius = new Vector2(86, 80); // the old ellipse: now only a frame for the viewpoint and dock (the outline is LakeDist)
    // fog zone: east of the line A-B (fully foggy 45 m past it)
    public static readonly Vector2 FogA = new Vector2(144, 150), FogB = new Vector2(-49, -178);
    public const float RiverHalfWidth = 5f;
    // the green-light dock and its cabin. Cor 12-02 (comment on the lake top-down): at the east tip of the lake, the light
    // seen from the other side. The shore there is ~(251,6); the dock runs west out of the narrow east cove (shore normal
    // ~(-0.98,-0.22)) and the lake_shore viewpoint on the west shore looks ~180 m along the lake's long axis at it, all
    // over water. The loop trail wades through the lake ~25 m west of the dock's end. (Before: the north-west bay, then
    // (114,-73) on the south-west arm, away from the trail per #23.) Lights (CampLightsSetup.GreenLight) and Buildings
    // (CampBuildings PierCabin) read it.
    public static readonly Vector2 GreenDockShore = new Vector2(252, 6);

    public static readonly Line River = new Line(new[] {
        new Vector2(-330, -300), new Vector2(-266, -175), new Vector2(-235, -112), new Vector2(-200, -70), new Vector2(-172, -24),
        new Vector2(-144, 21), new Vector2(-109, 77), new Vector2(-74, 116), new Vector2(-32, 151), new Vector2(10, 179),
        new Vector2(50, 206), new Vector2(95, 236), new Vector2(140, 266), new Vector2(200, 320) }, false);

    public static readonly Line Trail = new Line(new[] {
        new Vector2(-56, 49), new Vector2(-80, 75), new Vector2(-112, 91), new Vector2(-154, 102), new Vector2(-200, 102),
        new Vector2(-231, 88), new Vector2(-249, 56), new Vector2(-256, 7), new Vector2(-245, -35), new Vector2(-228, -63),
        new Vector2(-205, -79), new Vector2(-182, -84), new Vector2(-137, -81), new Vector2(-91, -67), new Vector2(-56, -39),
        new Vector2(-32, 0), new Vector2(-4, 35), new Vector2(39, 67), new Vector2(91, 81), new Vector2(144, 74),
        new Vector2(186, 49), new Vector2(210, 7), new Vector2(207, -42), new Vector2(179, -84), new Vector2(126, -112),
        new Vector2(74, -109), new Vector2(21, -77), new Vector2(-11, -35), new Vector2(-32, 0) }, true);

    // short side trail from the camp to the loop (the sketch has the camp just inside the west loop)
    public static readonly Line Spur = new Line(new[] { Camp, new Vector2(-66, -18), new Vector2(-50, -30) }, false);

    // The lake's outline (Cor 12-02: less circular, an irregular PNW lake with bays, points and varied banks): a smooth
    // union of overlapping ellipses (the main basin, bays and arms), land points pressed in as capsules, and long low
    // waves along the whole shore. LakeE = 1 + signed metres from that outline / LakeScale, so it reads like the old
    // ellipse's e (LakeCenter/LakeRadius, still the basin's rough frame): under ~0.98 water, 1.06 about 5 m up the bank,
    // 1.35 where the terrain carve ends, 2.4 the end of the basin's dip. The green-light dock's old shore (~117,54; moved 12-02, see GreenDockShore), the
    // lake_shore viewpoint ~13 m back from the west shore and its view across to the dock were checked against it.
    public const float LakeScale = 83f;
    // centre x, z, radius along / across, rotation (degrees, counter-clockwise from east)
    static readonly float[] LakeBlobs = {
        160, -14, 76, 57, 25,    // main basin, long axis north-east
        112, 28, 36, 24, 35,     // north-west bay (the green-light dock)
        94, -4, 22, 17, 10,      // west lobe in front of the viewpoint
        106, -62, 38, 14, 38,    // long south-west arm
        232, 8, 22, 15, -10,     // east cove
        192, -74, 30, 15, -50,   // south-east arm
        170, 50, 16, 10, 10,     // small north cove
    };
    // land points: capsule from a to b with a radius
    static readonly float[] LakePoints = {
        152, -108, 147, -66, 10, // the point between the two southern arms
        246, -38, 222, -30, 6,   // east point
    };
    // wavenumber, direction (radians), amplitude (m), phase
    static readonly float[] LakeWaves = { 0.061f, 0.8f, 4.0f, 1.7f, 0.113f, 2.9f, 2.5f, 4.1f, 0.187f, 4.4f, 0.8f, 0.6f, 0.29f, 1.3f, 0.5f, 2.9f };
    static readonly float[] LakeRot = BlobRot();
    static float[] BlobRot()
    {
        var r = new float[LakeBlobs.Length / 5 * 2];
        for (int i = 0; i < r.Length / 2; i++) { float a = LakeBlobs[i * 5 + 4] * Mathf.Deg2Rad; r[i * 2] = Mathf.Cos(a); r[i * 2 + 1] = Mathf.Sin(a); }
        return r;
    }

    // signed metres from the lake's outline (negative over the water)
    public static float LakeDist(float x, float z)
    {
        float d = 0;
        for (int i = 0; i < LakeBlobs.Length / 5; i++)
        {
            int b = i * 5; float c = LakeRot[i * 2], s = LakeRot[i * 2 + 1];
            float dx = x - LakeBlobs[b], dz = z - LakeBlobs[b + 1];
            float u = (dx * c + dz * s) / LakeBlobs[b + 2], v = (-dx * s + dz * c) / LakeBlobs[b + 3];
            float r = Mathf.Max(Mathf.Sqrt(u * u + v * v), 1e-4f);
            float di = Mathf.Sqrt(dx * dx + dz * dz) * (1 - 1 / r);   // exact for a circle, close for these ellipses
            d = i == 0 ? di : SMin(d, di, 14f);
        }
        for (int b = 0; b < LakePoints.Length; b += 5)
        {
            float ax = LakePoints[b], az = LakePoints[b + 1], bx = LakePoints[b + 2] - ax, bz = LakePoints[b + 3] - az, px = x - ax, pz = z - az;
            float h = Mathf.Clamp01((px * bx + pz * bz) / (bx * bx + bz * bz));
            float dc = Mathf.Sqrt((px - bx * h) * (px - bx * h) + (pz - bz * h) * (pz - bz * h)) - LakePoints[b + 4];
            d = -SMin(-d, dc, 6f);                                   // smooth max: the point is land
        }
        for (int w = 0; w < LakeWaves.Length; w += 4)
            d += LakeWaves[w + 2] * Mathf.Sin(LakeWaves[w] * (x * Mathf.Cos(LakeWaves[w + 1]) + z * Mathf.Sin(LakeWaves[w + 1])) + LakeWaves[w + 3]);
        return d;
    }
    static float SMin(float a, float b, float k)
    {
        float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
        return b + (a - b) * h - k * h * (1 - h);
    }

    public static float LakeE(float x, float z) => 1 + LakeDist(x, z) / LakeScale;

    // how steeply the ground rises out of the lake (metres per unit of LakeE; the old bank was 14 all round):
    // gentle gravel shallows on some stretches, steep banks on others, varying slowly along the shore
    public static float LakeBank(float x, float z) => 9f + 13f * (0.5f + 0.5f * Mathf.Sin(x * 0.035f + 1.2f) * Mathf.Cos(z * 0.03f - 0.4f));

    // signed metres east of the fog line
    public static float FogSide(float x, float z)
    {
        Vector2 d = (FogB - FogA).normalized; Vector2 n = new Vector2(-d.y, d.x); // points east for this A->B
        return Vector2.Dot(new Vector2(x, z) - FogA, n);
    }

    // roads, pads and paved/gravel areas count as "trail" for clearing and paint (trees, props and plants keep off them)
    public static float TrailDist(float x, float z) => Mathf.Min(Mathf.Min(Trail.Dist(x, z), Spur.Dist(x, z)), Mathf.Min(Footpath.Dist(x, z), Mathf.Max(0, CampsiteRoads.Edge(x, z))));

    // walk-in path from the campground road's parking turnaround to the camp
    // Cor 12-02: the way up to the walk-in camp is a trail, not a road. The campground road now ends at the walk-in
    // parking (CampsiteRoads.Turnaround, just past the Loop A turn) and this path climbs from it along the old road's
    // line, crosses the loop trail and reaches the camp (~110 m). It starts inside the turnaround: the trailhead is
    // where it leaves the pavement.
    public static readonly Line Footpath = new Line(new[] { new Vector2(-127, -122), new Vector2(-121, -112), new Vector2(-117, -100), new Vector2(-112, -86),
        new Vector2(-106, -68), new Vector2(-101, -50), new Vector2(-97, -33), new Vector2(-93, -22), new Vector2(-89, -15) }, false);
    public static float CampDist(float x, float z) => (new Vector2(x, z) - Camp).magnitude;
    public static float BigTreeDist(float x, float z) => (new Vector2(x, z) - BigTree).magnitude;

    // where the trail crosses the river: (centre on the river, unit direction along the trail)
    public static List<(Vector2 pos, Vector2 dir)> Bridges()
    {
        var res = new List<(Vector2, Vector2)>();
        var t = Trail.pts; bool inside = false; int enter = 0;
        for (int i = 0; i < t.Count; i++)
        {
            bool now = River.Dist(t[i].x, t[i].y) < RiverHalfWidth + 1;
            if (now && !inside) enter = i;
            if (!now && inside)
            {
                var a = t[Mathf.Max(0, enter - 3)]; var b = t[Mathf.Min(t.Count - 1, i + 2)];
                res.Add(((a + b) / 2, (b - a).normalized));
            }
            inside = now;
        }
        return res;
    }
}
