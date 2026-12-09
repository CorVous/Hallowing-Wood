# Lore props: credits

All CC0 (from Cor's mirror, cc0.cor.home); credit Poly Haven where shown:

- Poly Haven "Wooden Bucket 01" by James Ray Cock (polyhaven.com/a/wooden_bucket_01): `Models/lore_bucket.fbx`, the body
  and the bail split, decimated (1.7k + 0.3k triangles, LOD1 0.4k + 0.1k), and a holed copy with two ragged holes cut
  through the bottom boards. It uses the campfire kit's bucket material (`CampfireTent/Generated/cf_k_bucket.mat`).
- The Base Mesh "padlock" and "key 01" (thebasemesh.com, CC0): `Models/lore_padlock.fbx` (body and shackle),
  `Models/lore_key.fbx`, with the kit's dark steel and a brass tint of it.
- KIRI Engine "A79 Mushroom" scan (KIRI Engine Fruit and Veg pack, CC0; the project's `Campsite/Kiri` copy):
  `Models/lore_mushroom.fbx`, decimated 3.2k -> 360 triangles, 7 cm tall. KIRI asks that the pack is not re-shared as-is.
- Kenney "RPG Audio" (kenney.nl/assets/rpg-audio, CC0): `Audio/lock_rattle.ogg` (metalClick), `Audio/lock_open.ogg`
  (metalLatch).

Prepared by `Tools~/make_lore_models.py` (Blender 4.5). The tree buckets' nails, the hasp and the staple are Unity's
built-in cylinder and cube; the soil, water, moss and grass in the cabin's buckets are the fire kit's and the forest's own.

The dig sites' mound, pit, rim, metal box and note meshes are made in code by `Editor/Patches/R7Dig.cs`. Box texture: the fire kit's dark steel. Soil: the fire kit's bucket dirt. Lid sound: Kenney RPG Audio metalLatch (`Audio/lock_open.ogg`, CC0).

- Old toys in the dig boxes, all CC0: Poly Haven "Carved Wooden Elephant" (polyhaven.com/a/carved_wooden_elephant), decimated 2.75k -> 1.8k tris; KayKit "Holiday Bits" train_locomotive (Kay Lousberg, kaylousberg.com); The Base Mesh "rocket toy 01" and "peg person" (thebasemesh.com). Files: `Models/toys/toy_*.fbx`, prepared by `Tools~/make_r17_toys.py` and `make_r17_toy_textures.py`.
