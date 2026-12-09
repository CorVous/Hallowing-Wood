// Cor 12-03: "Just edit things in place please." The kits' sceneSaving hooks (campfire, cooking, lights, litter, bags,
// buildings) used to re-place or re-aim things whenever TestForestVRC.unity was saved. They now do nothing unless a
// full regeneration (CampsiteVRC.ExportLocalTest) is running, so saving or uploading the scene never changes it.
// TestForestVRC.unity is the world: edit it in place.
public static class CampsiteAuto
{
    public static bool On;
}
