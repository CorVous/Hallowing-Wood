using UnityEngine;

// Pins a LODGroup to one level (used by the side-by-side LOD line-up).
public class ForceLod : MonoBehaviour
{
    public int lod;
    void Start() { GetComponent<LODGroup>().ForceLOD(lod); }
}
