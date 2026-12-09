# Mirror materials: credits

PBR sets taken from Cor's LAN CC0 mirror (cc0.cor.home), originally from ambientCG. All CC0 1.0
(https://docs.ambientcg.com/license/): free to use, no attribution required; listed here so the source is known.
Maps were cut to 1024 px and repacked for Unity Standard by `Campsite/mech/mats/tools/prep_tex.py`
(albedo JPG; OpenGL normal JPG; `_ms.png` = metalness in RGB, 1 - roughness in alpha; AO JPG where the set has one).
Sets marked "grey" had their colour map turned to greyscale (mean 0.8) so the material tint carries the colour.
Applied by `Assets/Editor/CampsiteMaterials.cs` (`CampsiteMaterials.Apply`, run from `CampsiteVRC.ExportLocalTest`).

| Folder | Source | URL | Licence | Used on |
|---|---|---|---|---|
| Plastic013B (grey) | ambientCG Plastic 013 B | https://ambientcg.com/a/Plastic013B | CC0 1.0 | bus paint, lining panels, poles, trim; tent grip; Points Board bottles, caps, ramen, tray, wagon handle |
| Paint004 (grey) | ambientCG Paint 004 | https://ambientcg.com/a/Paint004 | CC0 1.0 | bus seat frames; bear lockers and bins, their trim; vault toilet door, egg carton |
| Metal050B | ambientCG Metal 050 B | https://ambientcg.com/a/Metal050B | CC0 1.0 | bus metal; road posts, fee tube, latches; log cabin steel |
| Rubber004 | ambientCG Rubber 004 | https://ambientcg.com/a/Rubber004 | CC0 1.0 | bus floor, tyres and seals |
| Fabric027 (grey) | ambientCG Fabric 027 | https://ambientcg.com/a/Fabric027 | CC0 1.0 | bus seat moquette |
| Fabric038 (grey) | ambientCG Fabric 038 | https://ambientcg.com/a/Fabric038 | CC0 1.0 | campfire tarp, forest camp tent |
| Fabric010 (grey) | ambientCG Fabric 010 | https://ambientcg.com/a/Fabric010 | CC0 1.0 | rice sack |
| Wood077 | ambientCG Wood 077 | https://ambientcg.com/a/Wood077 | CC0 1.0 | log cabin dark stained oak |
| CorrugatedSteel003 (grey) | ambientCG Corrugated Steel 003 | https://ambientcg.com/a/CorrugatedSteel003 | CC0 1.0 | kiosk and vault toilet roofs |
| Asphalt033 | ambientCG Asphalt 033 | https://ambientcg.com/a/Asphalt033 | CC0 1.0 | charcoal briquettes |

Also reused, no new files: `Campsite/Wood/wood_bark*.png`, `wood_end*.png` (firewood stand-ins), `Campsite/Ground/mud_forest_*`
(shovel dirt), `Cooking/Models/beef/mince_detail.jpg` (patties);
their credits are in those folders.

`Shaders/VertexAOPBR.shader` ("Campsite/Vertex AO PBR") is project code, not an asset: the bus's vertex-colour AO plus normal,
metallic-smoothness and AO maps.
