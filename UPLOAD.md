# Uploading the Campsite world to VRChat

The upload-ready scene is `Unity/Assets/Campsite/TestForestVRC.unity`. It is made by
`CampsiteVRC.ExportLocalTest -forUpload`: the test export without the CampTour test script and
without the local .vrcw build. All kits are in it (wood, campfire + tent, cooking, litter, road, bus).

To refresh it after changes (Unity closed):

```
"C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe" -batchmode -quit -projectPath "D:\VRChat Worlds\Campsite\Unity" -executeMethod CampsiteBuild.Build
"C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe" -batchmode -quit -projectPath "D:\VRChat Worlds\Campsite\Unity" -executeMethod CampsiteVRC.ExportLocalTest -forUpload
```

## Steps (at the PC)

1. Open the Campsite project in Unity Hub (`D:\VRChat Worlds\Campsite\Unity`).
2. Open `Assets/Campsite/TestForestVRC.unity` (Project window, double-click).
3. VRChat SDK > Show Control Panel, sign in.
4. Builder tab: give the world a name, paste the description below, pick a thumbnail
   (the SDK can capture one from the scene view), set capacity (16 recommended for now),
   tags if you like, visibility Private for a first test.
5. Build and Upload (or Build and Test first).

## Description (paste into the SDK)

A rainy Pacific Northwest campsite: build and tend a campfire, pitch a tent, chop firewood,
cook, and pick up litter along the trails. Forest, river, lake in the fog, and a campground
road with a shuttle stop.

Credits (CC BY 4.0): shuttle bus "Transit Bus | One Service Door" by KurtisC (Blend Swap);
from Sketchfab: "Scandinavian Log Cabin" by rivetech, "Worn Shed PBR Game-Ready" and "Old Wooden Shed"
by donnichols, "Abandoned Hut" by Rafael Rodrigues, "Superstar Outhouse" by Invisiprim,
"State Forest Information Kiosk" by Edward Gonzalez-Tennant, "Old forest hut" by PT34,
"Caretaker shack" by Yury Misiyuk, "Log Cabin" by Ciolan-T. Sebastian,
"Sleeping bag" by Tactical_Gamer.
Scans and textures from Poly Haven, ambientCG, KIRI Engine, Quaternius, KayKit, Kenney,
The Base Mesh (CC0). Mochie shaders (MIT). RED_SIM GPU Rain and VRCLV Fog.

## Notes

- The CC BY credits are required; they are also on the info kiosk board by the shuttle stop (spawn) in the world.
- RED_SIM packages are paid assets: they go into the uploaded world as normal, but their files must
  never be shared or committed.
- Frame time on the local test tour: about 6.9 ms (desktop, 4070 Ti).
