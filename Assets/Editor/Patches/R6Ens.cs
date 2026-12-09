using UnityEngine;
// Unity objects fake-null: `GetComponent<T>() ?? AddComponent<T>()` never adds. Use this instead.
public static class R6Ens
{
    public static T Get<T>(GameObject g) where T : Component { var c = g.GetComponent<T>(); return c != null ? c : g.AddComponent<T>(); }
}
