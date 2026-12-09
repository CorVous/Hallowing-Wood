using System.Collections.Generic;
using System.IO;
using System.Linq;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.Udon;

// Play-mode (ClientSim) checks for the marshmallows (r36): bag dispense, onto a stick, follows the stick, roasts on a
// lit fire, falls off when the stick burns/splits/is put away, eaten. Writes mech/r36mallow/playtest.txt. Nothing saved.
public static class R36MallowTest
{
    const string Out = "D:/VRChat Worlds/Campsite/mech/r36mallow/playtest.txt";
    static List<string> log = new List<string>();
    static System.Collections.IEnumerator run; static float waitUntil;
    static void L(string s) { log.Add($"[{Time.time,7:F2}] {s}"); File.WriteAllText(Out, string.Join("\n", log)); }
    static UdonBehaviour UB(UdonSharpBehaviour b) => UdonSharpEditorUtility.GetBackingUdonBehaviour(b);

    public static string Start()
    {
        if (!EditorApplication.isPlaying) return "not playing";
        log.Clear(); L("start"); run = All();
        EditorApplication.update -= Tick; EditorApplication.update += Tick; return "running";
    }
    static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        if (Time.time < waitUntil) return;
        bool more; try { more = run.MoveNext(); } catch (System.Exception e) { L("EXCEPTION " + e); more = false; }
        if (!more) { L("done"); EditorApplication.update -= Tick; return; }
        if (run.Current is float f) waitUntil = Time.time + f;
    }

    static string Exported(UdonBehaviour ub)
    {
        var prog = ((VRC.Udon.Editor.ProgramSources.UdonProgramAsset)ub.programSource).SerializedProgramAsset.RetrieveProgram();
        return string.Join(",", prog.EntryPoints.GetExportedSymbols().Where(s => s.Contains("Stick") || s.Contains("Eat") || s.Contains("Dispense") || s.Contains("Ignite")))
             + " | params: " + string.Join(",", prog.SymbolTable.GetSymbols().Where(s => s.EndsWith("__param") && (s.Contains("_t_") || s.Contains("_lp_") || s.Contains("_lr_") || s.Contains("_m_") || s.Contains("_i_") || s.Contains("mouth"))));
    }

    static System.Collections.IEnumerator All()
    {
        yield return 3f;
        var kit = Object.FindObjectOfType<MallowKit>(); var kub = UB(kit);
        var mallows = kit.mallows; var sticks = kit.sticks;
        L($"kit: {mallows.Length} marshmallows, {sticks.Length} sticks; kit entry points: {Exported(kub)}");
        L($"marshmallow entry points: {Exported(UB(mallows[0]))}");

        // 1 a bag's dispense (the kit's Dispense with a mouth where a spawned bag would be; a bag moved by hand is put back by its ObjectSync)
        var mouthGo = new GameObject("TestBagMouth"); mouthGo.transform.position = new Vector3(-80f, 3.3f, 1.5f);
        var bag = Resources.FindObjectsOfTypeAll<MallowBag>().FirstOrDefault(b => b.gameObject.scene.IsValid());
        int aliveBefore = mallows.Count(m => (bool)UB(m).GetProgramVariable("alive"));
        kub.SetProgramVariable("__0_mouth__param", mouthGo.transform); kub.SendCustomEvent("__0_Dispense"); yield return 1.0f;
        var got = mallows.FirstOrDefault(m => (bool)UB(m).GetProgramVariable("alive"));
        int aliveAfter = mallows.Count(m => (bool)UB(m).GetProgramVariable("alive"));
        L($"bag dispense: alive {aliveBefore} -> {aliveAfter}; {(got != null ? got.name + " at " + got.transform.position.ToString("F2") + ", hover " + UB(got).GetProgramVariable("hover") : "none")}; bag's own Use wired to kit: {(bag != null && bag.kit == kit)}");
        if (got == null) yield break;
        var mub = UB(got);
        yield return 2f;
        L($"floating 2 s later: at {got.transform.position:F2}, alive {mub.GetProgramVariable("alive")}");

        // 2 onto a roasting stick (the first live roasting stick: bring it out of its pool)
        int s = -1;
        for (int i = 0; i < sticks.Length; i++) { var w0 = sticks[i] != null ? sticks[i].GetComponent<WoodPiece>() : null; if (w0 != null && sticks[i].gameObject.activeInHierarchy && w0.isLive && !w0.isSplit) { s = i; break; } }
        var stick = sticks[s];
        var srb = stick.GetComponent<Rigidbody>(); if (srb != null) srb.isKinematic = true;
        stick.position = new Vector3(-80f, 3.4f, 1.0f); stick.rotation = Quaternion.Euler(0, 90, 0);
        yield return 0.3f;
        mub.SetProgramVariable("__0_t__param", s * 2 + 1);
        mub.SetProgramVariable("__0_lp__param", Vector3.zero);
        mub.SetProgramVariable("__0_lr__param", Quaternion.identity);
        mub.SendCustomEvent("__0_StickTo"); yield return 0.5f;
        L($"StickTo stick {s} ({stick.name}) end 1: tip {mub.GetProgramVariable("tip")}, marshmallow {got.transform.position:F2}, stick {stick.position:F2}");
        Vector3 off0 = Quaternion.Inverse(stick.rotation) * (got.transform.position - stick.position);
        stick.position += new Vector3(1.5f, 0.2f, 0.5f); stick.rotation = Quaternion.Euler(20, 140, 0); yield return 1.0f;
        Vector3 off1 = Quaternion.Inverse(stick.rotation) * (got.transform.position - stick.position);
        L($"stick moved and turned: marshmallow followed {(off1 - off0).magnitude < 0.02f} (offset change {(off1 - off0).magnitude:F3} m)");

        // 3 a lit fire: light one of the fire manager's logs where it lies, hold the marshmallow in it
        var fm = Object.FindObjectOfType<FireManager>();
        var cf = Object.FindObjectsOfType<Campfire>().First();
        int fi = -1;
        for (int i = 0; i < fm.fuel.Length; i++) if (fm.fuel[i] != null && fm.fuel[i].gameObject.activeInHierarchy && fm.fuelKind[i] == 4) { fi = i; break; }
        if (fi < 0) for (int i = 0; i < fm.fuel.Length; i++) if (fm.fuel[i] != null && fm.fuel[i].gameObject.activeInHierarchy) { fi = i; break; }
        var cub = UB(cf);
        cub.SetProgramVariable("__0_i__param", fi); cub.SendCustomEvent("__0_Ignite"); yield return 3f;
        var firePos = (Vector3)cub.GetProgramVariable("pos");
        var kitchen = Object.FindObjectOfType<CookKitchen>();
        yield return 1.5f;
        L($"fire: lit {cub.GetProgramVariable("lit")} at {firePos:F2} with fuel {fi} ({fm.fuel[fi].name}); kitchen anyHeat {UB(kitchen).GetProgramVariable("anyHeat")}");
        // the marshmallow over the fire: move the stick so its tip (where the marshmallow is) sits 25 cm over the fire
        Vector3 tipToStick = stick.position - got.transform.position;
        stick.position = firePos + Vector3.up * 0.25f + tipToStick; yield return 0.5f;
        float heat = kitchen.HeatAt(got.transform.position);
        L($"over the fire: marshmallow {got.transform.position:F2}, heat there {heat:F2}");
        float r0 = (float)mub.GetProgramVariable("roast");
        yield return 8f;
        float r1 = (float)mub.GetProgramVariable("roast");
        L($"roast after 8 s: {r0:F2} -> {r1:F2}, flaming {mub.GetProgramVariable("flaming")}");
        yield return 14f;
        L($"roast after 22 s: {(float)mub.GetProgramVariable("roast"):F2}, flaming {mub.GetProgramVariable("flaming")}");

        // 4 the stick goes away (split / burnt: isLive off): the marshmallow falls off
        var swub = UB(stick.GetComponent<WoodPiece>());
        swub.SetProgramVariable("isSplit", true); yield return 1.5f;
        L($"stick split: tip {mub.GetProgramVariable("tip")}, marshmallow kinematic {got.GetComponent<Rigidbody>()?.isKinematic}, alive {mub.GetProgramVariable("alive")}");
        yield return 2f;
        L($"falling: marshmallow at {got.transform.position:F2}");

        swub.SetProgramVariable("isSplit", false);
        // 5 a roasting stick put back in its pool with a marshmallow on it
        int ws = -1;
        for (int i = 0; i < sticks.Length; i++) if (sticks[i] != null && sticks[i].GetComponent<WoodPiece>() == null) { ws = i; break; }
        sticks[ws].gameObject.SetActive(true); yield return 0.5f;
        var m2 = mallows.First(m => !(bool)UB(m).GetProgramVariable("alive"));
        var m2ub = UB(m2);
        kub.SendCustomEvent("__0_Dispense"); yield return 1.0f;
        m2 = mallows.Where(m => m != got && (bool)UB(m).GetProgramVariable("alive") && (int)UB(m).GetProgramVariable("tip") < 0).FirstOrDefault() ?? m2; m2ub = UB(m2);
        if (ws >= 0)
        {
            m2ub.SetProgramVariable("__0_t__param", ws * 2); m2ub.SetProgramVariable("__0_lp__param", Vector3.zero); m2ub.SetProgramVariable("__0_lr__param", Quaternion.identity);
            m2ub.SendCustomEvent("__0_StickTo"); yield return 0.5f;
            L($"onto roasting stick {ws} ({sticks[ws].name}): tip {m2ub.GetProgramVariable("tip")}, at {m2.transform.position:F2}, stick at {sticks[ws].position:F2}");
            sticks[ws].gameObject.SetActive(false); yield return 1.0f;   // back in its pool
            L($"roasting stick put away: marshmallow tip {m2ub.GetProgramVariable("tip")} (should be -1), kinematic {m2.GetComponent<Rigidbody>()?.isKinematic}, alive {m2ub.GetProgramVariable("alive")}");
        }

        // 6 eat
        var kub2 = UB(kit);
        kub2.SetProgramVariable("__0_m__param", got); kub2.SendCustomEvent("__0_Eat"); yield return 0.5f;
        L($"Eat: alive {mub.GetProgramVariable("alive")}, ate {mub.GetProgramVariable("ate")}");
        int total = mallows.Count(m => (bool)UB(m).GetProgramVariable("alive"));
        L($"marshmallows alive at the end: {total}");
    }

    static void SetAll(UdonBehaviour ub, string suffix, object v)
    {
        var prog = ((VRC.Udon.Editor.ProgramSources.UdonProgramAsset)ub.programSource).SerializedProgramAsset.RetrieveProgram();
        foreach (var sym in prog.SymbolTable.GetSymbols().Where(x => x.EndsWith(suffix))) { try { ub.SetProgramVariable(sym, v); } catch { } }
    }

    public static string Start3()
    {
        if (!EditorApplication.isPlaying) return "not playing";
        log.Add("---- roast + eat"); run = Third();
        EditorApplication.update -= Tick; EditorApplication.update += Tick; return "running";
    }

    static System.Collections.IEnumerator Third()
    {
        yield return 2f;
        var kit = Object.FindObjectOfType<MallowKit>(); var kub = UB(kit);
        var mallows = kit.mallows; var sticks = kit.sticks;
        // a lit fire: the first campfire, lit on a log of its own fuel kind 4/5 where the log lies
        var fm = Object.FindObjectOfType<FireManager>();
        var cf = Object.FindObjectsOfType<Campfire>().First(); var cub = UB(cf);
        int fi = -1;
        for (int i = 0; i < fm.fuel.Length; i++) if (fm.fuel[i] != null && fm.fuel[i].gameObject.activeInHierarchy && (fm.fuelKind[i] == 4 || fm.fuelKind[i] == 5)) { fi = i; break; }
        SetAll(cub, "_i__param", fi);
        cub.SendCustomEvent("__0_Ignite"); yield return 4f;
        var kitchen = Object.FindObjectOfType<CookKitchen>();
        var firePos = (Vector3)cub.GetProgramVariable("pos");
        L($"fire: lit {cub.GetProgramVariable("lit")} heat {cub.GetProgramVariable("heat")} at {firePos:F2} on fuel {fi} ({(fi >= 0 ? fm.fuel[fi].name : "-")}, kind {(fi >= 0 ? fm.fuelKind[fi] : -1)}); kitchen anyHeat {UB(kitchen).GetProgramVariable("anyHeat")}");
        yield return 4f;
        L($"fire after 8 s: lit {cub.GetProgramVariable("lit")} heat {cub.GetProgramVariable("heat")}; kitchen anyHeat {UB(kitchen).GetProgramVariable("anyHeat")}, HeatAt(fire+25cm) {kitchen.HeatAt(firePos + Vector3.up * 0.25f):F2}");
        var mouthGo = new GameObject("TestBagMouth2"); mouthGo.transform.position = firePos + new Vector3(1f, 1.2f, 0f);
        kub.SetProgramVariable("__0_mouth__param", mouthGo.transform); kub.SendCustomEvent("__0_Dispense"); yield return 1f;
        var got = mallows.FirstOrDefault(m => (bool)UB(m).GetProgramVariable("alive") && (int)UB(m).GetProgramVariable("tip") < 0);
        if (got == null) { L("no marshmallow"); yield break; }
        var mub = UB(got);
        int s = -1;
        for (int i = 0; i < sticks.Length; i++) { var w0 = sticks[i] != null ? sticks[i].GetComponent<WoodPiece>() : null; if (w0 != null && sticks[i].gameObject.activeInHierarchy && w0.isLive && !w0.isSplit && i != fi) { s = i; break; } }
        var stick = sticks[s]; var srb = stick.GetComponent<Rigidbody>(); if (srb != null) srb.isKinematic = true;
        mub.SetProgramVariable("__0_t__param", s * 2 + 1); mub.SetProgramVariable("__0_lp__param", Vector3.zero); mub.SetProgramVariable("__0_lr__param", Quaternion.identity);
        mub.SendCustomEvent("__0_StickTo"); yield return 0.5f;
        Vector3 tipToStick = stick.position - got.transform.position;
        stick.position = firePos + Vector3.up * 0.3f + tipToStick; yield return 0.5f;
        L($"marshmallow on a stick 30 cm over the fire: heat there {kitchen.HeatAt(got.transform.position):F2}, roast {(float)mub.GetProgramVariable("roast"):F2}");
        for (int k = 0; k < 6; k++)
        {
            yield return 4f;
            L($"  +{(k + 1) * 4} s: roast {(float)mub.GetProgramVariable("roast"):F2}, flaming {mub.GetProgramVariable("flaming")}, colour {got.GetComponentInChildren<Renderer>()?.sharedMaterial?.name}");
        }
        // eat it
        SetAll(kub, "_m__param", got);
        kub.SendCustomEvent("__0_Eat"); yield return 0.6f;
        L($"Eat: alive {mub.GetProgramVariable("alive")}, ate {mub.GetProgramVariable("ate")}");
    }
}
