# Litter kit sources

All models (trash pieces, trash grabber, trash bag) are modelled from scratch in `make_litter.py` (Blender, run with
`blender -b --factory-startup --python make_litter.py`). Labels and prints in the atlas are drawn in
`litter_textures.py`. Both are CC0, like the rest.

Scanned textures used in the atlas, all CC0 1.0 from ambientCG (ambientcg.com), 2K JPG:
- Cardboard001 (cardboard)
- Paper003 (crumpled paper, newsprint base)
- Foil001 (can metal, chip bag and wrapper foil)
- Plastic006 (trash bag)

`litter_textures.py` expects those maps in `../src/` as `<Name>_Color.jpg`, `_NormalGL.jpg`, `_Roughness.jpg`
(fetched from Cor's CC0 mirror, packs/ambientcg-materials/<Name>/<Name>_2K-JPG_*.jpg) and writes `../out/`.
