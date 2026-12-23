using UnityEngine;

// One food of the Cooking Lab. To add a food: make a card (Create > Cooking Lab > Food card), fill it in, press Bake.
// Everything the game needs is worked out from the model: the pieces, their closed cut faces and the colour inside.
[CreateAssetMenu(menuName = "Cooking Lab/Food card")]
public class CookLabCard : ScriptableObject
{
    public enum Shape { Model, Tomato, Cob, Breast, Patty, Mince, Rice, Noodles, Egg, BreadSlice, Marshmallow, Beans, BareCob }
    public enum Inside { Potato = 1, Tomato, Mushroom, Corn, Leaves, Chicken, Mince, Bread, Fish, Rice, Noodles, Egg, Marshmallow, Beans }
    public enum Split { None, Kernels, Shreds, Crumbs, Halves }
    public enum Sound { Crisp, Firm, Soft, Wet }

    [Header("Shape")]
    public Shape shape = Shape.Model;
    public GameObject model; public string meshName = "";
    [Tooltip("which loose part of the model, left to right; -1 all of it")] public int island = -1;
    [Tooltip("turns the model so its long side lies along X and it stands on its base")] public Vector3 turn;
    [Tooltip("longest side in metres")] public float size = 0.09f; public Vector3 stretch = Vector3.one;
    [Header("Cuts")]
    public int slices = 6; public int strips = 3; public int layers = 2;
    [Tooltip("what a slice falls apart into once it is cut again")] public Split split = Split.None;
    [Tooltip("falls apart as soon as it is sliced")] public bool falls;
    [Header("Look")]
    public Texture2D skin; public Texture2D skinNormal; public Color skinTint = Color.white;
    public Inside inside = Inside.Potato; public Texture2D insidePhoto; public Color insideTint = Color.white;
    [Tooltip("how round dice get")] [Range(0, 1)] public float soft = .8f; [Tooltip("sinks together as it cooks")] [Range(0, .6f)] public float slump;
    [Tooltip("smoothness once cooked; -1 keeps the raw one")] public float smoothDone = -1; [Tooltip("colour of edges and pan sides; alpha: how much")] public Color sear = new Color(.72f, .47f, .25f, 0);
    [Range(0, 1)] public float smooth = .3f, smoothCut = .5f; [Range(0, 2)] public float bump = 1f; [Range(0, .4f)] public float glow = .06f;
    public Color cookedSkin = new Color(.95f, .86f, .7f), cookedInside = new Color(1, .95f, .78f);
    [Tooltip("meat: dark and light of the cooked colour (alpha of both 1 to use them)")] public Color cookedDark = new Color(0, 0, 0, 0), cookedLight = new Color(0, 0, 0, 0); [Tooltip("how dark and how light the raw meat is, to spread the cooked colours over")] public Vector2 rampRange = new Vector2(.12f, .55f);
    [Header("Cooking")]
    [Tooltip("seconds to cook through on a good fire")] public float cookSeconds = 18; [Range(0, 2)] public float brown = 1;
    public Color juice = new Color(.8f, .7f, .4f); [Range(0, 1)] public float juiciness = .3f;
    public Sound sound = Sound.Firm;
    [Header("Behaviour")]
    public bool cracks; public bool peels, tears, pours, starch, topping; [Tooltip("stays behind when its dish is tipped; lift it out")] public bool core;

    [Header("Baked (press Bake)")]
    public Mesh whole; public Mesh cells; public Material material;
    public Vector3[] centre; public Vector3[] half; public int[] ix; public int[] iz; public int[] iy;
    [Tooltip("0 solid, 1 loose after a second cut, 2 leaf or shell, 3 stirred bits, 5 the cob inside")] public int[] kind;
    public float[] planeX; public float[] planeZ; public Vector3 bodyHalf;
}
