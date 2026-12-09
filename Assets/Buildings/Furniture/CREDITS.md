# Cabin furniture: credits

All CC0 (from Cor's mirror, cc0.cor.home), credit Poly Haven where shown:

- Poly Haven "Vintage Day Bed" by Aron Łyczek: `bed/` (polyhaven.com/a/vintage_day_bed)
- Poly Haven "Wooden Table 01" by Ethan Place: `table/`, scaled to 1.35 m long, 0.75 m high where it is placed (polyhaven.com/a/WoodenTable_01)
- Poly Haven "Painted Wooden Chair 02" by Kirill Sannikov: `chair/` (polyhaven.com/a/painted_wooden_chair_02)
- Poly Haven "Wooden Bookshelf Worn" by Ulan Cabanilla: `bookshelf/`, decimated 10.1k -> 8k triangles (polyhaven.com/a/wooden_bookshelf_worn)
- Poly Haven "Barrel Stove" by MP: `stove/`, decimated 9.2k -> 6k triangles (polyhaven.com/a/barrel_stove)
- Poly Haven texture "Wood Floor Worn" by Dimitrios Savva: `floor/` (the plank decks and steps) (polyhaven.com/a/wood_floor_worn)

Prepared by `Assets/Shack/Tools~/prep_props.py` (Blender 4.5: joined, transforms applied, origin at the bottom centre,
FBX) and `prep_tex.py` (1024 px; `_ms.png` packs metallic R, occlusion G, smoothness A for Campsite/Prop Fade).
The split logs stacked in the cabins are copies of the camp's own firewood meshes (`Assets/Campsite/Wood`).

## Cabin beds (r32, 2026-12-04)

- Poly Haven "Old Bed Frame" by Luca B: `bed_iron/` frame (polyhaven.com/a/old_bed_frame). Spring deck removed, scaled x0.94, re-baked with its own maps.
- Poly Haven textures (baked into the `bed_*` atlases):
  - Stained Pine, Rough Wood, Oak Veneer 01
  - Hessian 230, Terlenka, Cotton Jersey, Rough Linen
  - Poly Wool Herringbone, Fabric Pattern 05, Fabric Pattern 07
  - Knitted Fleece, Wool Boucle, Curly Teddy Checkered

  (polyhaven.com/a/<id>: stained_pine, rough_wood, oak_veneer_01, hessian_230, terlenka, cotton_jersey, rough_linen, poly_wool_herringbone, fabric_pattern_05, fabric_pattern_07, knitted_fleece, wool_boucle, curly_teddy_checkered)
- ambientCG Fabric 005 and Fabric 006 (ambientcg.com/a/Fabric005, Fabric006): mattress ticking and the cot pillow.
- The bunk, plank-frame, log and cot beds, and all the mattresses, pillows and blankets, were modelled in Blender for this project by `Tools~/build_beds.py`. No AI-generated assets.

For the world description / kiosk: Poly Haven is already credited there. Nothing CC-BY was used.
