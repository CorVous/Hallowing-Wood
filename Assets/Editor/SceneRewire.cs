using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

// 12-08 (Cor picked "B"): the scene's big roots live in prefabs (SceneSplit) so no file passes GitHub's 100 MB. A link
// from an object inside one prefab to an object outside it is stored in the scene as an override, and for an Udon
// script that override carries the script's whole serialized data (~7 KB) a second time: with ~4,000 pickups pointing
// at the shared kitchen, fire manager, chunks and terrain, the scene stayed at 181 MB. So those links are not saved:
// Strip() empties them, and this scene processor fills them back in on every build and every Play, from where they
// can only point (the one object of that type in the scene, or the chunk that lists the item). The runtime scripts
// are unchanged: they see exactly the links they had before.
public class SceneRewire : IProcessSceneWithReport
{
    // (script, field, resolver): "single" = the one object of the field's type in the scene (or of Of),
    // "owner" = the object of type Of whose array field Arr lists this component
    struct Rule { public string Type, Field, Kind, Of, Arr; }
    static Rule S(string t, string f, string of = null) => new Rule { Type = t, Field = f, Kind = "single", Of = of };
    static readonly Rule[] Rules =
    {
        S("HeldGhost", "terrain", "TerrainCollider"),
        new Rule { Type = "ItemSync", Field = "chunk", Kind = "owner", Of = "ItemChunk", Arr = "items" },
        S("CookFood", "kitchen"), S("CookFood", "sauceBook"),
        S("CookVessel", "kitchen"),
        S("ForageShroom", "kitchen"), S("CookSpoon", "kitchen"), S("CookFork", "kitchen"), S("CookKnife", "kitchen"),
        S("CondimentBottle", "kitchen"),
        S("CassetteTape", "hub"), S("Boombox", "hub"),
        S("FireMatch", "manager"), S("FireMatchbox", "manager"), S("FireTowelRoll", "manager"),
        S("FireBucket", "manager"), S("FireSteel", "manager"), S("FireLighter", "manager"), S("FireShovel", "manager"),
        S("CampFloat", "swim"), S("LitterBag", "manager"),
        // not listed: links that are empty on purpose on some objects (WoodPiece.fire, CampLantern.fire,
        // CookVessel.sauceBook / fireManager, DigSite.manager), so a refill would add links that were never there.
        // A rule belongs here only when every object of that script holds the same target.
    };

    public int callbackOrder => -1000;
    public void OnProcessScene(Scene scene, BuildReport report)
    {
        string r = Apply(scene, false);
        Debug.Log("[SceneRewire] " + scene.name + ": " + r);
    }

    [MenuItem("Tools/Campsite/Scene split/Rewire (in memory, for checks)")]
    static void RewireMenu() => Debug.Log("[SceneRewire] " + Apply(SceneManager.GetActiveScene(), false));

