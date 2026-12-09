using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEngine;

// -perfMode itemtest (PerfProbe copy only): adds the ItemSyncTest driver and picks its test items. See ItemSyncTest.
public static class ItemSyncTestSetup
{
    static bool Live(Component c) => c != null && c.gameObject.activeInHierarchy;

    public static string Add(GameObject world)
    {
        // not pooled (pools park their items off the map at run time) and not parked under the map
        var pooled = new HashSet<GameObject>(Object.FindObjectsOfType<VRC.SDK3.Components.VRCObjectPool>(true).SelectMany(p => p.Pool ?? new GameObject[0]).Where(g => g != null));
        var all = Object.FindObjectsOfType<ItemSync>(true).Where(Live).Where(s => !pooled.Contains(s.gameObject) && s.transform.position.y > -10f).ToList();
        T Pick<T>(System.Func<T, bool> ok = null) where T : Component =>
            all.Select(s => s.GetComponent<T>()).FirstOrDefault(t => t != null && (ok == null || ok(t)));
        var cassette = Pick<CassetteTape>();
        var shroom = Pick<ForageShroom>();
        var bagSync = all.FirstOrDefault(s => s.GetComponent<DigBoxCarry>() == null && s.GetComponent<CassetteTape>() == null && s.GetComponent<WoodPiece>() == null && s.GetComponent<ForageShroom>() == null && s.GetComponents<UdonSharp.UdonSharpBehaviour>().Length == 3);   // a plain item (ItemSync, HeldGhost, one more at most)
        var stickThrow = Pick<WoodPiece>(w => !w.choppable && w.isLive && !w.isSplit && !w.pooled);
        var stick = Pick<WoodPiece>(w => !w.choppable && w.isLive && !w.isSplit && !w.pooled && w != stickThrow);
        var log = Pick<WoodPiece>(w => w.isLive && !w.isSplit && w.splitInto != null && w.splitInto.Length == 2);
        var lantern = Pick<CampLantern>(l => !l.needsFlame);
        var bucket = Pick<FireBucket>();
        var tinder = Pick<FireTinder>(t => !t.stowed);
        var hand = Pick<DigLoot>(d => d.GetComponent<CassetteTape>() == null && d.GetComponent<FireTinder>() == null);
        var shack = Object.FindObjectsOfType<ShackSpawner>(true).FirstOrDefault(Live);

        var shot = CampsiteBuild.TourShots().First(s => s.name == "camp");
        var spotGo = new GameObject("ItemTestSpot");
        var f = shot.target - shot.pos; f.y = 0;
        spotGo.transform.SetPositionAndRotation(shot.pos - new Vector3(0, 1.6f, 0), Quaternion.LookRotation(f.sqrMagnitude > 1e-4f ? f : Vector3.forward));

        var go = new GameObject("ItemSyncTest");
        var t = UdonSharpUndo.AddComponent<ItemSyncTest>(go);
        ItemSync S(Component c) => c != null ? c.GetComponent<ItemSync>() : null;
        t.throwItems = new[] { S(cassette), S(shroom), bagSync, S(stickThrow) }.Where(x => x != null).ToArray();
        t.handItem = S(hand);
        t.takeItem = S(shroom);
        t.lantern = lantern; t.bucket = bucket; t.tinder = tinder; t.log = log; t.stick = stick; t.shack = shack;
        t.spot = spotGo.transform;
        var logged = new List<ItemSync>(t.throwItems) { t.handItem, S(lantern), S(bucket), S(tinder), S(log), S(stick) };
        if (log != null) logged.AddRange(log.splitInto.Select(S));
        // the shack's first pool: whichever it hands out is logged too
        if (shack != null && shack.pools != null && shack.pools.Length > 0 && shack.pools[0] != null)
            logged.AddRange(shack.pools[0].Pool.Where(g => g != null).Select(g => g.GetComponent<ItemSync>()));
        t.items = logged.Where(x => x != null).Distinct().ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(t);
        return $"itemtest: {t.items.Length} logged ({string.Join(", ", t.items.Select(i => i.name))}), shack {(shack != null)}";
    }
}
