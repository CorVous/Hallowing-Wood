# Lake toys: credits

The toys floating on and sunk in the lake (`Editor/Patches/R9LakeToys.cs`, Cor 12-04). Every model is CC0, taken
from Cor's LAN mirror (cc0.cor.home) on 2026-12-04. None is AI-generated. Prepared by `Tools~/make_lake_toys.py`
(Blender 4.5: meshes joined, decimated where heavy, scaled to real size, origin at the bottom centre, FBX with
bake_space_transform) and `Tools~/make_lake_toy_textures.py` (PIL: maps scaled down, the beach ball's palette).

| File | Toy | Source | Author | Licence | Changes |
|---|---|---|---|---|---|
| `Models/lake_duck.fbx`, `lake_duck_albedo.png` (512), `lake_duck_normal.png` (256) | Rubber duck, 12 cm | Poly Haven "Rubber Duck Toy" (polyhaven.com/a/rubber_duck_toy) | Plat251 | CC0 | 4.3k -> 1.5k tris; diffuse and OpenGL normal from the 2k maps |
| `Models/lake_ball.fbx`, `lake_ball_albedo.png` (64) | Beach ball, 40 cm | KayKit "Mini-Game Variety Pack", `ball` | Kay Lousberg (kaylousberg.com) | CC0 | its four material colours baked into a 4 x 4 swatch palette (UVs per face) |
| `Models/lake_sailboat.fbx`, `lake_sailboat_albedo.png` (256) | Toy sailboat, 30 cm tall | Kenney "Watercraft Kit", `boat-sail-a` (kenney.nl) | Kenney | CC0 | scaled to toy size; the kit's colormap at 256 px |
| `Models/lake_woodboat.fbx` | Wooden toy boat, 35 cm | The Base Mesh "wooden boat 01" (thebasemesh.com) | The Base Mesh | CC0 | decimated 2.2k -> 1.2k tris; flat wood colour in Unity |
| `Models/lake_volleyball.fbx` | Ball, 21 cm | The Base Mesh "volleyball" | The Base Mesh | CC0 | decimated 2.5k -> 1.2k tris; flat off-white |
| `Models/lake_bucket.fbx` | Sand pail, 18 cm | The Base Mesh "bucket" | The Base Mesh | CC0 | body and handle joined, 1.0k -> 0.9k tris; flat red |
| `Models/lake_spade.fbx` | Toy spade, 32 cm | The Base Mesh "shovel 01" | The Base Mesh | CC0 | scaled to a child's spade, 2.1k -> 0.9k tris; flat blue |
| `Models/lake_rocket.fbx` | Tin rocket, 15 cm | The Base Mesh "rocket toy 02" | The Base Mesh | CC0 | flat red tin |
| `Models/lake_can.fbx` | Watering can, 24 cm | The Base Mesh "watering can 01" | The Base Mesh | CC0 | 2.2k -> 1.2k tris; flat green |

Materials (`Generated/lake_*.mat`) are copies of the project's Campsite/Prop Fade shader, made by R9LakeToys.
