# Campfire and tent kit: credits

Every third-party asset in `Assets/CampfireTent` is CC0 1.0 (public domain dedication). None of them is AI-generated.
They were taken from a local mirror of the sources below, then converted (joined, decimated, re-oriented, rescaled,
re-UV'd, texture maps resized and repacked). Poly Haven asks that it be named as the source where its assets are
shown. Credit is otherwise optional for all of these.

Where the forest thread had already imported the same Poly Haven model into `Assets/Campsite`, the kit uses
those textures by reference. Only the kit's own pickup-sized mesh is in `Assets/CampfireTent/Models`.

## Models

| Kit piece | Asset | Author / source | Licence | Original |
|---|---|---|---|---|
| Shovel | Rusted Spade 01 | Blemonade / Poly Haven | CC0 | https://polyhaven.com/a/rusted_spade_01 |
| Bucket | Wooden Bucket 01 | James Ray Cock / Poly Haven | CC0 | https://polyhaven.com/a/wooden_bucket_01 |
| Tent lantern | Wooden Lantern 01 | James Ray Cock / Poly Haven | CC0 | https://polyhaven.com/a/wooden_lantern_01 |
| Lighter | Vintage Lighter | Slinc / Poly Haven | CC0 | https://polyhaven.com/a/vintage_lighter |
| Water barrel (lid removed) | Wine Barrel 01 | James Ray Cock / Poly Haven | CC0 | https://polyhaven.com/a/wine_barrel_01 |
| Fire ring rocks (8 of its stones) | Stone Fire Pit | Sebastian Platen / Poly Haven | CC0 | https://polyhaven.com/a/stone_fire_pit |
| Matchbox | Matchbox | Quaternius, LowPoly Survival Pack | CC0 | https://opengameart.org/content/lowpoly-survival-pack |
| Match | Match | Quaternius, LowPoly Survival Pack | CC0 | https://opengameart.org/content/lowpoly-survival-pack |
| Steel striker | file | Kay Lousberg, KayKit RPG Tools Bits | CC0 | https://kaylousberg.itch.io/rpg-tools-bits |
| Tent stakes | tent_peg_01 | The Base Mesh | CC0 | https://www.thebasemesh.com/model-library |
| Mallet | wooden_mallet | The Base Mesh | CC0 | https://www.thebasemesh.com/model-library |
| Flint | flint_tool | The Base Mesh | CC0 | https://www.thebasemesh.com/model-library |
| Fire starter (round sawdust-and-wax puck, since round 6; the old block was The Base Mesh's brick) | made here by `Assets/Editor/Patches/R6Fire.cs` (PuckMesh) | this project | CC0 | `R6Fire.cs` |
| Matches in the open matchbox drawer (one model each, shown while that many are left) | cut out of the Quaternius Matchbox model above by `R6Fire.cs` | Quaternius | CC0 | https://opengameart.org/content/lowpoly-survival-pack |
| Kitchen roll (paper on a cardboard core) | modelled here by a script (`Tools~/make_towel_roll.py`); replaced the rescaled Base Mesh toilet_roll | this project | CC0 | `Tools~/make_towel_roll.py` |
| Tarp | awning_02 (shape, rescaled) | The Base Mesh | CC0 | https://www.thebasemesh.com/model-library |

## Materials (textures)

| Used on | Material | Author / source | Licence | Original |
|---|---|---|---|---|
| Mallet, striker handle | Fine Grained Wood (also brightened for match sticks) | Rob Tuytel / Poly Haven | CC0 | https://polyhaven.com/a/fine_grained_wood |
| Tarp poles | Pine Bark | Dimitrios Savva / Poly Haven | CC0 | https://polyhaven.com/a/pine_bark |
| Fire starter (pressed sawdust look: tiled finer on a waxy tan) | Oriented Strand Board | Dimitrios Savva / Poly Haven | CC0 | https://polyhaven.com/a/oriented_strand_board |
| Char and embers on burning fuel (`char_cracks_ms.png`: crack, blotch and block masks for the Campsite/Fuel Char shader) | made here from noise by `Tools~/make_char_texture.py` | this project | CC0 | `Tools~/make_char_texture.py` |
| Scorched ground under a fire (ragged round alpha added; no longer drawn) | Burned Ground 01 | Rob Tuytel / Poly Haven | CC0 | https://polyhaven.com/a/burned_ground_01 |
| Ash bed under a fire that has burned a while (`ash_scorch_albedo.png`: the scorch texture recoloured soot to pale ash by `Tools~/make_ash_texture.py`; scorch normal map) | Burned Ground 01 | Rob Tuytel / Poly Haven | CC0 | https://polyhaven.com/a/burned_ground_01 |
| Charred bits in the ash (Stone Fire Pit stones, shrunk, wearing blackened Pine Bark) | Stone Fire Pit, Pine Bark | Sebastian Platen, Dimitrios Savva / Poly Haven | CC0 | https://polyhaven.com/a/stone_fire_pit |
| Coal bed (colour + emission) | Lava 002 | ambientCG | CC0 | https://ambientcg.com/a/Lava002 |
| Paper towels, kitchen roll | Paper 001 (fibre detail only; the white quilted emboss, perforation lines and wound-layer ends are made by `Tools~/towel_textures.py`) | ambientCG | CC0 | https://ambientcg.com/a/Paper001 |
| Tarp | Fabric 023 | ambientCG | CC0 | https://ambientcg.com/a/Fabric023 |
| Tent stakes | Metal 009 | ambientCG | CC0 | https://ambientcg.com/a/Metal009 |
| Striker blade | Metal 046 A | ambientCG | CC0 | https://ambientcg.com/a/Metal046A |
| Matchbox, roll core | Cardboard 004 | ambientCG | CC0 | https://ambientcg.com/a/Cardboard004 |
| Flint, matchbox striking strip | Rock 035 | ambientCG | CC0 | https://ambientcg.com/a/Rock035 |

The Poly Haven models above bring their own textures (diffuse, normal and, where shipped here, a repacked
metal/AO/smoothness map).

## Sounds

| Kit sound | Made from | Source | Licence | Original |
|---|---|---|---|---|
| `fire_crackle_small`, `fire_crackle_big` (loops) | Made for this project by a script (filtered noise and random pops, no recordings, no AI model). A stand-in until a real CC0 fire recording is found. | this project | CC0 | `Tools~/make_sounds.py` |
| `fire_ignite` | Script-made whoosh (filtered noise) | this project | CC0 | as above |
| `match_strike` | knifeSlice2 + script-made flare | Kenney, RPG Audio | CC0 | https://kenney.nl/assets/rpg-audio |
| `lighter_click` | metalLatch + drawKnife1 (trimmed) + script-made flare | Kenney, RPG Audio | CC0 | https://kenney.nl/assets/rpg-audio |
| `flint_strike` | drawKnife3 | Kenney, RPG Audio | CC0 | https://kenney.nl/assets/rpg-audio |
| `paper_tear` | bookFlip2 | Kenney, RPG Audio | CC0 | https://kenney.nl/assets/rpg-audio |
| `water_hiss` | thrusterFire_000 (filtered, enveloped) + script-made sizzle | Kenney, Sci-fi Sounds | CC0 | https://kenney.nl/assets/sci-fi-sounds |
| `shovel_dig` | footstep_snow_001 (pitched down) | Kenney, Impact Sounds | CC0 | https://kenney.nl/assets/impact-sounds |
| `stake_hit_0..2` | impactWood_medium_000..002 | Kenney, Impact Sounds | CC0 | https://kenney.nl/assets/impact-sounds |

- Rock 050 by ambientCG (ambientcg.com/a/Rock050), CC0: the grey basalt on the fire ring rocks (r31).
