using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.Udon;

// Cooks by itself in Play mode: takes things the way a hand does (OnPickup, moves them, OnDrop) and writes down what the
// scripts made of it. Run("cuts") and so on; the log and pictures go to CookLabTest.Out.
public static class CookLabTest
{
    public static string Out = "Temp/"; static readonly List<IEnumerator> stack = new List<IEnumerator>(); static float until; static StringBuilder log = new StringBuilder(); public static bool Busy => stack.Count > 0; static string name_;
    public static string Run(string what) { if (!Application.isPlaying) return "not playing"; Application.runInBackground = true; log.Clear(); stack.Clear(); control.Clear(); name_ = what; until = 0; stack.Add((IEnumerator)typeof(CookLabTest).GetMethod("T_" + what).Invoke(null, null)); EditorApplication.update -= Step; EditorApplication.update += Step; return "running " + what; }
    static void Step()
    {
        if (!Application.isPlaying) { stack.Clear(); EditorApplication.update -= Step; return; } if (Time.frameCount == lastFrame) return; lastFrame = Time.frameCount; Control(); if (Time.time < until) return;
        try { while (stack.Count > 0) { var e = stack[stack.Count - 1]; if (!e.MoveNext()) { stack.RemoveAt(stack.Count - 1); continue; } if (e.Current is IEnumerator q) { stack.Add(q); continue; } if (e.Current is float f) until = Time.time + f; return; } }
        catch (System.Exception x) { log.AppendLine("TEST BROKE " + x); stack.Clear(); }
        EditorApplication.update -= Step; log.AppendLine("done " + name_); File.WriteAllText(Out + "test_" + name_ + ".txt", log.ToString());
    }
    // plain work of the same length as a packing frame, timed the same way: what it goes over by is the machine, not the packer
    static readonly List<float> control = new List<float>(); static float junk; static readonly System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
    static void Control() { sw.Restart(); double t = 0; while (t < .5) { for (int i = 0; i < 400; i++) junk += Mathf.Sin(junk + i); t = sw.Elapsed.TotalMilliseconds; } control.Add((float)t);
        // which packing frames run long, and whether the garbage collector ran in them
        if (pk_ == null) pk_ = Object.FindObjectOfType<LabPacker>(); int f = I(pk_, "frames"), gc = System.GC.CollectionCount(0); if (f != lastPack) { var ms = (float[])V(pk_, "frameMs"); for (int j = lastPack + 1; j <= f; j++) if (ms[j & 2047] > 1) L($"LONG packing frame {j}: {ms[j & 2047]:F2} ms, now at stage {I(pk_, "lastStage")}, collections since the last look {gc - lastGc}"); } lastPack = f; lastGc = gc; }
    static LabPacker pk_; static int lastPack, lastGc;
    static int lastFrame;
    static void L(string s) { log.AppendLine($"{Time.time:F1} {s}"); }

