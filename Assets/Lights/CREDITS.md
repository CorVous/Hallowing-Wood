# Night lights: credits

All CC0 (from Cor's mirror, cc0.cor.home), credit Poly Haven where shown:

- Poly Haven "Lantern 01" (hurricane lantern): `Models/light_hurricane.fbx`, `Textures/hurricane_lantern_*`.
  Decimated to ~7.7k triangles (glass kept whole), pivot at the base. polyhaven.com/a/Lantern_01
- Poly Haven "Street Lamp 01": `Models/light_streetlamp.fbx`, `Textures/street_lamp_*`. Decimated to ~5.1k
  triangles (glass and bulb kept whole), pivot at the base. polyhaven.com/a/street_lamp_01
- Reused: Poly Haven "Wooden Lantern 01" (the tent kit's `CampfireTent/Models/kit_lantern.fbx` and its materials),
  Poly Haven "Wooden Crate 01" (the forest's `Campsite/Generated/wooden_crate_01.prefab`).

Prepared by `Tools~/prep_lights.py` (Blender 4.5) and `Tools~/prep_tex.py` (Unity metal/smoothness packing);
working copies and downloads in `Campsite/lanterns/`. Light: VRC Light Volumes point lights (red.sim.lightvolumes).

The boards (options, supply, teleport, volume, counselor, credits), since 12-04 in the routed-cedar look (`Editor/CampUI.cs`,
`Assets/Editor/Patches/R9BoardTheme.cs`): world-space Unity UI lettered in **National Park** (Andrea Herstowski, Ben
Hoepner, Jeremy Shellhorn; SIL Open Font License 1.1; `Fonts/NationalPark-*.ttf` with `Fonts/OFL.txt`, the static
files from github.com/googlefonts/National-Park, unchanged). The chalkboard's chalk is Caveat SemiBold (The Caveat
Project Authors, SIL Open Font License 1.1; `Assets/Counselor/Fonts/Caveat-SemiBold.ttf` with its `OFL.txt`, converted
unchanged from the fontsource woff the cassette labels use, latin subset). Shapes are script-drawn sprites `Textures/ui_*.png` made by
`Tools~/ui_sprites.py` (Pillow + numpy, CC0, this project); the face's wood `Textures/ui_wood.png` is Poly Haven
`dark_wooden_planks` (CC0, the road signs' own wood) scaled to 512 px and toned by the same script.
`Tools~/board_mockup.py` draws the old flat look of two boards; `Campsite/mech/r31ui/preview/mock.py` the new one.
The boards' posts are cubes with the road kit's `road_wood` material. The old board face `Textures/switch_labels.png`
(`Tools~/switch_labels.py`) is no longer used.

`Shaders/CampGlowCard.shader` ("Campsite/Glow Card", the green dock light's far glow) is project code.