    [MenuItem("Tools/Campsite/Scene split/Strip shared links")]
    public static void StripMenu() { Debug.Log("[SceneRewire] strip: " + Apply(SceneManager.GetActiveScene(), true)); UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene()); }

    static List<Component> All(Scene scene, System.Type t)
    {
        var l = new List<Component>();
        foreach (var root in scene.GetRootGameObjects()) l.AddRange(root.GetComponentsInChildren(t, true));
        return l;
    }

    static System.Type FindType(string name) =>
        System.AppDomain.CurrentDomain.GetAssemblies().Select(a => { try { return a.GetTypes().FirstOrDefault(x => x.Name == name && typeof(Component).IsAssignableFrom(x)); } catch { return null; } }).FirstOrDefault(x => x != null);

    // strip: empty each listed link that holds what the resolver would give (others are kept and reported);
    // fill: set each empty listed link from the resolver
    static string Apply(Scene scene, bool strip)
    {
        int done = 0, kept = 0, missing = 0;
        var notes = new List<string>();
        var types = new Dictionary<string, System.Type>();
        System.Type T(string n) { if (!types.TryGetValue(n, out var t)) types[n] = t = FindType(n); return t; }
        var owners = new Dictionary<string, Dictionary<Object, Component>>();
        foreach (var rule in Rules)
        {
            var type = T(rule.Type);
            if (type == null) { notes.Add("no type " + rule.Type); continue; }
            var fi = type.GetField(rule.Field, BindingFlags.Public | BindingFlags.Instance);
            if (fi == null) { notes.Add("no field " + rule.Type + "." + rule.Field); continue; }
            Object single = null; Dictionary<Object, Component> owner = null;
            if (rule.Kind == "single")
            {
                var of = rule.Of != null ? T(rule.Of) : fi.FieldType;
                var found = All(scene, of);
                if (found.Count != 1) { notes.Add($"{rule.Type}.{rule.Field}: {found.Count} {of.Name} in the scene, left alone"); continue; }
                single = found[0];
            }
            else
            {
                if (!owners.TryGetValue(rule.Of + "." + rule.Arr, out owner))
                {
                    owner = new Dictionary<Object, Component>();
                    var ot = T(rule.Of); var af = ot.GetField(rule.Arr, BindingFlags.Public | BindingFlags.Instance);
                    foreach (var o in All(scene, ot))
                        if (af.GetValue(o) is System.Array arr) foreach (var e in arr) if (e is Object eo && eo != null) owner[eo] = o;
                    owners[rule.Of + "." + rule.Arr] = owner;
                }
            }
            if (strip && owner == null && All(scene, type).Any(c => fi.GetValue(c) as Object == null))
            {   // some objects leave it empty on purpose: a refill would add links, so this rule is not used
                notes.Add($"{rule.Type}.{rule.Field}: empty on some objects, NOT stripped (take it out of Rules)"); continue;
            }
            foreach (var c in All(scene, type))
            {
                Object want = single;
                if (owner != null && !owner.TryGetValue(c, out var oc)) want = null; else if (owner != null) want = owner[c];
                var cur = fi.GetValue(c) as Object;
                if (strip)
                {
                    if (cur == null) continue;
                    if (cur != want) { kept++; if (kept <= 10) notes.Add("kept " + c.name + "." + rule.Field + " -> " + cur.name); continue; }
                    fi.SetValue(c, null);
                }
                else
                {
                    if (cur != null) continue;
                    if (want == null) { missing++; continue; }
                    fi.SetValue(c, want);
                }
                if (c is UdonSharpBehaviour usb) UdonSharpEditorUtility.CopyProxyToUdon(usb);
                if (strip) EditorUtility.SetDirty(c);
                done++;
            }
        }
        return $"{(strip ? "emptied" : "filled")} {done}, kept {kept}, no target {missing}" + (notes.Count > 0 ? " | " + string.Join("; ", notes) : "");
    }
    // in Play: what the Udon programs actually hold (their own variable, not the C# proxy)
    [MenuItem("Tools/Campsite/Scene split/Report empty links (Udon variables)")]
    static void ReportMenu()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var rule in Rules)
        {
            var type = FindType(rule.Type); if (type == null) continue;
            int n = 0, empty = 0;
            foreach (var c in All(SceneManager.GetActiveScene(), type))
            {
                var ub = UdonSharpEditorUtility.GetBackingUdonBehaviour((UdonSharpBehaviour)c);
                if (ub == null) continue; n++;
                object v = null;
                if (EditorApplication.isPlaying) ub.TryGetProgramVariable(rule.Field, out v);
                else ub.publicVariables.TryGetVariableValue(rule.Field, out v);
                if (v == null || (v is Object o && o == null)) empty++;
            }
            sb.Append($"{rule.Type}.{rule.Field} {empty}/{n} empty; ");
        }
        Debug.Log("[SceneRewire] report " + (EditorApplication.isPlaying ? "(playing) " : "") + sb);
    }
}
