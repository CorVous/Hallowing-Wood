# Campsite: queued for later

One line per item: date queued, the item, where it came from. Add a line whenever something gets deferred; strike it
through (~~like this~~) with the commit when it's done.

- ~~2026-12-01: Tent building mechanic and the final tent mesh (the current mesh is a placeholder).~~ Done 12-02 on Cor's ask: realistic dome tent, poles seated end by end, two-person raise (round-2 thread, tent commit)
- ~~2026-12-02: Cassette tapes / lore tapes and a player to play them. Cor's own stretch goal. (project chat 12-02)~~ done a0bf425/691ac05
- 2026-12-02: Road tweaks Cor wants to make next time. (VR test round 2, 1:20)
- 2026-12-02: A bit of clipping at a road edge. (VR test round 2, 2:09)
- ~~2026-12-02: Furniture for the pier cabin. (VR test round 2, 9:12)~~ done 1f84938 / 93ca6d2 (r32-r33 cabin furniture)
- 2026-12-02: Water and light at the green-light dock look off, maybe the geometry. (VR test round 2, 9:29)
- ~~2026-12-02: Swimming: muffle the world's sounds (low-pass) while the head is under the water; for now only an underwater loop plays over them. (thread "Swimming and underwater look")~~ done 12-02 (Cor asked), with voices too
- ~~2026-12-02: Swimming in the river (1.2 m deep): swimming is lake-only for now. (thread "Swimming and underwater look")~~ done b91eda5 (R9RiverSwim)
- 2026-12-02: Underwater look on Quest: Mochie's underwater shader draws nothing on Android; a simple tint sphere would do if the world goes to Quest. (thread "Swimming and underwater look")
- ~~2026-12-03: Credits sign board next to the bus (all CC-BY/CC0/foley/shader credits; the world description stays short). Next pass after Cor's next video. (Cor, round-3 thread)~~ done 12-02 round 4 (CampCreditsBoard)
- ~~2026-12-03: World thumbnail: a pretty picture of the map, 1200x900, with the "AI inside" badge (C:/Users/qsjjt/Downloads/AI Inside.png) in the bottom-right corner, inset like testroom_thumbnail_v2_1200_ai_inside_safe.png; upload it as the world image. Next pass after Cor's next video. (Cor, round-3 thread)~~ done 12-02 round 4 (road/out/thumbnail_ai.png, goes up with the next upload)
- ~~2026-12-03: Camp options board as a flat world-space Unity UI canvas (uGUI) with web-style toggles/buttons and the teleport list, VRChat-laser clickable, replacing the wooden sign rows (day/night, rain, phantom pusher, teleports; NO lights toggle: Cor 12-03, lamps just stay on; no eyebrow text: no small section headers like CAMP / TELEPORT above the controls). Next pass after Cor's next video. (Cor, round-3 thread)~~ done 12-02 round 4 (CampUI + CampUIButton)
- 2026-12-03: Rain: the river has no rain clamp (only the lake); players and foliage don't stop rain (GPU Rain capture cost). (round 5 rain helper)
- 2026-12-03: Tune the rice mound sizes per bowl after a look in game; unused pantry_rice.fbx still in the project; an egg cracked in the carton stays in its cup. (round 5 food helper)
- 2026-12-03: Night rain/fog values are first guesses (rain sky 0.3, glint threshold 0.06, fog point lights 0.25, LV 0.4): tune after Cor's look. (round 5)
- 2026-12-03: Matchbox count display: R6Fire could not find the drawn matches inside the Quaternius matchbox model, so the box doesn't show matches left yet (red/black heads work). (round 6)
- 2026-12-03: Litter isn't lifted out of mesh ground (roads) on drop like other pickups (LitterManager). (round 6 world helper)
- 2026-12-03: Moss hut doorway is narrow (0.54 m) and touches a chair; caretaker shack doorway touches its old door panel; old hut has no back wall (model). (round 6 shack log)
- 2026-12-03: Don't re-run R6Shack: it would put the PierCabin chair/logs back on top of the R7Lore buckets (fix: drop the chair/logs entries at R6Shack.cs ~142). 18 of 20 tree buckets placed (two trail stretches had no fir). (lore patch)
- 2026-12-03: Dig boxes: each MetalBox/Contents has an empty `CassetteSlot` transform for the cassette-songs thread to fill (22 boxes under LoreKit/DigSites); notes are blank for Cor to write. Tree dig sites were moved 0.45-0.75 m out from the trunk flare by hand after R7Dig: re-running R7Dig resets them. Woodshed and OldHut buckets hang on posts (no wall spot passed). (dig patch)
- 2026-12-03: Dock/pond flicker (#37 round 7) unsolved: whole view greys with distance ~5x/s in rain by the lake; lead = VRCLV fog froxel light refresh (8-frame cycle). Needs a VR A/B: rain off, then _UdonFogNoDepthGuard=1, then revert the VR frustum patch. (round 7 world helper)
- ~~2026-12-04: Pier cabin: no windows, boarded up; an axe can cut the window boards. (Cor, 20:12 video 26:52)~~ done 3b25a6b
- 2026-12-04: Two-client networked test (Cor: run it myself after the round-31 fixes, two local VRChat clients like last time). Check on both clients: shack board pickers (bag/tent colour) and spawns; tent colour seen by both, pitch, Put everything back leaves it up, counselor Reset all tents, packed kit dormant; matchbox matches and kitchen roll sheets after spawn/return (PoolDeps); cut food pieces and sardines; trash packed in cans + counselor Empty; chalkboard text; chopping splits (two pieces) and kindling; match tip red/black; boombox tapes (ids after 20x copies); inner tube sit/grab/paddle; campfire light and lanterns; footsteps of the other player; lag check with food and pots out. (Cor 12-04 project chat)
- 2026-12-04: Fire ring rocks: a triplanar rock shader if the box-map seams show; the static fire rings could each be one basalt scan instead of the re-UVed mix. (r31 placement helper)
- ~~2026-12-04: Four boarded supply cabins scattered across the forest, unrelated to anything, a teleport to each. (Cor, 09:28 video 14:32-17:04; held until after the event)~~ done 1ff784d (r34)
- ~~2026-12-04: Double-tap walk for 2x speed. (Cor, 09:28 video 11:43)~~ done 26621fd
- ~~2026-12-04: Lake movement: ripples from the centre to the shore. (Cor, 09:28 video 25:36)~~ done 26621fd
- ~~2026-12-04: Toys scattered in the water to find. (Cor, 09:28 video 26:05)~~ done dbf600d (R9LakeToys)
- ~~2026-12-04: Iron dig boxes pickable with their contents inside. (Cor, 09:28 video 20:54)~~ done dbf600d (DigBoxCarry)
- ~~2026-12-04: Floppy pool noodle (PhysBones); colour choice for inner tube and noodle (per-colour pools like R9TentPicker). (Cor, 09:28 video 28:16-29:14; r33 float helper)~~ done dd00452 (NoodleRig, FloatTint)
- 2026-12-04: Fork can't pick up food yet (needs food state); rice added after toppings goes under them. (r33 food helper)
- ~~2026-12-04: Chalkboard chalk text not seen in a batch still (setting Text.text in batch had no effect); check the writing shows on the slate in VR. (r33)~~ done 6a77e3d / 1b2ae04 / a8436f0
- ~~2026-12-04: Camp options board in the shed still has the old teleport list (no new cabin spots); make it a map too? (r33 UI helper)~~ done 7fc6009 / 6a77e3d (teleport map boards)
- DONE 2026-12-05 (640 -> 220, R10TrashThird): Cut down the litter: too much trash around the map at the event. Lower the scattered trash count (LitterManager pieces / R9 litter patch), Cor to say how much. (Cor 12-04 project chat, after the event)
- ~~2026-12-04: Supply board half invisible in VRChat at the event (still clickable). Do NOT fix for now: Cor is prepping the map for non-RP use with fewer buttons, so the boards will be trimmed instead. (Cor 12-04 project chat, after the event)~~ Fixed 12-10 in a95bede (client UI material swap to queue 3000).
- 2026-12-05: Standard pickup script for all future maps from the Campsite lessons (ItemTick, hand-bone ride or VRCObjectSync, resting items without physics, one-grab hold, same reach/drop). (Cor 12-05 thread)
- 2026-12-08: Keep the rain on in Performance (it is switched off there) and make it cheap; time each rain piece first. (Cor, project chat)
- 2026-12-08: Trim shader variants: 15.7k compiled on a cold cache (Prop Fade ~10k, deferred passes unused) made the upload take ~1 h. (Cor, thread)
- 2026-12-08: Foliage breeze not seen: Full only, Campsite/Foliage only, ~1 cm on low plants; run it in every mode and stronger. (Cor, project chat)
- 2026-12-11: Admin-free map: the items left parked in the shack pools (under the map, off) are still in the scene. Deleting them needs every registry that lists them trimmed (HeldGhost.all, CookKitchen foods/vessels, FireManager fuel* parallel arrays, TentManager hammer arrays, LightVolumeManager, ItemSync chunks, ...). Saves scene size and a little load time. (R11NoAdmin)
- ~~2026-12-11: Dumpster for emptying trash cans: waiting on Cor's model pick.~~ Done 12-11 (Blend Swap 17893, Assets/Dumpster).
- 2026-12-23: The old cooking (`Assets/Cooking/Scripts`, its editor patches, and ScenePrefabs such as CampKit__Bread, Chicken, Corn, Eggs, MallowKit) is still in the project, unused by the map since the new kitchen went in. Models and materials in `Assets/Cooking` are still used. (kitchen move, thread)
- 2026-12-23: No shack board row for milk, tinned tomatoes, beans, the beef tray, the egg carton or a jug of water; the Cooking Lab has them. (kitchen move, thread)
- 2026-12-23: A forest stick roasts food on one end only; the old one did both. (kitchen move, thread)
- 2026-12-23: Every HeldGhost from before the new kitchen has no `terrain` set, so the watch that lifts things fallen under the ground does nothing for them (not for the new kitchen items, which have it). Set it on all of them and test with one item pushed under the ground. (kitchen move, thread)