    // ---- hands ----
    static UdonBehaviour[] Us(Component g) => g.GetComponents<UdonBehaviour>();
    static void Ev(Component g, string e) { foreach (var u in Us(g)) u.SendCustomEvent(e); }
    static object V(UdonSharp.UdonSharpBehaviour b, string n) => UdonSharpEditorUtility.GetBackingUdonBehaviour(b).GetProgramVariable(n);
    static int I(UdonSharp.UdonSharpBehaviour b, string n) => (int)V(b, n); static float F(UdonSharp.UdonSharpBehaviour b, string n) => (float)V(b, n);
    static readonly HashSet<Transform> kine = new HashSet<Transform>();
    static void Take(Component c) { Ev(c, "_onPickup"); var r = c.GetComponent<Rigidbody>(); r.isKinematic = true; }
    static void Let(Component c, bool phys) { if (phys) c.GetComponent<Rigidbody>().isKinematic = false; Ev(c, "_onDrop"); }
    static void Use(Component c) { Ev(c, "_onPickupUseDown"); Ev(c, "_onPickupUseUp"); }
    static IEnumerator Move(Transform t, Vector3 p, Quaternion q, float s) { Vector3 a = t.position; var b = t.rotation; float t0 = Time.time; while (true) { float k = Mathf.Clamp01((Time.time - t0) / s), e = k * k * (3 - 2 * k); t.SetPositionAndRotation(Vector3.Lerp(a, p, e), Quaternion.Slerp(b, q, e)); if (k >= 1) break; yield return null; } }
    static LabFood[] Foods(string kind) => Object.FindObjectsOfType<LabFood>().Where(f => f.name.StartsWith(kind + " ")).OrderBy(f => f.name).ToArray();
    static LabDish D(string n) => GameObject.Find(n).GetComponent<LabDish>(); static LabUtensil T(string n) => GameObject.Find(n).GetComponent<LabUtensil>(); static LabBottle B(string n) => GameObject.Find(n).GetComponent<LabBottle>();
    static string S(LabFood f) => $"{f.name}: x{I(f, "cutX")} z{I(f, "cutZ")} dish {I(f, "dish")} pile {V(f, "pile")} cook {F(f, "cook"):F2} gone {I(f, "gone")} sauce {I(f, "sauceA")} hidden {V(f, "hidden")} bn {I(f, "bN")} mesh {f.filter.sharedMesh?.name} at {f.transform.position}";
    static IEnumerator Put(LabFood f, Vector3 at, float yaw = 0) { Take(f); yield return Move(f.transform, at + Vector3.up * .06f, Quaternion.Euler(0, yaw, 0), .12f); yield return Move(f.transform, at, Quaternion.Euler(0, yaw, 0), .06f); Let(f, true); yield return .1f; }
    static Vector3 Over(LabDish d, float x, float y, float z) => d.anchor.TransformPoint(new Vector3(x, y, z));
    // knife: edge down, blade along dir, its middle over p
    static IEnumerator Chop(LabKnife k, Vector3 p, Vector3 dir, float low)
    {
        var q = Quaternion.LookRotation(Vector3.down, Vector3.Cross(Vector3.down, -dir)); Vector3 mid = Quaternion.Inverse(k.transform.rotation) * ((k.heel.position + k.point.position) * .5f - k.transform.position);
        Vector3 hi = p + Vector3.up * .13f - q * mid, lo = new Vector3(p.x, low, p.z) - q * mid; yield return Move(k.transform, hi, q, .1f); yield return Move(k.transform, lo, q, .06f); yield return Move(k.transform, hi, q, .07f);
    }
    // cut a food on the board into pieces, all the way
    static IEnumerator CutUp(LabKnife k, LabFood f, bool fine)
    {
        var kd = f.kind; var t = f.transform; float low = t.position.y - kd.bodyHalf.y * .7f; int n0 = I(f, "cutX"); var pl = kd.flatCut ? new[] { 0f } : kd.planeX; for (int i = 0; i < pl.Length; i++) yield return Chop(k, t.TransformPoint(new Vector3(pl[i] + .003f, 0, 0)), t.forward, low);
        if (!fine) yield break; if (kd.hasLoose) { if (!kd.falls) for (int i = 0; i <= kd.planeX.Length; i++) yield return Chop(k, t.TransformPoint(new Vector3(((i == 0 ? -kd.bodyHalf.x : kd.planeX[i - 1]) + (i == kd.planeX.Length ? kd.bodyHalf.x : kd.planeX[i])) * .5f, 0, 0)), t.forward, low); }
        else for (int i = 0; i < kd.planeZ.Length; i++) yield return Chop(k, t.TransformPoint(new Vector3(0, 0, kd.planeZ[i])), t.right, low);
    }
    static IEnumerator Tip(LabDish from, LabDish to, float seconds) { var t = from.transform; Vector3 p0 = t.position; var q0 = t.rotation; Take(from); var c = to.anchor.position; var side = Vector3.Cross(Vector3.up, (c - p0).normalized).normalized; if (side.sqrMagnitude < .1f) side = Vector3.right; var dir = Vector3.Cross(side, Vector3.up); float r = from.packs ? from.radius : from.half.x; var level = Quaternion.LookRotation(Vector3.Cross(dir, Vector3.up), Vector3.up); Vector3 up = c + Vector3.up * .2f - dir * r; yield return Move(t, up, level, .3f); yield return Move(t, up + Vector3.up * .06f, Quaternion.AngleAxis(68, side) * level, .3f); yield return seconds; yield return Move(t, up, level, .2f); yield return Move(t, p0, q0, .3f); Let(from, false); yield return .1f; }
    static IEnumerator Pour(LabBottle b, LabDish d, float seconds, float r) { var t = b.transform; Vector3 p0 = t.position; var q0 = t.rotation; Take(b); var q = Quaternion.Euler(160, 0, 0); Vector3 off = q * b.nozzle.localPosition; float h = b.wet ? .16f : .1f; yield return Move(t, d.anchor.position + Vector3.up * h - off, q, .3f); float t0 = Time.time; while (Time.time < t0 + seconds) { float k = (Time.time - t0) / seconds, a = k * seconds * 9; t.position = d.anchor.position + new Vector3((k * 2 - 1) * r, h, Mathf.Sin(a) * r * .6f) - off; yield return null; } yield return Move(t, p0, q0, .3f); Let(b, false); }
    static IEnumerator Stir(LabUtensil u, LabDish d, float seconds) { var t = u.transform; Vector3 p0 = t.position; var q0 = t.rotation; Take(u); var q = Quaternion.LookRotation(new Vector3(.3f, -1, .3f)); Vector3 off = q * u.tip.localPosition; yield return Move(t, d.anchor.position + Vector3.up * .2f - off, q, .25f); float t0 = Time.time; while (Time.time < t0 + seconds) { float a = (Time.time - t0) * 7; t.position = d.anchor.position + new Vector3(Mathf.Cos(a) * d.floorRadius * .6f, .02f, Mathf.Sin(a) * d.floorRadius * .6f) - off; yield return null; } yield return Move(t, d.anchor.position + Vector3.up * .25f - off, q, .2f); yield return Move(t, p0, q0, .3f); Let(u, false); }
    static IEnumerator SpoonRice(LabDish to) { var u = T("Rice spoon"); var c = D("Rice cooker"); var t = u.transform; Vector3 p0 = t.position; var q0 = t.rotation; Take(u); Vector3 off = u.tip.localPosition; yield return Move(t, c.anchor.position + Vector3.up * .15f - off, Quaternion.identity, .3f); yield return Move(t, c.anchor.position + Vector3.up * .02f - off, Quaternion.identity, .15f); yield return Move(t, c.anchor.position + Vector3.up * .18f - off, Quaternion.identity, .15f); yield return Move(t, to.anchor.position + Vector3.up * .16f - off, Quaternion.identity, .3f); var q = Quaternion.Euler(120, 0, 0); yield return Move(t, to.anchor.position + Vector3.up * .16f - q * off, q, .2f); yield return .1f; yield return Move(t, p0, q0, .3f); Let(u, false); yield return .1f; }
    static void Warm(LabDish d, float to) { foreach (var f in Object.FindObjectsOfType<LabFood>()) if (I(f, "dish") == d.id) { UdonSharpEditorUtility.GetBackingUdonBehaviour(f).SetProgramVariable("cook", to); Ev(f, "_Look"); } }

