using System.Linq;
using UnityEditor;
using UnityEngine;

// Cor 12-06: "the carts shouldn't have any collision". Every collider of the three carts (body, wheels, shafts, seats'
// solid parts) moves to VRChat's Walkthrough layer (17): players walk straight through a cart, while firewood and other
// pickups still rest in its bed (they collide with Walkthrough). The pull handle (a trigger pickup) is left as it is.
// Idempotent.
public static class R10CartWalkthrough
{
    const int Walkthrough = 17;

    public static string Apply()
    {
        int n = 0, carts = 0;
        foreach (var cc in Object.FindObjectsOfType<CampCart>(true))
        {
            if (cc.cart == null) continue;
            carts++;
            foreach (var c in cc.cart.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger && c.GetComponent<VRC.SDK3.Components.VRCPickup>() != null) continue;
                if (c.gameObject.layer == Walkthrough) continue;
                c.gameObject.layer = Walkthrough; EditorUtility.SetDirty(c.gameObject); n++;
            }
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return $"carts: {n} collider objects on Walkthrough across {carts} carts";
    }
}
