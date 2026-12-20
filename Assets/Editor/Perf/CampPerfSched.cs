// Perf tool: times every delayed Udon event by program and event name. Install() in Play mode swaps
// UdonManager's scheduler for this one; Report() returns ms per frame per (program, event).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using VRC.Udon;
using VRC.Udon.Common.Enums;
using VRC.Udon.Common.Interfaces;

public class CampPerfSched : IUdonEventScheduler
{
    struct Ev { public IUdonEventReceiver r; public string name; public float time; public int frame; public bool byFrame; }
    readonly Dictionary<EventTiming, List<Ev>> q = new Dictionary<EventTiming, List<Ev>>();
    public static readonly Dictionary<string, double> Ms = new Dictionary<string, double>();
    public static readonly Dictionary<string, int> Calls = new Dictionary<string, int>();
    public static int startFrame; static CampPerfSched inst;
    public event Action<EventTiming> OnEventScheduled;

    public static string Install()
    {
        var um = UdonManager.Instance; var f = typeof(UdonManager).GetField("_udonEventScheduler", BindingFlags.NonPublic | BindingFlags.Instance);
        var old = (IUdonEventScheduler)f.GetValue(um); if (old is CampPerfSched) { Reset(); return "already installed, reset"; }
        inst = new CampPerfSched();
        // carry the pending events over
        var BF = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance; int moved = 0;
        foreach (var qn in new[] { "_timeEventQueues", "_frameEventQueues" })
        {
            var d = (System.Collections.IDictionary)old.GetType().GetField(qn, BF).GetValue(old);
            foreach (System.Collections.DictionaryEntry de in d) foreach (var e in (System.Collections.IEnumerable)de.Value)
            {
                var ev = new Ev { byFrame = qn[1] == 'f' };
                foreach (var ef in e.GetType().GetFields(BF))
                {
                    var v = ef.GetValue(e);
                    if (v is IUdonEventReceiver r) ev.r = r; else if (v is string s) ev.name = s;
                    else if (v is float t) ev.time = t; else if (v is int fr) ev.frame = fr;
                    else if (v is long l && ef.Name.ToLower().Contains("frame")) ev.frame = (int)l;
                }
                inst.L((EventTiming)de.Key).Add(ev); moved++;
            }
        }
        // the delegates subscribed to the old scheduler's OnEventScheduled
        var evf = old.GetType().GetField("OnEventScheduled", BF); if (evf != null) inst.OnEventScheduled = (Action<EventTiming>)evf.GetValue(old);
        f.SetValue(um, inst); Reset(); return "installed, carried " + moved + " events";
    }
    public static void Reset() { Ms.Clear(); Calls.Clear(); startFrame = Time.frameCount; }
    public static string Report()
    {
        int n = Mathf.Max(1, Time.frameCount - startFrame); var sb = new StringBuilder("frames " + n + " total " + (Ms.Values.Sum() / n).ToString("F3") + " ms/frame, " + (Calls.Values.Sum() / (float)n).ToString("F1") + " events/frame\n");
        foreach (var kv in Ms.OrderByDescending(k => k.Value)) sb.Append((kv.Value / n).ToString("F4") + " ms/frame  " + (Calls[kv.Key] / (float)n).ToString("F2") + " calls/frame  " + (kv.Value / Calls[kv.Key] * 1000).ToString("F0") + " us each  " + kv.Key + "\n");
        return sb.ToString();
    }
    List<Ev> L(EventTiming t) { if (!q.TryGetValue(t, out var l)) q[t] = l = new List<Ev>(); return l; }
    public void ScheduleDelayedSecondsEvent(IUdonEventReceiver r, string n, float s, EventTiming t) { L(t).Add(new Ev { r = r, name = n, time = Time.time + s }); OnEventScheduled?.Invoke(t); }
    public void ScheduleDelayedFramesEvent(IUdonEventReceiver r, string n, int fr, EventTiming t) { L(t).Add(new Ev { r = r, name = n, frame = Time.frameCount + fr, byFrame = true }); OnEventScheduled?.Invoke(t); }
    public bool HasAnyPendingScheduledEvents(EventTiming t) { return L(t).Count > 0; }
    public void ClearScheduledEvents() { q.Clear(); }
    readonly List<Ev> due = new List<Ev>();
    public void RunScheduledEvents(EventTiming t)
    {
        var l = L(t); due.Clear(); float now = Time.time; int fc = Time.frameCount;
        for (int i = l.Count - 1; i >= 0; i--) { var e = l[i]; if (e.byFrame ? fc >= e.frame : now >= e.time) { due.Add(e); l.RemoveAt(i); } }
        for (int i = due.Count - 1; i >= 0; i--)
        {
            var e = due[i]; var ub = e.r as UdonBehaviour; if (ub == null) continue;
            string k = (ub.programSource != null ? ub.programSource.name : "?") + "." + e.name;
            long t0 = Stopwatch.GetTimestamp(); e.r.SendCustomEvent(e.name); double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            Ms[k] = (Ms.TryGetValue(k, out var m) ? m : 0) + ms; Calls[k] = (Calls.TryGetValue(k, out var c) ? c : 0) + 1;
        }
    }
}