    // ---- pictures ----
    public static void Shot(string file, Vector3 at, Vector3 from, float fov = 40, int w = 1200, int h = 800)
    {
        var c = new GameObject("shot").AddComponent<Camera>(); c.enabled = false; c.nearClipPlane = .01f; c.farClipPlane = 200; c.cullingMask = ~((1 << 5) | (1 << 9) | (1 << 10) | (1 << 12) | (1 << 18) | (1 << 19)); c.fieldOfView = fov; c.transform.position = from; c.transform.LookAt(at); var rt = new RenderTexture(w, h, 24) { antiAliasing = 8 }; c.targetTexture = rt; float sd = QualitySettings.shadowDistance; QualitySettings.shadowDistance = 12; c.Render(); QualitySettings.shadowDistance = sd; RenderTexture.active = rt; var t = new Texture2D(w, h, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); RenderTexture.active = null; File.WriteAllBytes(Out + file, t.EncodeToJPG(90)); Object.DestroyImmediate(c.gameObject); Object.DestroyImmediate(rt); Object.DestroyImmediate(t);
    }
    static void Dish(string file, LabDish d, float far = .42f) => Shot(file, d.anchor.position + Vector3.up * .02f, d.anchor.position + new Vector3(-.12f, .8f, -.62f).normalized * far, 38);

    // every food that can be cut, through the board and the knife
    public static IEnumerator T_cuts()
    {
        yield return 1f; var bd = D("Cutting board"); var k = Object.FindObjectOfType<LabKnife>(); Take(k); int n = 0;
        foreach (var id in new[] { "potato_a", "potato_b", "tomato", "mushroom", "forest_mushroom", "forest_mushroom_brown", "corn", "lettuce", "chicken", "patty", "mince", "bread_loaf", "bun_a", "bun_b", "bun_c", "bread_slice", "marshmallow" })
        {
            var f = Foods(id)[0]; Vector3 home = f.transform.position; yield return Put(f, Over(bd, 0, f.kind.bodyHalf.y, 0)); if (I(f, "dish") != bd.id) L("NOT ON BOARD " + S(f)); yield return CutUp(k, f, false); yield return .2f; int half = I(f, "cutX"); Shot($"cut_{n:D2}a.jpg", bd.anchor.position + Vector3.up * .02f, bd.anchor.position + new Vector3(0, .32f, -.26f), 40, 600, 400);
            yield return CutUp(k, f, true); yield return .25f; L($"{id}: slices {half}/{(1 << (f.kind.flatCut ? 1 : f.kind.planeX.Length)) - 1}  after dicing {S(f)}"); Shot($"cut_{n:D2}b.jpg", bd.anchor.position + Vector3.up * .02f, bd.anchor.position + new Vector3(0, .32f, -.26f), 40, 600, 400); n++;
            yield return Put(f, new Vector3(-2, .4f, 3 + n * .1f));
        }
        Let(k, false);
    }

    static float Top(LabDish d) { float y = -1; foreach (var f in Object.FindObjectsOfType<LabFood>()) if (I(f, "dish") == d.id) y = Mathf.Max(y, f.transform.position.y - d.anchor.position.y); return y; }
    static void In(LabDish d) { L($"{d.name}: stirs {I(d, "stirs")} level {I(d, "level")} liquid {I(d, "liquid")} heat {F(d, "heat"):F2} locked {V(d, "locked")}"); foreach (var f in Object.FindObjectsOfType<LabFood>()) if (I(f, "dish") == d.id) L("   " + S(f)); }
    // straight cuts by the script itself, for the dishes (the knife has its own test)
    static IEnumerator Prep(LabKnife k, string kind, int n, LabDish to, bool fine) { var bd = D("Cutting board"); var f = Foods(kind)[n]; yield return Put(f, Over(bd, 0, f.kind.bodyHalf.y, 0)); if (k != null) yield return CutUp(k, f, fine); yield return .1f; yield return Tip(bd, to, .5f); }

