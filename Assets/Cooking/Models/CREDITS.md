# Cooking test models: sources and licences

Everything here is CC0-1.0 (public domain), except the round 14 rice cooker and two round 15 condiment bottles (CC BY 4.0, see those sections). Files were fetched from Cor's LAN mirror (cc0.cor.home), which mirrors the
original sites below. Nothing here is AI-generated. Textures were resized to 1k or less.

| Folder | What | Source | Licence | Changes |
|---|---|---|---|---|
| bowl02/ | Wooden Bowl 02 (first bowl, "BowlBlue") | Poly Haven, Kuutti Siitonen, https://polyhaven.com/a/wooden_bowl_02 | CC0 | glTF to FBX (tools/gltf_to_fbx.py), 4,666 tris, diffuse and normal 2k to 1k |
| bowl01/ | Wooden Bowl 01 (second bowl, "BowlRed") | Poly Haven, Oliver Harries, https://polyhaven.com/a/wooden_bowl_01 | CC0 | glTF to FBX, decimated 14,122 to 4,000 tris, maps 2k to 1k |
| plate/ | Carved Wooden Plate (the picnic table's plate, Cor 12-02 #14) | Poly Haven, Jan Martens, https://polyhaven.com/a/carved_wooden_plate | CC0 | glTF to FBX, 2,112 tris, maps 2k to 1k |
| knife/kitchen_knife.fbx | Kitchen knife | The Base Mesh, https://www.thebasemesh.com/model-library (mirror id thebasemesh/kitchen-knife) | CC0 | split into Blade and Handle materials, laid flat, pivot at the bolster; 564 tris |
| knife/blade_* | Blade texture | ambientCG Metal 055 A, https://ambientcg.com/a/Metal055A | CC0 | colour and normal 2k to 512 |
| knife/handle_* | Handle texture | ambientCG Wood 049, https://ambientcg.com/a/Wood049 | CC0 | colour and normal 2k to 512 |
| beef/patty.fbx | Raw burger patty | Quaternius Ultimate Food Pack (Oct 2019), BurgerPatty_Raw, https://opengameart.org/content/low-poly-food-pack | CC0 | re-centred, box-projected UVs added (the original has none); 128 tris |
| beef/mince_lump.fbx, beef/mince_crumb.fbx | Ground-beef lump and crumble | made for this scene in Blender (noise-displaced icospheres, scripts in Models/_src~) | CC0 | 1,280 and 80 tris |
| beef/mince_detail.jpg | Mince texture | ambientCG Cold Cuts Set 001 (the salami slice), https://ambientcg.com/a/ColdCutsSet001 | CC0 | cropped, made greyscale so the cook colour tints it |
| potato/potato_flesh.jpg | Cut potato flesh | made for this scene (pale yellow noise) | CC0 | 128 px |

Pairings (low-poly model + mirror texture): kitchen knife + Metal 055 A / Wood 049; Quaternius patty and the mince
meshes + Cold Cuts Set 001.

Also used, loaded by path from the camp's own folders (not copied here; credits there):

- Potatoes: KIRI Engine Fruit and Veg pack, A110_Potato_mid and A144_Potato_mid (Assets/Campsite/Kiri). CC0; KIRI asks
  that the pack is not redistributed or sold as-is.
- Skillet: Poly Haven Brass Pan 01 (Assets/Campsite/Scans/brass_pan_01), the same scan as the camp's pan.
- Table: Poly Haven Wooden Picnic Table (Assets/Campsite/Props/wooden_picnic_table), LOD0 only.

## Picnic-table food (Cor 12-02 #9/#10): food/

Made for this world in Blender and Python from the camp's own CC0 scans and noise; nothing AI-generated, no photos.
Scripts: _src~/make_food_textures.py (atlases, PIL + numpy) and _src~/make_cut_food.py (meshes, FBX, preview renders).

| File | What | Made from | Licence |
|---|---|---|---|
| food/potato/potato_a.fbx, potato_b.fbx | whole (KIRI A110 / A144 Potato mid, decimated to ~680 tris) / 6 slices / 14 dice | KIRI Engine Fruit and Veg (CC0) + made here | CC0 |
| food/tomato/tomato.fbx | whole with calyx / 5 slices / 16 dice | made here | CC0 |
| food/mushroom/mushroom.fbx | whole (KIRI A79 Mushroom mid, decimated, turned cap-up) / 5 cap-and-stem slices / chopped | KIRI + made here | CC0 |
| food/corn/corn.fbx | husked ear / 4 rounds / kernels | made here | CC0 |
| food/lettuce/lettuce.fbx | head (KIRI A96 Cabbage mid, decimated) / 5 torn leaves / shredded | KIRI + made here | CC0 |
| food/chicken/chicken.fbx | breast / 5 strips / cubes | made here | CC0 |
| food/bread/bread.fbx | loaf (ambientCG 3D Bread 001, the camp's Scans/bread_loaf, decimated to 1,200 tris) / 7 slices | ambientCG (CC0) + made here | CC0 |
| food/egg/egg.fbx | egg / cracked fried egg | made here | CC0 |
| food/patty/patty.fbx | burger patty (replaces the Quaternius patty for the table food) | made here, wears beef/mince_detail.jpg | CC0 |
| food/pantry/pantry_*.fbx | 3 ramen packs, rice sack (no longer placed), half-dozen egg carton, foam tray | made here | CC0 |
| food/*/*_albedo.png, *_normal.png | 512 px atlases (2x2 quadrants: skin, cut face, dice flesh, ...) | noise drawn here; skin/leaf/crust patches cropped from the KIRI potato, mushroom and cabbage albedos and the ambientCG bread colour map | CC0 |
| food/pantry/pantry_albedo.png | 1024 px label atlas (generic labels, no brands) | drawn here; lettering in Kenney Future (Kenney Fonts, CC0) | CC0 |

## Picnic-table kitchen (Cor 12-02 #12-#16, round 9)

Scripts: _src~/make_kitchen_textures.py (PIL + numpy) and _src~/make_kitchen_models.py (Blender; reuses make_cut_food.py's
helpers, run it after make_cut_food.py: it overwrites the three sauce bottles).

| File | What | Source | Licence | Changes |
|---|---|---|---|---|
| board/wooden_cutting_board.fbx + _diff_1k / _nor_gl_1k | Wooden Cutting Board (the table's cutting board) | Poly Haven, Kuutti Siitonen, https://polyhaven.com/a/wooden_cutting_board | CC0 | glTF to FBX (Tools/gltf_to_fbx.py), decimated 3,520 to 2,000 tris, maps 2k to 1k |
| food/pantry/pantry_chili_sauce.fbx | hot chili sauce squeeze bottle | The Base Mesh sauce_bottle (mirror id thebasemesh/sauce-bottle) | CC0 | re-UV'd onto the pantry label atlas (label on the front half, green cap); 432 tris |
| food/pantry/pantry_bbq_sauce.fbx | BBQ sauce bottle | The Base Mesh bottle_02 (thebasemesh/bottle-02) | CC0 | re-UV'd onto the pantry atlas (label, black cap); 528 tris |
| food/pantry/pantry_mayo.fbx | mayonnaise jar | The Base Mesh glass_jar_01 (thebasemesh/glass-jar-01) | CC0 | re-UV'd onto the pantry atlas (label, blue lid); 896 tris |
| food/ricecooker/ricecooker_spoon.fbx | rice spoon | The Base Mesh rice_spoon (thebasemesh/rice-spoon) | CC0 | scaled to 0.2 m, bowl turned to +X, one cream plastic colour from the cooker atlas, a Head empty at the bowl; 632 tris |
| ~~food/ricecooker/ricecooker.fbx~~ | rice cooker, lid open, pot of cooked rice (replaced in round 14, see below) | made here (no CC0 rice cooker on the mirror or Poly Haven) | CC0 | 1,760 tris |
| food/ricecooker/ricecooker_albedo.png | 512 px cooker atlas: cream shell, dark plastic, brushed steel, front panel (lamps, button, no lettering); since round 14 only the rice spoon uses it | drawn here from noise | CC0 | |
| food/rice/rice_bits.fbx | a dish's rice dome and the clump on the spoon | made here | CC0 | 366 tris |
| food/rice/rice_albedo.png | 512 px cooked rice grains | drawn here | CC0 | |
| food/bread/bread_slice.fbx | sandwich slice / two halves, on the bread atlas | made here | CC0 | 220 / 232 tris |
| food/<food>/<food>_cut.fbx (tomato, potato, mushroom, chicken, lettuce, corn) | the pieces a whole is cut into (P0..Pn) and each piece diced (D0..Dn): tomato wedges, potato rounds, mushroom slices, chicken strips, lettuce leaves, bare corn cob + kernels (round 6 #15 #33 #34) | made here (Models/_src~/make_r10_food.py) | CC0 | 4 x 220 / 4 x 76 / 3 x 104 / 3 x 156 / 4 x 320 / 364 + 432 tris |
| food/<food>/<food>_cut_albedo.png | 1024 px cut-face atlases (wedge face with locules and seeds, potato flesh + vascular ring, mushroom section with gills, chicken fibres, cob sockets + kernels, leaf with midrib, bread crumb + crust) | drawn here (make_r10_textures.py); potato skin and mushroom cap patches from the KIRI Engine scans (CC0) | CC0 | |
| food/bread/bread_r10.fbx | sandwich-loaf slice (domed top, crust band) and its two halves (round 6 #24) | made here | CC0 | 228 / 120 + 124 tris |
| food/cooked/*_cooked.png | cooked look per food texture (rgb done colour, alpha browning mask) for Campsite/Cook Food (round 6 #22) | made here from the raw textures (KIRI scans for the whole potato, mushroom, lettuce) | CC0 | |
| food/pantry/pantry_cupnoodles.fbx | paper cup of instant noodles with lid and pull tab, generic label (round 6 #16) | made here | CC0 | 600 tris |
| food/pantry/pantry_albedo.png (2048, redrawn) | sauce, mayo and cup noodle labels with drawings, fine print, barcode; generic, no brands (round 6 #17) | drawn here; paper grain ambientCG Paper001 (CC0); lettering Kenney Future / Future Narrow / Rocket (Kenney Fonts, CC0) | CC0 | |

## Round 13 pantry (Cor 12-03 #14 #15 #16)

Scripts: _src~/make_r13_textures.py (PIL + numpy, run first) and _src~/make_r13_models.py (Blender 4.5). Nothing AI-generated.

| File | What | Source | Licence | Changes |
|---|---|---|---|---|
| food/pantry/pantry_chili_sauce_r13.fbx, pantry_bbq_sauce_r13.fbx, pantry_mayo_r13.fbx | the three sauce bottles with UVs the whole way round (front label, back label, cap, bottom) | The Base Mesh sauce_bottle, bottle_02, glass_jar_01 (CC0), via the round 9 FBX | CC0 | new UVs only; 432 / 528 / 896 tris |
| food/pantry/bottle_*_albedo/normal/mg.png | per-bottle 1024 maps: the round 6 label art printed on paper, back label, glass / plastic smoothness | label art drawn here (pantry_albedo.png); ambientCG Paper 001, Plastic 013 A, Porcelain 002 (smudges), https://ambientcg.com | CC0 | composited, 1024 |
| food/pantry/pantry_paper_detail*.png, pantry_foam_detail*.png | detail maps on the cup noodles and the chicken tray | ambientCG Paper 001, Styrofoam 001 | CC0 | grey-centred crops, 512 |
| food/sardine/sardine_tin.fbx | sardine tin: rounded tray with rolled rim, the lid in 8 hinged strips with its ring pull | made here, sized as the Poly Haven Long Life Food scan's tin x 0.8 | CC0 | 758 tris |
| food/sardine/sardine_lid_albedo.png | the lid's "Sardines in tomato sauce" print | Poly Haven Long Life Food (https://polyhaven.com/a/long_life_food), resampled from its 2k colour map; bare side ambientCG Metal 050 B | CC0 | 1024 |
| food/sardine/sardine_tin_albedo/mg/normal.png | tin body: silver wall, lacquered inside, the scan's tin bottom, tomato sauce floor | Long Life Food scan (bottom), ambientCG Metal 050 B, noise drawn here | CC0 | 1024 |
| ~~food/sardine/sardine.fbx + sardine_albedo/cooked/normal.png~~ | one small headless sardine lying on its side, tail fin; raw and cooked looks (replaced in round 14 by the scan, see below) | made here | CC0 | 576 tris, 512 maps |
| cookware/pot_enamel/pot_enamel.fbx + maps | Pot Enamel 01 (the cooking pot), without its lid | Poly Haven, https://polyhaven.com/a/pot_enamel_01 | CC0 | glTF to FBX, lid removed, maps 2k to 1k, arm split into metallic-smoothness and occlusion |
| cookware/bowls/bowl_enamel.fbx, bowl_ceramic.fbx | the two non-wooden bowls | The Base Mesh bowl_01, bowl_02 (CC0), https://www.thebasemesh.com | CC0 | round UVs added (outside / inside); 640 / 576 tris |
| cookware/bowls/bowl_*_albedo/mg/normal.png | blue graniteware enamel with a dark rim and chips; cream glazed ceramic with two blue bands | drawn here; ambientCG Porcelain 001 normal | CC0 | 1024 |

## Round 14 swaps (Cor's picks, 12-03)

Scripts: _src~/make_r14_cooker.py and _src~/make_r14_sardine.py (Blender 4.5), _src~/make_r14_sardine_cooked.py (PIL +
numpy). The sources are not in the repo (download them from the links). Nothing AI-generated.

| File | What | Source | Licence | Changes |
|---|---|---|---|---|
| food/ricecooker/ricecooker.fbx | rice cooker: cooker_body, cooker_panel, cooker_lid (the lift-off lid leaning on the cooker's back), cooker_rice (cooked rice filling the pot) | "National cooker" by biwochan, Blend Swap #29091, https://blendswap.com/blend/29091 | **CC BY 4.0** (https://creativecommons.org/licenses/by/4.0/): credit "National cooker" by biwochan (Blend Swap) | CAD parts joined into 3 objects, hidden faces deleted, back-facing faces flipped, decimated 21,368 to 4,784 tris (+224 rice made here), new UVs on one atlas, new flat colours, lid taken off and leant on the body, logo plate left blank (no brand) |
| food/ricecooker/ricecooker_body_albedo.png, ricecooker_body_mg.png | 1024 atlas: cream enamel, black plastic, aluminium pot, steel lid, dark lid seal, chrome pins, smoky glass, baked ambient occlusion; metallic (R) / smoothness (A) | made here (colours baked in Blender) | CC BY 4.0 (derived from the model above) | |
| food/sardine/sardine.fbx | one whole sardine lying on its side, 9.1 cm, dorsal fin trimmed (three lie side by side in the tin) | "CC0 Sardine, Sardinops melanostictus" by ffish.asia / floraZia.com, Sketchfab, https://sketchfab.com/3d-models/cc0-sardine-sardinops-melanostictus-c62e1491ce5144358bacb09b9b539177 | CC0 | colour chart dropped, decimated 549,274 to 1,323 tris, new UVs |
| food/sardine/sardine_albedo.png, sardine_normal.png | 1024 albedo and tangent-space normal (OpenGL) baked from the scan | the scan above (its two 4k textures and full mesh) | CC0 | |
| food/sardine/sardine_cooked.png | grilled look (rgb done colour, alpha browning mask) for Campsite/Cook Food | made here from sardine_albedo.png | CC0 | |

## Round 15 condiments (Cor 12-03: "we can use the branded ones, just spoof the name")

Scripts: _src~/make_r15_labels.py (PIL + numpy: the parody labels) and _src~/make_r15_condiments.py (Blender 4.5 / 5.0:
evaluated, hidden faces deleted, back faces flipped, decimated, new UVs, colours and the labels baked from the source,
the sauce seen through the glass baked in up to its fill line). The sources are not in the repo (download them from the
links). Real brand names and marks on the labels were replaced with parody names; nothing AI-generated. Parody
lettering: Lato and Roboto Slab (SIL Open Font License, the VRChat SDK's copies).

| File | What | Source | Licence | Changes |
|---|---|---|---|---|
| food/condiments/condiment_tobasko.fbx + _albedo / _mg.png | "Tobasko" pepper sauce, 14.6 cm glass bottle, red cap, neck tag | "Tabasco Sauce" by Efra_lo, Blend Swap #18703, https://blendswap.com/blend/18703 | **CC BY 4.0** (https://creativecommons.org/licenses/by/4.0/): credit "Tabasco Sauce" by Efra_lo (Blend Swap) | 8,080 to 1,399 tris, baked 1024 maps; label wordmark, maker's arc and place line redrawn as "TOBASKO", "McHOSHI & CO.", "BEAR LAKE CAMP"; neck tag redrawn |
| food/condiments/condiment_heinous_ketchup.fbx + maps | "Heinous" tomato ketchup, 20 cm glass bottle, steel cap | "Ketchup Bottle" by genx473, Blend Swap #7702, https://blendswap.com/blend/7702 | **CC BY 4.0**: credit "Ketchup Bottle" by genx473 (Blend Swap) | 19,200 to 1,801 tris, baked 1024 maps; the author's own decals, header line now "Heinous Tomato Ketchup" |
| food/condiments/condiment_flinchs_mustard.fbx + maps | "Flinch's" yellow mustard squeeze bottle, 18.3 cm | "French's Mustard Bottle" by deadfeet, Blend Swap #23778, https://blendswap.com/blend/23778 | CC0 | 23,600 to 1,799 tris, baked 1024 maps; the flag's wordmark and date repainted as "Flinch's" / "Since 1994" |
| food/condiments/condiment_hot_sauce.fbx + maps | "Hot Like Mocha" hot sauce (the table's PH_sriracha), 17 cm | "Hot Sauce Bottle" by ethomson92, Blend Swap #32325, https://blendswap.com/blend/32325 (the author's own label) | CC0 | 27,584 to 1,599 tris, baked 1024 maps |
| food/condiments/condiment_squeeze_ketchup.fbx, condiment_squeeze_mustard.fbx + maps | red and yellow diner squeeze bottles, 20 cm | "Plastic Condiment bottles" by marcdraco, Blend Swap #20124, https://blendswap.com/blend/20124 | CC0 | 6,080 to 1,400 tris each, new UVs, flat plastic colour with baked AO, 512 maps |


## Eating utensils (r33, Cor 12-04 VOD 8:42): utensils/

| File | What | Source | Licence | Changes |
|---|---|---|---|---|
| utensils/fork.fbx | table fork (the shack board's "Fork") | The Base Mesh fork (mirror id thebasemesh/fork, https://www.thebasemesh.com/model-library), via cc0.cor.home | CC0 | none (the R9Utensils patch turns, sizes it to 0.185 m and gives it the knife's steel, Materials/KnifeBlade.mat) |
| utensils/spoon.fbx | table spoon (the shack board's "Spoon", for eating rice) | The Base Mesh spoon (mirror id thebasemesh/spoon) | CC0 | none (R9Utensils: 0.175 m, KnifeBlade steel) |
