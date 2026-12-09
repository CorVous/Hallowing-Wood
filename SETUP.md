# Setting up a machine

How to open this project on a new machine (or replace an older copy) from the GitHub repo.
Most files come with the clone. A few cannot be shared publicly, so they are copied in by hand once.

## What you need installed

- Unity **2022.3.22f1** (through Unity Hub)
- Git for Windows
- VRChat Creator Companion (VCC), with these community repos added (Settings > Packages > Add Repository):
  - `https://redsim.github.io/vpmlisting/index.json` (VRC Light Volumes)
  - `https://mochiescode.github.io/Mochies-Unity-Shaders/index.json` (Mochie shaders)

## 1. Move the old copy aside

If the machine already has the project at `D:\VRChat Worlds\Campsite\Unity`, close Unity and rename that folder to
`Unity_old`. Keep it until step 3 is done: it holds the files that are not on GitHub.

## 2. Clone

```powershell
git clone git@github.com:CorVous/Hallowing-Wood.git "D:\VRChat Worlds\Campsite\Unity"
```

## 3. Copy in the files that are not on GitHub

These are left out on purpose (their licences forbid sharing the files). Copy them from `Unity_old`, or from the
other machine:

| Folder | What it is |
| --- | --- |
| `Assets\RED_SIM\` (with `Assets\RED_SIM.meta`) | GPU Rain and VRCLV Fog (paid RED_SIM packs) |
| `Assets\Foley\Audio\` (with `Assets\Foley\Audio.meta`) | Footstep sounds (Benjamin Kirk, Forest Floor Foley Vol. 1) |

Copy each folder together with its `.meta` file, so Unity keeps the same asset IDs and nothing in the scene breaks.
`Assets\Campsite\Generated\Noise_R8.asset` is not needed: Unity rebuilds it from RED_SIM on first open.

## 4. Resolve the packages

In VCC, add the project (Projects > Add Existing Project) and let it resolve. It installs VRChat Worlds SDK 3.10.6,
Mochie shaders 2.0.0 and VRC Light Volumes 3.0.1 from `Packages/vpm-manifest.json`.

## 5. First open

The first import compiles every shader. On a laptop GPU one of them (Prop Fade) took close to Unity's 10-minute
compiler limit before a fix, so open the project the first time with a longer limit to be safe:

```powershell
$env:UNITY_SHADER_COMPILER_TASK_TIMEOUT_MINUTES = "90"; & "C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe" -projectPath "D:\VRChat Worlds\Campsite\Unity"
```

The first import takes a while. Then open `Assets/Campsite/TestForestVRC.unity`.

## Working with the repo

- `git pull` before starting, commit and `git push` when done. Work on `main`.
- The scene is split into prefabs under `Assets/Campsite/ScenePrefabs` so every file stays under GitHub's 100 MB
  limit. Links from pickups to shared objects (the kitchen, fire manager, item chunks, terrain and others) are not
  saved in the files: `Assets/Editor/SceneRewire.cs` fills them back in on every build and every Play. After running a
  tool that sets those links again, run **Tools > Campsite > Scene split > Strip shared links** and save the scene, or
  the scene file grows back.
- Never commit `Assets/RED_SIM`, `Assets/Foley/Audio` or `Noise_R8.asset` (`.gitignore` already excludes them).