    // a light touch must not cut; board to pan to heat, stir, toss, bowl of rice, sauce, eat with the spoon
    public static IEnumerator T_fry()
    {
        yield return 1f; var bd = D("Cutting board"); var pan = D("Skillet"); var bowl = D("Ceramic bowl"); var k = Object.FindObjectOfType<LabKnife>(); Take(k);
        var c = Foods("chicken")[0]; yield return Put(c, Over(bd, 0, c.kind.bodyHalf.y, 0)); yield return Chop(k, c.transform.position + Vector3.right * .02f, c.transform.forward, c.transform.position.y + c.kind.bodyHalf.y * .8f); L("light touch: cuts " + I(c, "cutX") + " (want 0)"); yield return CutUp(k, c, true); yield return Tip(bd, pan, .5f);
        yield return Prep(k, "corn", 0, pan, true); yield return Prep(k, "mushroom", 0, pan, true); yield return Prep(k, "tomato", 0, pan, true); Let(k, false); yield return .8f; In(pan); Dish("fry_1.jpg", pan); L("cob " + S(Foods("corn")[0].other)); float c0 = F(c, "cook"), t0 = Time.time; yield return 5f; L($"real heat: chicken {c0:F2} to {F(c, "cook"):F2} in {Time.time - t0:F1} s"); Warm(pan, .75f);
        yield return Stir(T("Spoon"), pan, 2.5f); yield return .7f; Dish("fry_2.jpg", pan); L("after stirring"); In(pan);
        { var t = pan.transform; Vector3 p = t.position; var q = t.rotation; Take(pan); yield return Move(t, p + Vector3.up * .3f, q, .4f); yield return .2f; int before = I(pan, "stirs"); yield return Move(t, p + Vector3.up * .56f, q, .14f); yield return .12f; Dish("fry_3.jpg", pan, .6f); yield return .8f; L($"flick: tosses {I(pan, "tosses_")} stirs {before} to {I(pan, "stirs")}"); yield return Move(t, p, q, .4f); Let(pan, false); }
        Warm(pan, 1f); yield return SpoonRice(bowl); yield return SpoonRice(bowl); yield return .6f; In(bowl); Dish("fry_4.jpg", bowl, .34f); yield return Tip(pan, bowl, 2.2f); yield return 1f; In(bowl); In(pan); Dish("fry_5.jpg", bowl, .34f); Dish("fry_5b.jpg", pan);
        yield return Pour(B("Chili sauce"), bowl, 1.1f, .04f); yield return .4f; Dish("fry_6.jpg", bowl, .34f); Shot("thumb.jpg", bowl.anchor.position + Vector3.up * .03f, bowl.anchor.position + new Vector3(-.12f, .8f, -.62f).normalized * .36f, 40, 1600, 1200); 
        { var u = T("Spoon"); var t = u.transform; Vector3 p0 = t.position; var q0 = t.rotation; Take(u); Vector3 off = u.tip.localPosition; for (int i = 0; i < 2; i++) { yield return Move(t, bowl.anchor.position + Vector3.up * .15f - off, Quaternion.identity, .25f); yield return Move(t, bowl.anchor.position + Vector3.up * .035f - off, Quaternion.identity, .15f); yield return Move(t, bowl.anchor.position + Vector3.up * .15f - off, Quaternion.identity, .2f); L("on the spoon: food " + I(u, "food")); if (i == 0) Shot("fry_7.jpg", u.tip.position, u.tip.position + new Vector3(-.05f, .12f, -.2f), 40); var head = VRC.SDKBase.Networking.LocalPlayer.GetTrackingData(VRC.SDKBase.VRCPlayerApi.TrackingDataType.Head); yield return Move(t, head.position + head.rotation * new Vector3(0, -.075f, .06f) - off, Quaternion.identity, .3f); yield return .5f; L("at the mouth: food " + I(u, "food") + " (want -1)"); } yield return Move(t, p0, q0, .3f); Let(u, false); }
        In(bowl); Packed();
    }
    static void Packed()
    {
        var pk = Object.FindObjectOfType<LabPacker>(); int n = Mathf.Min(2048, I(pk, "frames")); var a = ((float[])V(pk, "frameMs")).Where(x => x > 0).OrderBy(x => x).ToArray(); var m = (float[])V(pk, "stepMs"); var u = (float[])V(pk, "stepSum"); var c = (float[])V(pk, "stepN");
        L($"packer: {n} frames, middle {a[a.Length / 2]:F2} ms, 95% under {a[(int)(a.Length * .95f)]:F2}, 99% under {a[(int)(a.Length * .99f)]:F2}, longest {a[a.Length - 1]:F2} (stage {V(pk, "worstStage")}), over 1 ms {a.Count(x => x > 1)}: " + string.Join(" ", a.Where(x => x > 1).Select(x => x.ToString("F1")))); { var q = control.OrderBy(x => x).ToArray(); L($"control: {q.Length} frames, 99% under {q[(int)(q.Length * .99f)]:F2}, longest {q[q.Length - 1]:F2}, over 1 ms {q.Count(x => x > 1)}"); } L("per step, average / longest: " + string.Join(", ", Enumerable.Range(1, 9).Select(i => $"{i}: {u[i] / Mathf.Max(1, c[i]):F3}/{m[i]:F2}")));
    }
    // burger, eggs, sardines, roasted marshmallow
    public static IEnumerator T_mix()
    {
        yield return 1f; var bd = D("Cutting board"); var pan = D("Skillet"); var plate = D("Plate"); var k = Object.FindObjectOfType<LabKnife>(); Take(k);
        var bun = Foods("bun_a")[0]; yield return Put(bun, Over(bd, 0, bun.kind.bodyHalf.y, 0)); yield return CutUp(k, bun, false); yield return Put(bun, Over(plate, 0, .05f, 0)); L("bun " + S(bun)); L("lid " + S(bun.other));
        var pt = Foods("patty")[0]; yield return Put(pt, Over(pan, 0, .03f, 0)); yield return .5f; Warm(pan, 1.05f); yield return .2f; Dish("mix_1.jpg", pan); yield return Put(pt, Over(plate, 0, .06f, 0)); var le = Foods("lettuce")[0]; Take(le); Use(le); yield return .4f; L("torn " + S(le)); yield return Put(le, Over(plate, 0, .08f, 0)); var to = Foods("tomato")[0]; yield return Put(to, Over(bd, 0, to.kind.bodyHalf.y, 0)); yield return CutUp(k, to, false); yield return Put(to, Over(plate, 0, .08f, 0)); Let(k, false); yield return 1f; In(plate); Dish("mix_2.jpg", plate); yield return Pour(B("Squeeze ketchup"), plate, .8f, .03f); yield return Pour(B("Flinchs mustard"), plate, .6f, .022f); yield return .3f; Dish("mix_2b.jpg", plate); yield return Put(bun.other, Over(plate, 0, .1f, 0)); yield return 1f; In(plate); Dish("mix_3.jpg", plate); Shot("mix_3b.jpg", plate.anchor.position + Vector3.up * .03f, plate.anchor.position + new Vector3(-.05f, .09f, -.3f), 38);
        // an egg on the rim, one with Use, then scrambled
        var e1 = Foods("egg")[0]; Take(e1); yield return Move(e1.transform, Over(pan, 0, .2f, -pan.radius), Quaternion.identity, .3f); { Vector3 a = e1.transform.position, b = Over(pan, 0, pan.depth, -pan.radius); float t1 = Time.time; while (Time.time < t1 + .12f && I(e1, "cutX") == 0) { e1.transform.position = Vector3.Lerp(a, b, (Time.time - t1) / .1f); yield return null; } } yield return .4f; L("rim " + S(e1)); if (I(e1, "dish") != pan.id) Let(e1, true);
        var e2 = Foods("egg")[1]; Take(e2); yield return Move(e2.transform, Over(pan, .02f, .15f, .02f), Quaternion.identity, .3f); Use(e2); yield return .6f; L("use " + S(e2)); Warm(pan, .5f); Dish("mix_4.jpg", pan); yield return Stir(T("Fork"), pan, 1.6f); yield return .6f; Warm(pan, 1f); L("scrambled"); In(pan); Dish("mix_5.jpg", pan);
        // the tin
        var tin = GameObject.Find("Sardine tin").GetComponent<LabTin>(); var td = tin.GetComponent<LabDish>(); var ring = Object.FindObjectOfType<LabRing>(); Shot("mix_6.jpg", tin.transform.position, tin.transform.position + new Vector3(.12f, .22f, -.12f), 40); L("tin closed: locked " + V(td, "locked")); Ev(ring, "_onPickup"); Vector3 r0 = ring.transform.position, r1 = r0 + tin.transform.TransformDirection(tin.pullDir.normalized) * .12f; float t0 = Time.time; while (Time.time < t0 + .8f) { ring.transform.position = Vector3.Lerp(r0, r1, (Time.time - t0) / .8f); if (Time.time > t0 + .4f && t0 > 0) { Shot("mix_7.jpg", tin.transform.position, tin.transform.position + new Vector3(.12f, .22f, -.12f), 40); while (Time.time < t0 + .45f) yield return null; } yield return null; } Ev(ring, "_onDrop"); yield return .6f; L($"tin pulled: open {F(tin, "open"):F2} locked {V(td, "locked")}"); Shot("mix_8.jpg", tin.transform.position, tin.transform.position + new Vector3(.12f, .22f, -.12f), 40);
        var sd = Foods("sardine")[1]; yield return Put(sd, Over(bd, 0, sd.kind.bodyHalf.y, 0)); L("fish out " + S(sd));
        var st = D("Roasting stick"); var m = Foods("marshmallow")[0]; yield return Put(m, st.anchor.position); L("on the stick " + S(m)); var fire = GameObject.Find("Heat").transform; { var t = st.transform; Vector3 p = t.position; var q = t.rotation; Take(st); Vector3 tip = Quaternion.Inverse(q) * (st.anchor.position - p); yield return Move(t, fire.position + new Vector3(-.3f, .32f, .1f) - q * tip, q, .3f); float c0 = F(m, "cook"); yield return 4f; L($"roast {c0:F2} to {F(m, "cook"):F2}"); Shot("mix_9.jpg", st.anchor.position, st.anchor.position + new Vector3(-.2f, .3f, -.3f), 30); yield return Move(t, p, q, .3f); Let(st, true); }
    }
    // noodles, beans, liquids, and the bell
    public static IEnumerator T_wet()
    {
        yield return 1f; var pot = D("Pot"); var bowl = D("Enamel bowl"); var cup = D("Cup noodles"); var wood = D("Wooden bowl");
        yield return Pour(B("Water bucket"), pot, 2f, .01f); L("water in"); In(pot); var pack = GameObject.Find("Ramen pack 1").GetComponent<LabPack>(); Take(pack); yield return Move(pack.transform, Over(pot, 0, .25f, 0), Quaternion.identity, .3f); Use(pack); yield return .4f; yield return Move(pack.transform, Over(pot, -.06f, .25f, 0), Quaternion.Euler(0, 0, -150), .4f); yield return .5f; Let(pack, false); var e = Foods("mushroom")[0]; yield return Put(e, Over(pot, .02f, .08f, 0)); yield return 1f; Warm(pot, .8f); yield return 1f; In(pot); Dish("wet_1.jpg", pot, .4f); yield return Tip(pot, bowl, 4f); yield return 1f; In(bowl); In(pot); Dish("wet_2.jpg", bowl, .34f);
        Take(cup); Use(cup); Let(cup, false); yield return .2f; L("cup lid off " + V(cup, "lidOff")); yield return Pour(B("Water bucket"), cup, 1.2f, .005f); yield return .6f; In(cup); Dish("wet_3.jpg", cup, .3f);
        var can = GameObject.Find("Beans").GetComponent<LabPack>(); Take(can); yield return Move(can.transform, Over(wood, 0, .2f, 0), Quaternion.identity, .3f); Use(can); yield return .4f; Shot("wet_can.jpg", can.transform.position, can.transform.position + new Vector3(.12f, .3f, -.25f), 30); yield return Move(can.transform, Over(wood, .1f, .25f, 0), Quaternion.Euler(0, 0, 150), .4f); yield return .5f; Let(can, false); yield return .8f; In(wood); Dish("wet_4.jpg", wood, .34f); var plate = D("Plate"); yield return Pour(B("Tomatoes"), D("Skillet"), 1f, .02f); yield return .3f; In(D("Skillet")); Dish("wet_5.jpg", D("Skillet"));
        yield return SpoonRice(plate); yield return .5f; foreach (var b in new[] { "BBQ sauce", "Mayo", "Hot sauce", "Tobasko", "Heinous ketchup", "Squeeze mustard" }) { Vector3 c = D("Cutting board").anchor.localPosition; yield return Pour(B(b), D("Cutting board"), .6f, .07f); } Dish("wet_6.jpg", D("Cutting board"), .5f);
        Ev(Object.FindObjectOfType<LabBell>(), "_interact"); yield return 3f; int bad = 0; foreach (var f in Object.FindObjectsOfType<LabFood>()) { bool ok = I(f, "cutX") == 0 && I(f, "cutZ") == 0 && F(f, "cook") == 0 && I(f, "dish") == f.homeDish && (bool)V(f, "hidden") == f.homeHidden && (f.homeHidden || f.homeDish >= 0 || (f.transform.position - f.home.position).magnitude < .05f); if (!ok) { bad++; L("NOT BACK " + S(f) + " " + (f.transform.position - f.home.position)); } } foreach (var d in Object.FindObjectsOfType<LabDish>()) if (d.home != null && ((d.transform.position - d.home.position).magnitude > .05f || I(d, "level") != 0)) { bad++; L("NOT BACK " + d.name + " " + (d.transform.position - d.home.position)); } L("after the bell: " + bad + " not back"); Shot("wet_7.jpg", new Vector3(-.3f, .75f, .3f), new Vector3(0, 1.6f, -.75f), 70);
    }
    public static IEnumerator T_sauce()
    {
        yield return 1f; var bd = D("Cutting board"); var bowl = D("Ceramic bowl"); yield return SpoonRice(bowl); yield return SpoonRice(bowl); yield return .5f; yield return Pour(B("Mayo"), bowl, 1.2f, .035f); yield return Pour(B("BBQ sauce"), bd, 1.2f, .08f); yield return .3f; Shot("sauce_1.jpg", bd.anchor.position, bd.anchor.position + new Vector3(0, .2f, -.15f), 35); Dish("sauce_2.jpg", bowl, .25f); Shot("sauce_3.jpg", bd.anchor.position + Vector3.left * .04f, bd.anchor.position + new Vector3(-.04f, .06f, -.06f), 30);
        yield return Stir(T("Spoon"), bowl, 1.5f); yield return .6f; In(bowl); Dish("sauce_4.jpg", bowl, .25f);
    }
    // where I stand: close to the kitchen, or far enough for the plain meshes
    static void Stand(float x, float z) { var me = VRC.SDKBase.Networking.LocalPlayer; me.TeleportTo(new Vector3(x, 0, z), Quaternion.identity); }
    public static IEnumerator T_far()
    {
        yield return 2f; var fs = Foods("tomato")[0]; L("player " + VRC.SDKBase.Networking.LocalPlayer.GetPosition()); foreach (var s in new[] { "near", "far" }) { if (s == "far") Stand(0, -9); else Stand(.4f, -.4f); yield return 1.5f; L(s + ": tomato mesh " + fs.filter.sharedMesh.name + ", all: " + string.Join(" ", Foods("").Where(f => f.skin.enabled).Select(f => f.filter.sharedMesh.name).Distinct())); foreach (var g in new[] { 1f, 2.6f }) Shot("far_" + s + (g < 2 ? "_1m.jpg" : "_2m6.jpg"), new Vector3(.1f, .78f, .5f), new Vector3(.1f, .78f, .5f) + new Vector3(-.2f, .75f, -1).normalized * g, g < 2 ? 55 : 22, 1200, 800); }
    }
    public static IEnumerator T_view() { yield return 5f; { var cup = D("Cup noodles"); Shot("lid_closed.jpg", cup.transform.position + Vector3.up * .05f, cup.transform.position + new Vector3(-.12f, .3f, -.3f), 34); Take(cup); Use(cup); yield return .6f; Let(cup, false); Shot("lid_open.jpg", cup.transform.position + Vector3.up * .05f, cup.transform.position + new Vector3(-.12f, .3f, -.3f), 34); var bell = Object.FindObjectOfType<LabBell>(); Ev(bell, "_interact"); yield return 3f; Shot("lid_reset.jpg", cup.transform.position + Vector3.up * .05f, cup.transform.position + new Vector3(-.12f, .3f, -.3f), 34); } Shot("view_1.jpg", new Vector3(0, .78f, .6f), new Vector3(0, 1.6f, -.75f), 75, 1500, 950); Shot("view_2.jpg", new Vector3(-1.2f, .75f, -.42f), new Vector3(-.1f, 1.5f, -.42f), 62, 1500, 950); Shot("view_3.jpg", new Vector3(1.2f, .4f, -.72f), new Vector3(0, 1.5f, -.6f), 60, 1500, 950); Shot("view_4.jpg", new Vector3(0, .8f, 0), new Vector3(1.5f, 1.8f, -3.2f), 60, 1500, 950); int free = 0; foreach (var f in Object.FindObjectsOfType<LabFood>()) if (!f.homeHidden && f.homeDish < 0 && (f.transform.position - f.home.position).magnitude > .02f) { free++; L("moved by itself " + S(f) + (f.transform.position - f.home.position)); } L(free + " foods moved by themselves");
        // start places are the homes the bell uses
        int off = 0, all = 0; foreach (var i in Object.FindObjectsOfType<ItemSync>()) { var h = Resources.FindObjectsOfTypeAll<Transform>().FirstOrDefault(q => q.gameObject.scene.IsValid() && q.name == i.name + " home"); if (h == null) continue; all++; float m = (i.transform.position - h.position).magnitude, r = Quaternion.Angle(i.transform.rotation, h.rotation); var fd = i.GetComponent<LabFood>(); if (fd != null && fd.homeDish >= 0) continue; if (m > .02f || r > 6) { off++; L($"moved: {i.name} {m * 100:F1} cm {r:F0} deg"); } } L($"{off} of {all} things moved by themselves"); }
    public static IEnumerator T_fire()
    {
        yield return 4f; var fl = GameObject.Find("Campfire").transform; foreach (var p in fl.GetComponentsInChildren<ParticleSystem>()) L($"{p.name}: playing {p.isPlaying} count {p.particleCount} at {p.transform.position} layer {p.gameObject.layer} bounds {p.GetComponent<Renderer>().bounds}");
        Shot("fire_1.jpg", fl.position + Vector3.up * .15f, fl.position + new Vector3(-.9f, .75f, .5f), 45, 900, 600); Shot("fire_2.jpg", fl.position + Vector3.up * .1f, fl.position + new Vector3(-1f, .15f, .2f), 45, 900, 600);
        var bd = D("Cutting board"); var lo = Foods("bread_loaf")[0]; yield return Put(lo, Over(bd, 0, lo.kind.bodyHalf.y, 0)); Shot("fire_3.jpg", bd.anchor.position + Vector3.up * .04f, bd.anchor.position + new Vector3(.1f, .22f, -.3f), 45, 900, 600);
        yield return Put(lo, new Vector3(-2, .4f, 3)); var po = Foods("potato_a")[0]; yield return Put(po, Over(bd, 0, po.kind.bodyHalf.y, 0)); Shot("fire_4.jpg", bd.anchor.position + Vector3.up * .01f, bd.anchor.position + new Vector3(.05f, .03f, -.25f), 40, 900, 600);
    }

