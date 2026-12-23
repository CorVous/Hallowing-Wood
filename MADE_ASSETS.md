# Campsite world: assets made for the project (to replace later)

Everything in the Campsite Unity project (`D:\VRChat Worlds\Campsite\Unity`) that was made here by a script, a
generator or by hand-coded primitives, rather than taken from a pack or Cor's CC0 mirror (cc0.cor.home).
None of it is AI-generated: every item is plain code (Blender Python, numpy, Unity editor scripts) or a tree
generator, and the script that makes it is named so it can be re-run or deleted.

Checked against the project on 2026-11-30 (git master bc951d6). Paths are relative to `Unity/Assets/` unless
they start with `tools/`, `wood/` or similar, which are in `D:\VRChat Worlds\Campsite\`.

**Rule for every thread from now on: anything you make (mesh, texture, sound, placeholder, shader look) gets a
row here in the same commit.** Pack and CC0 assets go in the kit's CREDITS.md instead.

Priority: **1** = clearly a stand-in, players will notice. **2** = made from scratch but looks the part.
**3** = generated from CC0 sources (fine to keep).

---

## 1. Placeholders (primitive shapes, meant to be swapped)

| Pri | Item | Path | What it is | Where it's used | Replace with |
|---|---|---|---|---|---|
| 1 | Camp tent (forest scene) | `Campsite/Generated/tent.asset`, `tent.mat` (made in `Editor/CampsiteBuild.cs`) | Orange flat-colour tent mesh | Camp in TestForestVRC, beside the fire | Cor's own tent model (planned) |
| 1 | Points Board items: innertube, pool noodle, fire starter, coal bag, wagon, firewood stack | `Editor/CampsitePlaceholders.cs` (`PH_*` objects), `Campsite/Generated/ph_*.mat`, `ph_torus.asset` | Cubes, cylinders, spheres and a script-made torus in flat colours (some wear ambientCG materials) | Row on the dirt by the tent | CC0 models from the mirror (Quaternius/KayKit/Base Mesh shapes retextured with Poly Haven or ambientCG), or Cor's models |
| 1 | Food stand-ins: rice bag, sriracha, BBQ sauce, mayo, top ramen, eggs, chicken breasts, hamburger patties, corn, tomatoes | same file, `ph_*.mat` | Primitives in flat colours | Picnic table | KIRI food scans on the mirror (check which foods it has), Quaternius Ultimate Food Pack for packaged items |
| 1 | Cooking test fire | `Cooking/Editor/CookingTestBuild.cs`, `Cooking/Materials/Stone.mat`, `Coals.mat`, `Log.mat`, `Flame.mat`, `Ground.mat` | Stone ring of spheres, coal disc, log cylinders, flame spheres, plane ground | CookingTest.unity only (the campsite world's cooking spot cooks over the campfire kit's real fires instead) | Nothing needed in the campsite world; delete with the test scene |
| 1 | Sliced and diced potato | `Cooking/Editor/CookingTestBuild.cs` | Cylinder slices and cube dice wearing the made potato-flesh texture | Cut potatoes (cooking test and campsite cooking spot) | Cut meshes made from the KIRI potato scan (split the scan in Blender) |
| 2 | Fire-kit fallbacks | `CampfireTent/Editor/CampfireSetup.cs` (`Part(... PrimitiveType ...)`) | Primitive lighter, matchbox, match, flint, steel, bucket; only used when the CC0 model file is missing | Normally not shown (CC0 models load instead) | Nothing needed; delete the fallbacks if wanted |
| 2 | Kitchen roll paper and torn sheet | `CampfireSetup.cs` (cylinder paper, flap and sheet quads) | Primitive cylinder and flat cubes wearing ambientCG Paper 001 | Tear-off kitchen roll | Base Mesh toilet roll is already the shape; a thin CC0 paper sheet mesh would do |

## 2. Made from scratch (look fine, but not from a pack)

| Pri | Item | Path | What it is | Where it's used | Replace with |
|---|---|---|---|---|---|
| 1 | Fire crackle loops | `CampfireTent/Audio/fire_crackle_small.ogg`, `fire_crackle_big.ogg` (made by `CampfireTent/Tools~/make_sounds.py`) | Filtered noise with random pops | Every fire, small and big loop by heat | A real CC0 campfire recording (Freesound CC0, Sonniss GDC bundle) |
| 1 | Fire ignite whoosh | `CampfireTent/Audio/fire_ignite.ogg` (same script) | Filtered noise whoosh | Fire catching | CC0 recording |
| 2 | Partly-made sounds | `match_strike.ogg`, `lighter_click.ogg`, `water_hiss.ogg` | Kenney CC0 clips with a script-made flare or sizzle mixed in | Match, lighter, water on fire | CC0 recordings of the real thing |
| 2 | Litter: every trash piece, trash grabber, trash bag | `Litter/Models/litter.fbx` (made by `Litter/_src~/make_litter.py`) | Modelled from scratch in Blender by script | 640 pieces along the trails, grabbers, bags | CC0 trash models on the mirror (Quaternius, Kenney, Base Mesh), keeping the atlas idea |
| 2 | Litter labels and prints | `Litter/Models/litter_albedo.png`, `litter_normal.png`, `litter_mask.png` (made by `litter_textures.py`) | Script-drawn labels over ambientCG Cardboard001, Paper003, Foil001, Plastic006 | All litter | Keep the scans; redraw labels by hand if they read badly |
| 2 | Firewood round, halves, quarters, three sticks, pine cone | `Campsite/Wood/firewood.fbx` (made by `tools/make_wood.py`) | Modelled from scratch (12-02: irregular oval rounds, bark lip, off-square chainsaw ends, wavy shared split faces, sharp normals at every face change); bark `Campsite/Wood/wood_bark*.png` from Poly Haven pine_bark | Woodpile, chop blocks, sticks and cones on the trail sides, all fuel for the fire | Poly Haven or ambientCG log scans (cut into pieces), ambientCG 3D stick scan (already used for one stick), a CC0 cone scan |
| 3 | Wood end grain and split-face textures | `Campsite/Wood/wood_end.png`, `wood_end_nor.png`, `wood_split.png`, `wood_split_nor.png` (made by `tools/wood_textures.py`) | 12-02: ambientCG TreeEnd004 scan warped round its pith + drawn drying cracks; split face from ambientCG Wood046 grain + drawn fibres | Firewood cut faces | ambientCG / Poly Haven wood end-grain and split-wood textures |
| 2 | Pine cone texture | `Campsite/Wood/pinecone.png` (in `make_wood.py`) | Procedural | Pine cones | Comes with a cone scan |
| 2 | Moss mounds and oxalis patches | `Campsite/Wood/groundcover.fbx` (made by `tools/make_groundcover.py`) | Lumpy cushions and heart-leaf clusters modelled by script | Terrain details on the damp forest floor (`detail_moss_mound_*`, `detail_oxalis_patch_*`) | Poly Haven moss_01 (already in) for mounds; a CC0 clover or sorrel scan for oxalis |
| 2 | Oxalis leaf texture (12-03: now a leaflet cut from the Poly Haven Shrub Sorrel 01 scan, colour + normal, `oxalis_leaf_nor.png`) | `Campsite/Wood/oxalis_leaf.png` (made by `tools/oxalis_texture.py`) | Procedural heart-shaped leaflet | Oxalis patches | Comes with a scan |
| 2 | Moss carpet texture | `Campsite/Ground/moss_carpet_wet_2k.png`, `moss_carpet_nor_gl_2k.png` (made by `tools/moss_texture.py`) | Procedural moss cushions | Terrain moss carpet layer, moss mounds | ambientCG Moss 001/003/004 (already in the project) |
| 2 | Cook colours (raw, cooked, browned, charred) | `Cooking/Scripts/CookFood.cs` (`CookColor`), values set in `Cooking/Editor/CookingTestBuild.cs` | Script tint over the food textures by a MaterialPropertyBlock | Potatoes and beef as they cook, test scene and campsite cooking spot | Per-state textures (cooked/charred scans) if the tint looks flat |
| 2 | Raw mince lump and crumbs | `Cooking/Models/beef/mince_lump.fbx`, `mince_crumb.fbx` (made by `Cooking/Models/_src~/make_food_meshes.py`) | Noise-displaced spheres; texture is ambientCG Cold Cuts | Beef in the cooking test and the campsite cooking spot | A CC0 ground-meat scan, or KIRI food scan if one appears |
| 2 | Potato flesh texture | `Cooking/Models/potato/potato_flesh.jpg` (made by `make_textures.py`) | 128 px pale yellow noise | Cut potato | Photo crop of a cut KIRI potato or a CC0 food texture |
| 2 | Coal disc and dirt mound meshes | `CampfireTent/Generated/cf_disc.asset`, `cf_mound.asset` (made in `CampfireSetup.cs`) | Simple procedural discs; coals wear ambientCG Lava 002 | Coal bed, shovelled dirt | Fine as is, or a CC0 ash/dirt pile scan |
| 2 | Water and lake surfaces | `Campsite/Generated/river.asset`, `lake.asset` (made in `CampsiteBuild.cs`) | Ribbon mesh, and a flat 4 m grid sheet following the irregular lake outline (CampsiteLayout.LakeDist, 12-02), under Mochie Water | River and lake | Nothing needed (just surfaces) |
| 2 | Road sign faces and park signs | `Road/Textures/road_signs.png` + `.txt` (made by `road/tools/make_signs.py`; board map by `road/tools/board_map.py`) | MUTCD shapes and colours drawn by script (stop, speed 15, one way, do not enter, trail crossing with a drawn hiker, park shuttle); routed park signs (entrance "Fir Hollow Campground", registration, host, Loop A, walk-in, restroom, fees, site numbers) as cream letters on Poly Haven dark_wooden_planks; the kiosk board is a script-drawn campground map and rules. Letters rendered from Windows fonts (Bahnschrift, Georgia Bold) | All road signs, kiosk board | Redraw in a CC0/OFL highway font (e.g. Overpass) if wanted; the campground name is a placeholder |
| 2 | Road meshes and paint | `Road/Generated/road_*.asset`, `junction_*.asset`, `turnaround.asset` (made by `Road/Editor/CampsiteRoadBuild.cs`), shader `Road/Shaders/Road.shader` | Strips along the graded road lines; centre lines, edge lines, crosswalk and stop bar painted in the shader over Poly Haven asphalt_02 | Park road, campground road, Loop A, junctions, turnaround | Nothing needed |
| 2 | Lantern and street lamp glow | `Lights/Generated/light_*_glass_on.mat`, `light_*_glass_off.mat`, `light_streetlamp_bulb_on/off.mat`, `light_wooden_glass_off.mat` (made in `Lights/Editor/CampLightsSetup.cs`) | Flat-colour see-through glass with a warm emission when lit, plain when out; the bulb is a flat emissive colour | Hurricane and wooden lanterns, street lamps | A flame/mantle texture or a flickering flame card if the plain glow reads flat |
| 2 | Lights on the ground and road | `Lights/Shaders/CampsitePointLights.cginc`, used by `Campsite/Shaders/TerrainAO.shader` and `Road/Shaders/Road.shader` | Adds VRC Light Volumes point lights (diffuse + wet specular) to the terrain and road as emission | Terrain and roads under lamps and lanterns | Nothing needed |
| 1 | Lantern crate layout | `Lights/Editor/CampLightsSetup.cs` (`CrateSpot`) | Two of the forest's Poly Haven wooden crates with a display lantern on each lid; Interact hands out a lantern | Walk-in trailhead and camp | A proper lantern rack or hooks board if wanted |
| 1 | Day/night switch | `Lights/Editor/CampLightsSetup.cs` (`Switch`) | Cube timber post with a cube switch box and lever (road wood and locker-green materials); Interact fades every light for everyone over a minute | Beside the camp lantern crates | A real switch box or a CC0 electrical box model; or nothing once the day-night cycle runs on its own |
| 3 | Green light post (Gatsby dock) | `Lights/Editor/CampLightsSetup.cs` (`GreenLight`), `Lights/Generated/light_green_glass_on.mat` | Timber post (12-21: camp-built model, road wood material) holding the hurricane lantern scaled 1.3x behind script-made green emissive glass; the dock is the forest's Poly Haven modular_wooden_pier sections | End of a small dock on the far (east) shore of the lake | A CC0 dock post or mooring piling; a real green dock lamp model |
| - | Camp-built models: food lockers, bear bin, vault toilet, bollards, tent-pad timbers, shuttle pad, sign posts, notice board frames, supply counter, tape shelf, marshmallow bags, green-light post, bucket post, wagon cushions, cabin hasp | `Campsite/Props/CampBuilt/camp_built.fbx` (`Tools~/make_camp_built.py`, `Editor/Patches/CampBuiltSwap.cs`) | Modelled from scratch in Blender by script (12-21), same outer sizes and the same `road_*` and existing materials as the cubes they replaced; no new textures | Campground road, sites, trailhead, supply shed, dock, pier cabin | - |

## 3. Generated from CC0 sources (fine to keep, listed so nothing is hidden)

| Item | Path | How it was made | Where it's used |
|---|---|---|---|
| Douglas firs (6 variants + big tree) and their LODs | `Campsite/Generated/fir_*_LOD*_merged.asset` and `fir_*_impostor_quad.asset`, textures in `Campsite/Trees/` | 12-16 regrow: own whorl grower (`Tools/pines/grow_fir2.py`), whole boughs composed from Poly Haven fir twigs (CC0) at life-size needles and baked to cards (`bake_boughs.py`, `pack_boughs.py`), ambientCG Bark001 (CC0) tinted brown, crown shading in vertex colour, no inner core; swapped in place with `unity_swap.cs.txt` (the old `fir_*.fbx` are not used) | The whole forest |
| Needle card atlas | `Campsite/Trees/fir_albedo.png`, `fir_normal.png` | Renders of Poly Haven fir_tree_01 twigs | Tree needles |
| Tree impostors | `Campsite/Trees/fir_*_imp_albedo.png`, `_imp_normal.png`, `_impostor.json` | Rendered from the trees (`tools/bake_impostor.py`) | Far trees |
| Wet ground textures | `Campsite/Ground/*_wet_2k.png` (except moss_carpet) | Poly Haven / ambientCG colour darkened by script, smoothness from their maps | Terrain layers |
| Ground AO map | `Campsite/Generated/ground_ao.png` | Baked from the scene (`Editor/CampsiteGroundAO.cs`) | Terrain |
| Fern clumps and carpet patches | `Campsite/Generated/fern_clump_*`, `carpet_open_*`, `carpet_shade_*` | Poly Haven ferns and ground cover merged into shared meshes | Trail sides and forest floor |
| Scorch decal | `CampfireTent/Textures/scorch_albedo.png` | Poly Haven Burned Ground 01 with a script-made ragged round alpha | Ground under a fire |
| Mince detail texture | `Cooking/Models/beef/mince_detail.jpg` (made by `Cooking/Models/_src~/make_textures.py`) | ambientCG Cold Cuts Set 001 salami slice, cropped and made greyscale so the cook colour tints it | Beef lump, patty and crumbs |
| Cooking materials | `Cooking/Materials/*.mat` (made in `Cooking/Editor/CookingTestBuild.cs`) | Standard materials on the CC0 textures: BowlWood01/02, BrassPan, KnifeBlade/Handle, Mince, PotatoFlesh, Potato_A110/A144 (KIRI), TableTop/Bottom (Poly Haven picnic table). Stone, Coals, Log, Flame, Ground are the test fire's flat colours (section 1) | Cooking test scene and the campsite cooking spot |
| Light wood | `CampfireTent/Textures/wood_light_albedo.jpg` | Poly Haven Fine Grained Wood brightened | Match sticks |
| Hurricane lantern and street lamp meshes | `Lights/Models/light_hurricane.fbx`, `light_streetlamp.fbx`; maps `Lights/Textures/*` | Poly Haven Lantern 01 and Street Lamp 01 decimated by script (`Lights/Tools~/prep_lights.py`), maps resized and packed (`prep_tex.py`) | Lanterns (pickups, crates), street lamps along the roads |

## 4. Code that draws things (no art file to replace)

- Shaders written for the project: `Campsite/Shaders/Bark`, `Core`, `Foliage`, `Impostor`, `MossyProp`,
  `TerrainAO`, `FogSheet`, `CampsiteLV.cginc`. Since commit fa48c53 the trees run on a copy of Mochie Standard
  with LOD cross-fade; which of these shaders are still in use was not checked one by one.
- Cooking Udon scripts `Cooking/Scripts/CookKitchen.cs`, `CookFood.cs`, `CookVessel.cs`, `CookKnife.cs` (behaviour
  only; the cook tint is listed in section 2). The cooking spot is placed in the campsite world by
  `Cooking/Editor/CookingInstall.cs` (picnic table beside the fire pit, skillet on the pit), built by the same
  `CookingTestBuild.BuildSpot` as the test scene.
- Fire flames, smoke, sparks, fizzle, dirt spray and bucket pour are Unity particle systems tuned in
  `CampfireSetup.cs`, using Unity's built-in default particle texture. Replace with a CC0 flame flipbook if they
  look thin in VR.
- `Editor/CampsiteBuild.cs` still has a `BuildFog()` (fog sheet quads with `fog_sheet.mat`) that nothing calls;
  the scene uses RED_SIM fog instead.
- Ground seating `Editor/CampsiteSeat.cs` (2026-12-01): no art, it only moves things. Fern clumps, shrub/nettle/
  sapling clumps, carpet patches, floor logs/rocks/stumps, site tables, fire rings, tent-pad timbers and the
  shuttle pad are tilted toward the slope (capped per kind) and dropped until every plant or leg touches the
  ground. Menu "Campsite > Re-seat ground objects on the terrain" redoes it on an open scene after a terrain edit.
  Fallen logs are also turned (or dropped) until no part is within 1.7 m of a standing trunk
  (`CampsiteSeat.ClearLogsFromTrunks` for already built scenes).
  Test helpers: `Editor/CampsiteGroundAudit.cs` (float report to `Campsite/_ground_audit.txt`) and
  `Editor/CampsiteSeatShots.cs` (old vs new renders to `Campsite/renders/seat`).
- Fog depth guard (2026-12-01): `Tools/redsim_fog_depthguard.py` patches the RED_SIM VRCLV Fog resolve shader in
  place (the shader stays gitignored; the script holds only the few-line patch). The fog ended each ray at the camera
  depth texture, so anything drawn but missing from it (avatar materials without a ShadowCaster pass, some avatar
  shaders) was fogged as if it were the scenery behind it. Now the fog writes that depth as SV_Depth with ZTest
  LEqual, so pixels with something nearer in the real z-buffer keep their own color. Re-run the script after every
  re-import of VRCLV Fog. Global `_UdonFogNoDepthGuard = 1` turns it off for A/B tests.
  Test kit: export flag `-fogAvatarTest` (CampsiteVRC: two players placed 24 m apart in camp, a grey Standard cube
  and a red `Generated/fogtest_unlit.mat` cube that is not in the depth texture by each, `Scripts/FogDepthTest.cs`
  flipping the guard every 20 s); run with `Campsite/tools/fog_avatar_test.sh <outdir>` (2 desktop clients, 130 s).
  It overwrites TestForestVRC.unity: re-run `ExportLocalTest -forUpload` afterwards.
- `CampsiteVRC.ExportLocalTest` now records the VRCWorld descriptor's prefab overrides before saving; before that,
  the spawn list (the bus seat spawns) was silently dropped and everyone spawned at the descriptor's own spot.

## 5. Not redistributable: never commit, never share

| Item | Where | Note |
|---|---|---|
| RED_SIM GPU Rain, VRCLV Fog | `Unity/Assets/RED_SIM/` (gitignored, confirmed not tracked), packages in `Campsite/source/redsim_private/` | Paid assets; licence forbids sharing the files. Used for rain and the lake fog. |
| RED_SIM GPU Snow | `D:\VRChat Worlds\GPUSnow_v.1.1.0_by_RED_SIM.zip` and `source/redsim_private/` | Not imported yet. Same rule. |
| Zips in the worlds folder | `D:\VRChat Worlds\GPU_Rain_...zip`, `VRCLV_Fog_...zip`, `GPUSnow_...zip` | Outside any repo; keep it that way. |
| KIRI Engine food scans | `Campsite/Kiri/` | CC0, but KIRI asks that the pack is not re-shared as-is. Fine inside the world; don't publish the folder in a public repo. |

## 6. From packs and the CC0 mirror (fine as they are)

Listed in full in the kit credits, not repeated here:

- `CampfireTent/CREDITS.md`: Poly Haven, Quaternius, KayKit, The Base Mesh, ambientCG, Kenney sounds.
- `Cooking/Models/CREDITS.md`: Poly Haven bowls and plate, Base Mesh knife, Quaternius patty, ambientCG.
- `Litter/_src~/CREDITS.md`: ambientCG scans used in the atlas.
- `Road/CREDITS.md`: Poly Haven asphalt_02, dark_wooden_planks, gravel_road; site tables and fire rings reuse the forest's Poly Haven picnic table and stone fire pit.
- `Lights/CREDITS.md`: Poly Haven Lantern 01 and Street Lamp 01; reuses the tent kit's Wooden Lantern 01 and the forest's Wooden Crate 01.
- **CC BY 4.0, credit required:** sleeping bags `SleepingBags/Models/sleeping_bag.fbx` = "Sleeping bag" by Tactical_Gamer (Sketchfab 8098c046), Cor's pick 2026-12-02. Recoloured: the shell is its own submesh, tinted per colour (green, navy, red, mustard, brown, grey) over one shared grey-shell albedo (`SleepingBags/Tools~/bag_textures.py`, `prep_bag.py`); see `SleepingBags/CREDITS.md`. 12 synced pickups in a pool, handed out by two pallet piles (cubes, `CampBagsSetup.Pile`) beside the lantern crates. Credited on the kiosk board and in the world description.
- **CC BY 4.0, credit required:** shuttle bus `Road/Models/bus_kurtisc.fbx` = "Transit Bus | One Service Door" by KurtisC (Blend Swap 24695), cut down by `road/tools/bus_reduce.py`. Credited on the kiosk board; put it in the VRChat world description on upload.
- Forest (`Campsite/Props`, `Campsite/Ground`, `Campsite/Scans`, `Campsite/Sky`): Poly Haven props, ground and
  sky scans; ambientCG materials and the 3D stick; KIRI potato, mushroom, cabbage. The forest folder has no
  CREDITS.md yet (worth adding).
- Footbridges `Campsite/Bridge/` = OS3A "Bridge01" (Polygonal Mind, avatar-garden pack, CC0) from the mirror, Cor's pick 2026-12-01; converted by `Unity/Tools/os3a_bridge_convert.py` (Blender: joined, centred, maps saved as PNG), stretched per crossing in `CampsiteBuild.BuildBridges`. Replaced the Poly Haven pier sections.
- Mochie shaders (MIT), Light Volumes, UdonSharp, VRChat SDK.
- **CC BY 4.0, credit required:** boulders `Boulders/Models/boulder_*` = nine Sketchfab photo scans (Cor 12-02 left the picks to Claude; list and authors in `Boulders/CREDITS.md` and `CampBoulders.CREDITS`). Cut down by `rocks_draft/tools/prep_rocks.py` (Blender: scanned ground patch trimmed, ground at y=0, decimated LODs 6000/1500/400 tris, textures at most 2k); scattered by `Boulders/Editor/CampBoulders.cs` from `CampsiteBuild`. No AI-tagged models. Credit on the kiosk board and in the world description on upload.

## Added 2026-12-02 (round 2 of Cor's VR notes, commit 8816c7e)

| Priority | What | Files | How | Where | Replace with |
|---|---|---|---|---|---|
| 2 | Paper towel roll (paper + cardboard core) | `CampfireTent/Models/kit_towel_roll.fbx` (made by `campfire_assets_draft/tools/make_towel_roll.py`, copy in `CampfireTent/Tools~/`) | Modelled from scratch: wound layers, 1.5 mm core tube | Campfire kit under the tarp | A CC0 paper towel scan |
| 2 | Paper towel textures | `CampfireTent/Textures/paper_roll_albedo.png`, `paper_roll_normal.png`, `paper001_normal.png`, `paper001_albedo.jpg` (made by `towel_textures.py`) | Procedural quilted emboss, perforation lines, end spiral; sheets' albedo from ambientCG Paper001 | Roll and torn sheets | Scanned paper towel texture |
| 2 | Open-top trash can (shell + fill heap) | `Litter/Models/litter.fbx` objects `can_shell`, `can_fill` (made by `litter/tools/make_litter.py`) | Lathe-modelled from scratch on the litter atlas | 4 cans at the cleanup spot | A CC0 garbage can model |
| 2 | Switch/teleport board face | `Lights/Textures/switch_labels.png` (made by `Lights/Tools~/switch_labels.py`, Lato font OFL) | Text drawn with Pillow | Board at camp | Keep, or Cor's own sign art |

## Added 2026-12-02 (swimming, `Assets/Swim`)

| Pri | Item | Path | What it is | Where it's used | Replace with |
|---|---|---|---|---|---|
| 3 | Swim sounds: 3 splash-ins, splash-out, swim-stroke loop, underwater loop | `Swim/Audio/*.ogg` (cut with ffmpeg; recipe and sources in `Swim/CREDITS.md`) | Cut from Freesound CC0 recordings: trimmed, mono, loudness-matched, loops cross-faded | Going in and out of the lake (everyone hears it), swimming at the surface, head under the water | Nothing needed |
| 3 | Underwater look | `Swim/Generated/underwater.mat` (made in `Swim/Editor/CampsiteSwim.cs`) | Copy of Mochie's Underwater Visuals sample material (MIT) with the lake's green-brown tint and a 2.5 m fog radius; reuses the lake water's caustics array | Screen effect while the head is under the lake (PC only) | Tune the colours by eye |
| 4 | Lake depth grid | `Swim/Editor/CampsiteSwim.cs` (baked into the SwimPlayer on the "Swim" root) | Water depth every 1.5 m from CampsiteBuild.GroundY, so the runtime knows where swimming starts | Swimming | Nothing needed |
| - | Pitchable dome tent (redesigned from scratch 12-21) | `CampfireTent/Models/tent_pitch.fbx`, `tent_parts.fbx`; `Textures/tent_body_*`, `tent_ripstop_normal.png`, `tent_fabric_*`; `Generated/cf_tent2_*.mat` (`CampfireTent/Tools~/make_tent.py` + `tent_geo.py` in Blender 4.5, `make_tent_tex.py` with numpy/PIL; swapped in by `Editor/Patches/TentRedesign.cs`) | Two crossed poles with four crisp panels, roof cap with brow and dark binding, D door with zipper and window, bound mesh windows with rolled storm flaps, gear pockets, bathtub floor; jointed poles with clips and hub; corner tabs with grommets and buckle; shepherd's-hook stakes; compression sack; strapped folded poles; layered roll; ceiling strap for the lantern; ring-and-arrow markers over the grommets (`tent_mark`, `Editor/Patches/TentMechanics.cs`). Blend shapes for half raised and lying. Mesh names and grab points kept. 18.5k triangles pitched, 7.9k for the parts. `Tools~/tent_render.py` only previews the old model | 20 tent kits | - |

## Mirror materials (2026-12-02, `Editor/CampsiteMaterials.cs`, maps in `Campsite/MirrorMats/`, credits there)
Flat-colour stand-ins now wear CC0 ambientCG PBR sets from cc0.cor.home, tinted to their old colour (applied by `CampsiteMaterials.Apply` at export):
- Shuttle bus: paint, seat moquette, seat frames, rubber floor, lining panels, poles, metal, tyres/seals, trim (Plastic013B, Fabric027, Paint004, Rubber004, Metal050B) on shader `Campsite/Vertex AO PBR`; the bus FBX now has box-projected UVs (`road/tools/bus_reduce.py -boxuv`, always pass it on rebuilds). Glass, lights, sign and plate unchanged.
- Road props: galvanised posts / fee tube (Metal050B), bear lockers, bins and trim, vault toilet door (Paint004), kiosk and toilet roofs (CorrugatedSteel003). Camp-built models since 12-21.
- Log cabin (bld_19): dark stained oak trim and door (Wood077), stainless parts (Metal050B).
- Campfire kit: tarp (Fabric038), shovel dirt (project mud_forest), tent grip (Plastic013B).
- Points Board / food stand-ins: firewood (project bark/end-grain), coal (Asphalt033), bottles, caps, ramen, tray (Plastic013B), egg carton (Paint004), rice sack (Fabric010), patties (mince texture); forest-camp tent (Fabric038, box UVs). Shapes still primitives.
- Still flat on purpose: eggs, chicken, tomatoes, corn, husks (want KIRI scans); tent2 small parts; glass, bulbs, board buttons, water.

## Added 2026-12-02 (round 3 of Cor's VR notes)
| Priority | What | Files | How | Where | Replace with |
|---|---|---|---|---|---|
| 3 | Ash bed texture | `CampfireTent/Textures/ash_scorch_albedo.png` (made by `CampfireTent/Tools~/make_ash_texture.py`) | Recoloured from the kit's Poly Haven Burned Ground 01 scorch (CC0) with seeded noise | Grows under a fire after ~75 s of burning | Fine to keep |
| 2 | Pool noodle | `Campsite/Generated/ph_noodle.asset`, `ph_noodle_foam_albedo.png`, `ph_noodle_foam_normal.png` (`CampsitePlaceholders.NoodleMesh/NoodleMat`) | Script-made fluted hollow tube, procedural closed-cell foam maps | Points Board row | A scanned noodle |
| 3 | Trash can shell | `Litter/Models/trash_can.fbx` + `trash_can_*.png` | Poly Haven "Metal Trash Can" (GurJas Studios, CC0) fitted to the old can size (make_can.py / make_can_tex.py in mech/r5world/trash) | 4 cans at the cleanup spot | Keep |
| 3 | Sizzle loop | `Cooking/Audio/sizzle.ogg` | Cut from Freesound 239639 by applauseav (CC0), 8 s crossfaded loop | Skillet | Keep |
| 3 | Wind bed | `Ambience/Audio/bed_wind.ogg` | bed_night low-passed at 1.5 kHz (removes its small birds) | Night and rain ambience | Keep |
| - | Tree trunk colliders | `Editor/CampsiteTreeColliders.cs` (export pass) | Capsules from each tree's LOD0 bark | Every forest tree | - |
| - | Bus poles | `road/tools/bus_reduce.py` extends the two floating ceiling poles to the floor (`-keepfloat` for the old cut) | | Shuttle bus | - |
| - | Cut picnic-table food (potato, tomato, mushroom, corn, lettuce, chicken, bread, egg, patty, pantry packs) | `Cooking/Models/food/**`, `Cooking/Models/_src~/make_cut_food.py`, `make_food_textures.py` | Blender + PIL from KIRI/ambientCG CC0 scans and noise; full list in Cooking/Models/CREDITS.md | Picnic-table food, cooking | Keep |
| - | Light Volumes include | `Campsite/Shaders/CampsiteLV.cginc` + LV in PropFade, MossyProp, VertexAOPBR; `Editor/CampsiteLvMaterials.cs` (export pass) | Hand-written shader code | Every lit material reads VRC Light Volumes | - |
| - | Green light glow card | `Lights/Shaders/CampGlowCard.shader` | Hand-written shader, fades in with distance | Green light on the dock | - |
| - | Options board UI sprite | `Lights/Textures/ui_round.png` (`Lights/Tools~/ui_sprites.py`) | PIL rounded-rect 9-slice | Flat UI options board | - |
| - | Credits board | `Lights/Editor/CampCreditsBoard.cs` | uGUI text board built in code | By the bus | - |
| - | World thumbnail | `road/out/thumbnail_ai.png` (`road/tools/thumb_shots.cs`) | Editor render of camp + Cor's AI inside badge | VRChat world image | - |
| - | Collider meshes | `Campsite/Generated/col_*.asset`, `Boulders/Generated/col_*.asset` (`CampsiteBuild.ColliderMesh`) | Readable copies of prop LOD1 / boulder LOD0 meshes | Rock, stump, log, boulder colliders | - |
| - | Rain lake mask | `Lights/Generated/rain_lake_mask.asset` (`CampLightsSetup.RainLake`) | 120x120 R8 from CampsiteLayout.LakeE | Rain stops at the lake surface | - |
| - | Tent ghost shader | `CampfireTent/Shaders/TentGhost.shader` | Hand-written unlit see-through + rim | Ghost stakes, handle glow | - |
| - | Tent straps and unroll sheet | `CampfireTent/Generated/tent_strap_*.asset`, `tent_sheet_0..25.asset`, `cf_tent2_roll.mat`, `cf_tent_glow.mat`, `cf_tent_ghost_*.mat` (`TentSetup`) | Procedural meshes in code | Pull tabs, door tab, unrolling fabric | - |
| - | Rice cooker, rice, bread slice | `Cooking/Models/food/ricecooker/*`, `food/rice/*`, `food/bread/bread_slice.fbx` (`_src~/make_kitchen_models.py`, `make_kitchen_textures.py`) | Blender + PIL noise | Picnic-table rice cooker, rice in dishes, bread slices | Keep |
| - | Tent solid colliders | `CampfireTent/Generated/tent_solid_{walls,door,roof}.asset` (Editor/Patches/R6Tent.cs) | Collision-only dome meshes | Standing tent walls/door/roof | - |
| - | Skinned pool noodle | `Campsite/Props/Noodle/noodle_skinned.asset` (R6World) | ph_noodle skinned to 9 bones | Floppy noodle (PhysBone) | - |
| - | Wagon material | `Campsite/Props/Wagon/wagon_wood.mat` (R6World) | Prop Fade + Quaternius WoodTrim | Hand cart | - |
| 2 | Kindling wedges | `Campsite/Wood/kindling.asset` (R6Fire) | 30 deg wedges with firewood textures | Kindling from quarters | A CC0 split-wood scan |
| 2 | Fire starter puck | `CampfireTent/Generated/cf_starter_puck.asset`, `cf_k_starter_puck.mat` (R6Fire) | Rounded cylinder, OSB texture | Fire starters | A CC0 fire-starter model |
| 3 | Matchbox parts | `CampfireTent/Generated/cf_matchbox_parts.asset` (R6Fire) | Quaternius matchbox split | Matchbox count | - |
| - | Fuel Char shader | `CampfireTent/Shaders/FuelChar.shader`, `Textures/char_cracks_ms.png` (Tools~/make_char_texture.py) | Char + ember glow shader, noise mask | Everything burning | - |
| - | Red match heads | `CampfireTent/Generated/cf_k_match_head_red.mat` | Tinted material | Matches | - |
| - | Cut food pieces | `Cooking/Models/food/*/*_cut.fbx` + `_cut_albedo.png`, `bread/bread_r10.fbx`, `food/cooked/*_cooked.png`, `pantry/pantry_cupnoodles.fbx`, `pantry/pantry_albedo.png` (`_src~/make_r10_food.py`, `make_r10_textures.py`) | Blender + PIL | Cut pieces, bread, cooked looks, cup noodles, labels | Keep |
| - | Cook Food shader | `Cooking/Shaders/CookFood.shader`, `Cooking/Materials/CookF_*.mat`, `Cook_steam.mat`, `Cook_smoke.mat` (R6Cook) | Raw→cooked→browned→charred blend, LV-lit | All table food | - |
| - | Cabin edits | `Buildings/Generated/r6_*_{body,door,deck,step*}.asset`, furniture `.mat`s, `Shack/Models/flashlight/flashlight_lens_on.mat`, `Shack/Models/mug/mug.mat` (R6Shack) | Cut walls/doors, plank floors and steps; materials | Enterable cabins, supply shack | - |
| - | Bucket water + soil | `CampfireTent/Shaders/BucketWater.shader`, `cf_bucket_water.mat`, `cf_bucket_dirt.mat`, `cf_p_water.mat`, `cf_p_soil.mat`, `cf_soil_mound.asset`, `soil_crumbs.png` (R6Cart, Tools~/soil_textures.py) | Water shader, soil mound, crumb sheet | Bucket | - |
| - | Lore buckets | `Lore/Models/lore_bucket.fbx` (`Lore/Tools~/make_lore_models.py`) | Blender: body/bail split, ragged holes cut, LOD1 | Tree buckets, bucket cabin | Keep |
| - | Lore padlock, key, mushroom | `Lore/Models/lore_padlock.fbx`, `lore_key.fbx`, `lore_mushroom.fbx` | Blender: re-pivot, decimate (mushroom 3.2k->360) | Cabin lock, fairy ring | Keep |
| - | Lore materials | `Lore/Generated/lore_hole_edge, lore_brass, lore_mushroom, lore_hole_dirt, lore_bucket_water .mat` (R7Lore) | Prop Fade / Bucket Water copies | Lore props | - |
| - | Dig meshes | `Lore/Generated/lore_dig_mound, lore_dig_pit, lore_dig_rim, lore_dig_mask, lore_dig_box_body, lore_dig_box_lid, lore_note_paper .asset` (Editor/Patches/R7Dig.cs) | Code: noise dome, pit bowl, soil rim, mask disc, metal box + lid, folded paper | Dig sites | Keep |
| - | Dig materials + Dig Mask shader | `Lore/Generated/lore_pit_soil, lore_dig_mask, lore_dig_box, lore_note_paper, lore_brass_pit .mat`, `Lore/Shaders/DigMask.shader` | Prop Fade + depth-only mask hiding the terrain over the fairy pit | Dig sites | - |

## Added 2026-12-03 (cassette tapes, `Assets/Cassettes`, patch `Editor/Patches/R8Cassettes.cs`)

| Pri | Item | Path | What it is | Where it's used | Replace with |
|---|---|---|---|---|---|
| - | Cassette tape mesh: REPLACED 12-03 by the Poly Haven cassette (CC0, `Cassettes/Model/`); file kept only for old references | `Cassettes/Generated/cassette.asset` (was made by R8Cassettes `CassetteMesh`, code removed) | 10.2 x 6.4 x 1.2 cm box shell, raised head-end strip, window, two hub rings, a label quad each side (200 tris) | 22 shack tapes (one per song), 22 dig box tapes, the green light box tape, the lake cabin tape | A CC0 cassette model if one turns up (keep the label UV quad) |
| - | Cassette palette and materials (palette and shell: REPLACED with the model above, kept only because the Light Volumes material list still names the shell) | `Cassettes/Generated/cassette_palette.png` (8 x 1 px, written by a one-line Pillow call), `cassette_shell.mat`, `tape_label_01..24.mat` (Prop Fade), `Boombox/boombox.mat`, `boombox_speakers.mat` | Flat colours for shell, window, hubs, cream B-side label; one label material per tape | Every tape | Comes with a model |
| 2 | Cassette labels | `Cassettes/Labels/tape_strip_01..24.png` (896 x 128 strips for the model's writing box and the board, in use) and `tape_label_01..24.png` (the first 512 x 192 design, no longer used) (made by `Cassettes/Tools~/make_labels.py` from `tapes.csv`) | 512 x 192 cream labels, title and performer + year in Caveat (OFL), colour band, "A" | Tape side A, the tape board's row pictures | Hand-written scans if wanted |
| 1 | Tape shelf | `BuildingsKit/Woodshed/Supply/Tapes/Shelf` (R8Cassettes) | Unity cubes (plank, lip, two brackets) in the road kit's `road_wood.mat` | Under the tape board in the supply shack, where tapes come out standing in a row | A CC0 wall shelf model |
| 2 | Tape board | `BuildingsKit/Woodshed/Supply/TapeBoard` (R8Cassettes, `CampUI`) | Flat uGUI board, two columns of 11 rows: label picture, title, performer, year, Take | Supply shack back wall, right of the shack board | - |
| 3 | Tape audio | `Cassettes/Audio/tape_01..24_*.ogg` | Public domain 78 rpm recordings (LoC National Jukebox / Internet Archive, see `Cassettes/CREDITS.md`) converted to mono loudness-matched Ogg by ffmpeg | The tapes | - |
| 1 | Green light tape box | `CassettesKit/GreenLightBox` (R8Cassettes `GreenLight`) | A copy of a dig box's script-made metal box (R7Dig) standing on the pier planks beside the green light post, opened by its lid (DigSite with nothing to dig) | Pier at the green light, across the lake | A CC0 metal cash box or ammo can model |
| 3 | Boombox maps | `Cassettes/Boombox/*_albedo.jpg`, `*_ms.png`, `boombox_normal.png` | Poly Haven Boombox (CC0) maps cut to 1K, ARM repacked to Prop Fade masks by Pillow | Every boombox | - |
| 2 | Boombox deck label quad, eject button | `deck_label`, `eject_button` children of each boombox (R8Cassettes `MakeBoombox`) | Unity quad showing the loaded tape's label over the deck window; a trigger box for Eject | Boomboxes | - |
| 2 | Cassette label strips on the model | `label_a` / `label_b` quads on every tape (R8Cassettes `SetupTape`), `Cassettes/Generated/tape_label_blank.mat` | The song strip over side A's printed writing box, a cream blank over side B's | Every tape | A per-song texture painted into the model's label area |
| - | Fire ring rocks | `Campsite/Props/FireRing/fire_ring_rocks.fbx` (+ fr_rocks_a/b textures, `Tools~/make_ring_rocks.py`), `FireRing/Generated/*_lod0/1.asset` (R9World) | Poly Haven Namaqualand rocks decimated; rings combined in code | 17 fire rings + kit rocks | - |
| - | Tent re-export + grommets + solid fence | `CampfireTent/Models/tent_pitch.fbx`, `tent_parts.fbx` (make_tent.py), `Generated/cf_tent2_grommet.mat`, `tent_solid_*.asset` (R9Tent) | Blender + code | Tent | - |
| 3 | Pantry round 13 | `Cooking/Models/food/pantry/*_r13.fbx` + bottle textures, `food/sardine/*`, `cookware/bowls/*` (`_src~/make_r13_*.py`) | Blender + PIL on Base Mesh / ambientCG / Poly Haven sources | Bottles, sardines, bowls | - |
| - | Cooking round 13 | `food/tomato/tomato_cut.fbx`, `food/chicken/chicken_cut.fbx`, `pantry_cupnoodles.fbx`, `food/ramen/*`, `food/ricecooker/*`, `food/cooked/*_cooked.png`, `Cook_ramen.mat`, `Cook_water.mat` | Blender + PIL | Ramen, slices, rice cooker, cooked looks | Keep |
| - | Rice cooker (game-ready) | `Cooking/Models/food/ricecooker/ricecooker.fbx`, `ricecooker_body_albedo/_mg.png`, `Cooking/Materials/Cook_ricecooker.mat` (`_src~/make_r14_cooker.py`, R9Swap) | Blend Swap #29091 "National cooker" by biwochan (CC BY 4.0), decimated, UV + AO baked | Table rice cooker | - |
| - | Sardine (from scan) | `Cooking/Models/food/sardine/sardine.fbx`, `sardine_albedo/normal/cooked.png` (`_src~/make_r14_sardine*.py`) | CC0 scan by ffish.asia / floraZia, decimated 549k -> 1.3k tris, baked | Sardine tin fish | - |
| 3 | Condiments round 15 | `Cooking/Models/food/condiments/condiment_*.fbx` + `_albedo/_mg.png`, `Cooking/Materials/Condiment_*.mat` (`_src~/make_r15_condiments.py`, `make_r15_labels.py`, R9Condiments) | Blend Swap bottles (2 CC BY 4.0, 4 CC0) decimated, re-UV'd, labels baked; brands replaced by parodies (Tobasko, Flinch's, Heinous) | Picnic table + hut supplies | - |
| - | Forest mushroom tints | `Lore/Generated/forest_mushroom.mat`, `forest_mushroom_brown.mat` (R9Shrooms) | Prop Fade copies of lore_mushroom, no glow | Forest mushrooms | - |
| - | Log cabin wood (round 16) | `Buildings/CabinLogs/cabin_log*.png`, `cabin_log_end*.png`, `cabin_{log,log_end,trim,roof}.mat`, `Campsite/Generated/r9_piercabin_meshes.asset` (`mech/r19cabin/tools/cabin_textures.py`, R9CabinLogs) | Poly Haven rough_wood (CC0) graded; ambientCG TreeEnd003 (CC0) warped to a disc with rings/cracks/rim; 198 PierCabin meshes re-UV'd, end caps split out | PierCabin logs, trim, roof | - |
| - | Two-sided building meshes | `Campsite/Generated/r9_<building>_<mesh>_2s.asset` (R9Huts) | building meshes with inward-facing copies of their open pieces, so walls show from inside | Huts, ranger cabin, shed, woodshed, outhouse | - |
| - | Old hut back wall | `Campsite/Generated/r9_OldHut_backwall.asset` (R9OldHutWall) | the hut's own side wall turned onto its open back, gable mirrored from the door wall | OldHut | - |
| - | Old toys (dig boxes) | `Lore/Models/toys/toy_{elephant,train,rocket,peg}.fbx` + `_albedo.png` (elephant `_normal.png`), `Lore/Generated/toy_*.mat` (`Tools~/make_r17_toys.py`, `make_r17_toy_textures.py`, R9Boxes) | CC0 models re-scaled to real size (8.5/10/12/8 cm), elephant decimated to 1.8k tris, train atlas faded, rocket and peg given made-here swatch palettes | Dig box toys | - |
| - | Display tent | `Campsite/Models/DisplayTent/display_tent.fbx`, `display_tent_fabric.png`, `DisplayTent_{Fabric,Frame}.mat` (`Tools~/prep_display_tent.py`, R9DisplayTent) | Sketchfab "Display Tent" by Dimension Dazzle (CC BY 4.0): 4.5 x 3.0 m, recoloured white, plain metal frame, valances rebuilt, 79k -> 8k tris | Walk-in camp stage tent | - |
| - | Sauce drizzles | `Cooking/Models/sauce/sauce_squiggles.asset`, `Sauce.mat`, `Sauce_drops_1..6.mat` (R9Sauce); `Cooking/Audio/sauce_squirt_0..2.ogg` (`mech/r23sauce/tools/make_squirt.py`, noise + sines, CC0) | procedural squiggle beads, Prop Fade | Condiment bottles drizzle on food | - |
| - | Tent colours | `CampfireTent/Generated/TentColours/cf_tent2_{body,roll,fly_tile}_{green,orange,blue,red,tan}.mat` (R9Tents) | tinted Prop Fade copies of the generated tent materials | Pitchable tent kits x5 | - |
| - | Spent match head | `CampfireTent/Generated/cf_k_match_head_spent.mat` (R9MatchHeads); `cf_k_match_head_red.mat` lost its rock texture | plain colour, Prop Fade | Matches: red fresh, black spent | - |
| - | Tape loudness | `Cassettes/Audio/tape_*.ogg` re-encoded to -16 LUFS (`Cassettes/Tools~/tapes_loudnorm.py`) | gain + limiter on the PD recordings | Cassettes equally loud | - |
| - | Teleport map | `Campsite/Generated/teleport_map.png` (R9TeleportMap) | top-down editor render of the terrain, water recoloured (Tools/teleport_map_shot.cs.txt + PIL recolour); r33: lake redrawn from CampsiteLayout.LakeDist, fog-washed land refilled with patches of the same render, loop trail redrawn (mech/r33ui/remap.py) | Teleport boards (clickable map) | - |
| - | Board UI material | `Lights/Generated/ui_board_nofog.mat` (R9BoardFog) | built-in UI/Default, render queue 3120 (after the VRCLV fog resolve) | every world-space board | - |
| - | Edge white-out | `Tools/redsim_fog_edgefog.py` patches the RED_SIM fog resolve shader in place (re-run after any VRCLV Fog reimport, after depthguard); numbers on CampsiteWrapper (R9EdgeFog) | shader edit, no new art | Opaque fog band at the world edge | - |
| - | VR GPU patches (12-15) | `Tools/redsim_fog_edgefast.py` (after edgefog, edgeheight, depthguard; re-run after a VRCLV Fog reimport) and `Tools/lightvolumes_far_specular.py` (re-run after a Light Volumes update) | shader edits, same picture | Fog resolve, lantern highlights | - |
| - | Box-mapped basalt rock meshes | `CampfireTent/Generated/r31_basalt_*.asset` (R9FireRocks) | copies of Poly Haven rock meshes with box-projected UVs, ambientCG Rock 050 (CC0) | Fire ring rocks (loose and rings) | a rock scan with its own grey texture, or a triplanar shader |
| - | Big tree bark collider | `Campsite/Generated/fir_big_bark_collider.asset` (R9BigTreeBark) | trunk and root pieces of fir_big LOD0 bark | collider only | - |
| - | Park-sign UI sprites | `Lights/Textures/ui_plank,recess,plate,ring,tree,wood.png` (Tools~/ui_sprites.py; wood from Poly Haven dark_wooden_planks CC0) | script-drawn | all CampUI boards (R9BoardTheme) | - |
| - | Iron bedstead bedding | `Buildings/Furniture/bed_iron/bed_iron.fbx` + `_albedo.jpg`, `_normal.jpg`, `_ms.png` (`Furniture/Tools~/build_beds.py`, `pack_beds.py`, R9Beds) | Poly Haven Old Bed Frame (CC0, springs dropped, x0.94); mattress, pillow and cloth-sim blanket made in Blender; all baked to one 1024 atlas from Poly Haven/ambientCG CC0 textures | MaintenanceShed bed | - |
| 3 | Bunk bed | `Buildings/Furniture/bed_bunk/*` (same tools) | Made in Blender from boxes and poles, cloth-sim blankets; Poly Haven stained_pine, fabric_pattern_07, knitted_fleece, cotton_jersey + ambientCG Fabric005 (CC0), baked | RangerCabin bed | A CC0 bunk-bed scan or model |
| 3 | Plank-frame bed | `Buildings/Furniture/bed_pallet/*` (same tools) | Made in Blender: bearers, boards, lumpy straw-tick mattress, crumpled cloth-sim blanket; Poly Haven rough_wood, hessian_230, wool_boucle, terlenka (CC0), baked | OldHut bed | - |
| 3 | Log bed | `Buildings/Furniture/bed_log/*` (same tools) | Made in Blender from tapered poles, cloth-sim blanket; Poly Haven oak_veneer_01, curly_teddy_checkered, terlenka, cotton_jersey (CC0), baked | TrailCaretaker_1 bed | A CC0 rustic log-bed model |
| 3 | Camp cot | `Buildings/Furniture/bed_cot/*` (same tools) | Made in Blender: rails, X legs, sagging canvas, folded blanket; Poly Haven oak_veneer_01, rough_linen (greyed, olive tint), fabric_pattern_05 + ambientCG Fabric006 (CC0), baked | TrailMossHut_1 bed | A CC0 army-cot model |
| - | Bed materials | `Buildings/Furniture/bed_*/bed_*.mat` (made by R9Beds) | Campsite/Prop Fade from the baked maps | The five beds | - |
| - | Lake toys | `LakeToys/Models/lake_{duck,ball,sailboat,woodboat,volleyball,bucket,spade,rocket,can}.fbx` + `lake_duck_albedo/normal.png`, `lake_ball_albedo.png`, `lake_sailboat_albedo.png`; `LakeToys/Generated/lake_*.mat` (`LakeToys/Tools~/make_lake_toys.py`, `make_lake_toy_textures.py`, `Editor/Patches/R9LakeToys.cs`) | CC0 models (Poly Haven, KayKit, Kenney, The Base Mesh) re-scaled to toy size, decimated, the KayKit ball's material colours baked into a 64 px swatch palette, flat paint colours on the Base Mesh pieces | 16 toys floating on / sunk in the lake | - |
| - | Open cooler | `Cooler/Models/esky_cooler.fbx` (body `esky_cooler` + lid `esky_lid`), `Cooler/Generated/Cooler.prefab` (`Cooler/Tools~/prep_cooler_open.py`, `Cooler/Editor/CoolerSetup.cs` Open lid) | rileylane's Esky Cooler (CC-BY) split in Blender: lid parts above the rim on their own pivot at the hinge, inside walls + floor so it is hollow; lid set open 105°, five box colliders for the hollow body | Stage camp cooler holding the kitchen's perishables | - |
| - | Dumpster | `Dumpster/Models/dumpster.fbx`, `Dumpster/Textures/dumpster_{albedo,normal,ms}.png`, `Dumpster/Generated/Dumpster.prefab` + `dumpster.mat` (`Dumpster/Tools~/prep_dumpster.py`, `prep_dumpster_tex.py`, `Dumpster/Editor/DumpsterSetup.cs`) | jacobsiepker's "Dumpster" (Blend Swap 17893, CC BY 3.0): mesh only, scaled 0.75, 2K maps cut to 1K with AO baked into the albedo and two stickers painted out; hollow box colliders and a dump trigger | Behind the stage camp tent: tip a trash can over it to empty it | - |
| - | Cooking Lab test scene | `CookingLab/Baked/*` (food pieces, ropes, rice bed, corn cob, grate, bank, bell, disc, and `*_round`: the camp's three bowls with finer edges where they were visibly angular, `*_far`: simpler versions of the foods and bowls for a few steps away), `CookingLab/Audio/*.ogg` (bite, sip, plop, crack, boil, bell), `CookingLab/Models/*` (marshmallow bag, roasting stick), `CookingLab/Shaders/*` (`CookingLab/Editor/CookLabBaker.cs`, `CookLabFoods.cs`, `CookLabScene.cs`; sounds from numpy) | Camp food scans cut into pieces in the editor, cut faces drawn by code, meat texture cropped from ambientCG ColdCutsSet001 (CC0) | `CookingLab.unity` only | - |
| - | Camp kitchen items | `CookingLab/Items/*.prefab` (29) | the Cooking Lab's pans, tools, packs and one shared Food as prefabs | every kitchen item in the camp; they replace `Assets/Cooking` since 12-23 | - |
