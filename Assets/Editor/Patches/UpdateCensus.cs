using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.Udon;

// read-only: active, enabled UdonBehaviours whose program runs every frame (Update, LateUpdate, PostLateUpdate,
// FixedUpdate), counted per program, as the scene starts
public static class UpdateCensus
{
    public static string Apply()
    {
        var ev = new[] { "_update", "_lateUpdate", "_postLateUpdate", "_fixedUpdate" };
        var c = new Dictionary<string, int>(); var which = new Dictionary<string, string>();
        foreach (var ub in Object.FindObjectsOfType<UdonBehaviour>(false))
        {
            if (!ub.enabled || ub.programSource == null) continue;
            var prog = ub.programSource.SerializedProgramAsset?.RetrieveProgram();
            if (prog == null) continue;
            var has = ev.Where(e => prog.EntryPoints.HasExportedSymbol(e)).ToArray();
            if (has.Length == 0) continue;
            string n = ub.programSource.name;
            c[n] = (c.TryGetValue(n, out var k) ? k : 0) + 1; which[n] = string.Join("+", has);
        }
        return string.Join("\n", c.OrderByDescending(x => x.Value).Select(x => $"{x.Value,5} {x.Key} ({which[x.Key]})"));
    }
}