    // ---- the forest map: the shack's board, a table, a campfire, the lake, tins, sticks, wild mushrooms, putting it all back ----
    static bool Seen(LabFood f) => !(bool)V(f, "hidden");
    static T Near<T>(Vector3 p, System.Func<T, bool> ok) where T : Component => Object.FindObjectsOfType<T>().Where(ok).OrderBy(c => (c.transform.position - p).sqrMagnitude).FirstOrDefault();
    static void Go(Vector3 p) { VRC.SDKBase.Networking.LocalPlayer.TeleportTo(p, Quaternion.identity); }
    static GameObject[] Press(ShackSpawner sp, int i)
    {
        var was = new HashSet<Object>(Object.FindObjectsOfType<LabFood>().Where(Seen).Select(f => (Object)f.gameObject).Concat(Object.FindObjectsOfType<ItemSync>().Where(x => !x.GetComponent<LabFood>()).Select(x => (Object)x.gameObject)));
        var u = UdonSharpEditorUtility.GetBackingUdonBehaviour(sp); u.SetProgramVariable("__0_i__param", i); u.SendCustomEvent("__0_Spawn");
        return Object.FindObjectsOfType<LabFood>().Where(Seen).Select(f => f.gameObject).Concat(Object.FindObjectsOfType<ItemSync>().Where(x => !x.GetComponent<LabFood>()).Select(x => x.gameObject)).Where(g => !was.Contains(g)).ToArray();
    }
    static void Check(string what, bool ok, string more = "") => L((ok ? "ok    " : "WRONG ") + what + " " + more);
    static int Inside(LabDish d) => Object.FindObjectsOfType<LabFood>().Count(f => Seen(f) && I(f, "dish") == d.id);
    static int Loose() => Object.FindObjectsOfType<LabFood>().Count(Seen);
    static void Burn(UdonBehaviour fu) { fu.SetProgramVariable("lit", true); fu.SetProgramVariable("heat", 60f); fu.SetProgramVariable("coals", 1f); }
    public static IEnumerator T_camp()
    {
        yield return 3f; var K = Object.FindObjectOfType<LabKitchen>(); var sp = Object.FindObjectOfType<ShackSpawner>(); int out0 = Loose(); L($"foods out at the start {out0}, near foods {I(K, "nNearF")} dishes {I(K, "nNearD")}"); Go(sp.spots[50].position); yield return 1f;
        // the board
        foreach (int i in new[] { 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 62, 63, 88, 89, 92, 93 }) { var g = Press(sp, i); yield return .3f; Check($"row {i}", g.Length >= 1, string.Join(", ", g.Select(x => x.name + (x.GetComponent<LabFood>() ? " " + kindName(x.GetComponent<LabFood>()) : "") + " " + (x.transform.position - sp.spots[i].position).magnitude.ToString("F2"))) + " | " + (sp.counts[i] ? sp.counts[i].text : "")); }
        yield return 1.5f; Shot("camp_board.jpg", sp.spots[50].position, sp.spots[50].position + new Vector3(1.2f, 1, 1.2f), 60);
        // the table: cut on the board, into the pan
        var bd = Near<LabDish>(new Vector3(-81, 3, 5), d => d.name.StartsWith("Cutting board")); Go(bd.transform.position + Vector3.forward); yield return 6f; Shot("camp_table.jpg", bd.transform.position, bd.transform.position + new Vector3(1f, 1, 1f), 60); var k = Near<LabKnife>(bd.transform.position, x => true); var pan = Near<LabDish>(bd.transform.position, d => d.name.StartsWith("Skillet")); L($"near foods {I(K, "nNearF")} dishes {I(K, "nNearD")}");
        var tom = Near<LabFood>(bd.transform.position, f => Seen(f) && kindName(f) == "tomato"); yield return Put(tom, Over(bd, 0, tom.kind.bodyHalf.y, 0)); Check("tomato on the board", I(tom, "dish") == bd.id); Take(k); yield return CutUp(k, tom, true); Let(k, true); Check("tomato cut", I(tom, "cutX") != 0 && I(tom, "cutZ") != 0, S(tom)); yield return Tip(bd, pan, .5f); yield return .8f; Check("tipped into the pan", I(tom, "dish") == pan.id, S(tom));
        var egg = Near<LabFood>(bd.transform.position, f => Seen(f) && kindName(f) == "egg"); yield return Put(egg, Over(pan, 0, .05f, 0)); yield return .4f; L("egg " + S(egg));
        var bun = Press(sp, 55); // a slice, or a bun
        // a lit campfire
        var fire = K.campfires[0]; var fu = UdonSharpEditorUtility.GetBackingUdonBehaviour(fire); Physics.Raycast(new Vector3(-76, 20, -4), Vector3.down, out var gh, 60, 1 << K.ground.terrain.gameObject.layer); Vector3 fp = gh.point; L("fire at " + fp); fu.SetProgramVariable("pos", fp); Burn(fu); Go(fp + new Vector3(1.6f, .2f, 0)); yield return 1f; pan.transform.position = fp + Vector3.up * .5f; Take(pan); yield return Move(pan.transform, fp + Vector3.up * .35f, Quaternion.identity, .5f); float c0 = F(tom, "cook"); for (int bi = 0; bi < 12; bi++) { Burn(fu); yield return .5f; } L($"fire heat {fu.GetProgramVariable("heat")}"); Check("cooks over the campfire", F(tom, "cook") > c0 + .1f, $"{c0:F2} -> {F(tom, "cook"):F2}, heat {F(pan, "heat"):F2}"); Shot("camp_fire.jpg", pan.transform.position, pan.transform.position + new Vector3(.4f, .5f, .4f), 45);
        // forest stick and marshmallow
        var bag = Near<LabBag>(new Vector3(-91, 3, 3), x => true); Go(bag.transform.position + Vector3.right * .8f); yield return 1f; int n0 = Loose(); Take(bag); Use(bag); yield return .3f; Let(bag, true); var mal = Near<LabFood>(bag.transform.position, f => Seen(f) && kindName(f) == "marshmallow"); Check("marshmallow out of the bag", mal != null && Loose() == n0 + 1); 
        var stick = Near<LabDish>(bag.transform.position, d => d.wood != null && d.gameObject.activeInHierarchy && (bool)V(d.wood, "isLive")); if (stick != null && mal != null) { L("stick " + stick.name + " " + (stick.transform.position - bag.transform.position).magnitude.ToString("F0") + " m away"); stick.transform.position = bag.transform.position + new Vector3(0, .5f, .4f); yield return 6f; Take(stick); yield return Move(stick.transform, bag.transform.position + new Vector3(0, .5f, .4f), Quaternion.identity, .3f); yield return .3f; yield return Put(mal, stick.anchor.position); yield return .3f; Check("on a forest stick", I(mal, "dish") == stick.id, S(mal)); Go(fp + new Vector3(1.6f, .2f, 0)); stick.transform.position += fp + Vector3.up * .5f - stick.anchor.position; yield return Move(stick.transform, stick.transform.position + (fp + Vector3.up * .5f - stick.anchor.position), stick.transform.rotation, .5f); for (int bi = 0; bi < 10; bi++) { Burn(fu); yield return .5f; } Check("roasts", F(mal, "cook") > .1f, F(mal, "cook").ToString("F2")); Shot("camp_mallow.jpg", mal.transform.position, mal.transform.position + new Vector3(.3f, .2f, .3f), 45); Let(stick, true); }
        Go(new Vector3(-85, 2.5f, 7)); yield return 6f; Shot("camp_cooler.jpg", new Vector3(-83.8f, 2.35f, 4.65f), new Vector3(-83.0f, 3.2f, 3.9f), 50); Shot("camp_corn.jpg", new Vector3(-82.1f, 3.03f, 5.5f), new Vector3(-82.7f, 3.8f, 4.6f), 60);
        // tin, cup, lake
        var tin = Near<LabTin>(sp.spots[59].position, x => true); Go(tin.transform.position + Vector3.right * .8f); yield return 1f; Take(tin); Use(tin); yield return 2.5f; Let(tin, true); var td = tin.GetComponent<LabDish>(); Check("sardines in the opened tin", Inside(td) == 3, Inside(td) + " fish"); Shot("camp_tin.jpg", tin.transform.position, tin.transform.position + new Vector3(.15f, .3f, .15f), 45);
        var pot = Near<LabDish>(sp.spots[43].position, d => d.name.StartsWith("Cooking pot")); var sw_ = K.waters.swim; Vector3 src = Vector3.zero; for (int gi = 0; gi < sw_.depth.Length; gi++) if (sw_.depth[gi] > 1) { src = new Vector3(sw_.gridX + gi % sw_.gridW * sw_.cell, sw_.waterLevel - .15f, sw_.gridZ + gi / sw_.gridW * sw_.cell); break; } Go(src + Vector3.up); pot.transform.position = src; Take(pot); yield return Move(pot.transform, src, Quaternion.identity, .5f); yield return 2f; { var wu = UdonSharpEditorUtility.GetBackingUdonBehaviour(sw_); Check("pot filled in the lake", I(pot, "level") > 8, $"level {I(pot, "level")} anchor {pot.anchor.position:F2} wanted {src:F2} depth there {sw_.DepthAt(src):F2} udon depth {wu.GetProgramVariable("atDepth")} level {wu.GetProgramVariable("atLevel")} held {V(pot, "held")} holds {pot.holds} up {pot.anchor.up.y:F2} tick {pot.tick.enabled}"); } Let(pot, false); pot.transform.position = fp + Vector3.up * .4f; Take(pot); yield return Move(pot.transform, fp + Vector3.up * .4f, Quaternion.identity, .3f); Go(fp + new Vector3(1.6f, .2f, 0)); yield return 6f;
        var sh = Near<ForageShroom>(fp, x => x.forage && x.transform.position.y > -40); sh.transform.position = Over(pot, 0, .2f, 0); Take(sh); yield return Move(sh.transform, Over(pot, 0, .12f, 0), Quaternion.identity, .3f); Let(sh, true); yield return .5f; Check("wild mushroom into the pot", Inside(pot) == 1, Inside(pot) + " inside, the wild one at y " + sh.transform.position.y.ToString("F0"));
        // everything back
        Let(pot, true); Let(pan, true); yield return 1f; UdonSharpEditorUtility.GetBackingUdonBehaviour(sp).SendCustomEvent("ReturnAll"); yield return 5f; L($"foods out after putting back {Loose()} (at the start {out0})"); foreach (var f in Object.FindObjectsOfType<LabFood>().Where(Seen).Take(40)) L("   " + S(f)); var ps = Press(sp, 48); yield return 1f; Check("chicken tray full again", ps.Length >= 1 && ps.Any(g => g.GetComponent<LabDish>() && Inside(g.GetComponent<LabDish>()) == 2), string.Join(", ", ps.Select(p => p.name)));
    }
    static string kindName(LabFood f) { var K = Object.FindObjectOfType<LabKitchen>(); return K.kinds[I(f, "kindIdx")].name; }
}
