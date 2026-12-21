# Hallowing Wood (the campsite world)

- On CorDesk, `Campsite\HallowingWood` is the live project. `Campsite\Unity` next to it is the old copy, kept for its files and history, so don't edit it.
- `Assets/Campsite/TestForestVRC.unity` and its prefabs in `Assets/Campsite/ScenePrefabs` are the source of the world. Edit them in place, and don't re-run the old build or export generators.
- Never commit `Assets/RED_SIM`, `Assets/Foley/Audio` or `Noise_R8.asset`. Their licences forbid sharing the files.
- Performance mode keeps its rain. Cor wants it there.
- Players spawn standing inside the bus, in front of the seats.
- Everything visible in fog has to stay in the depth texture, because the fog reads depth. Without it, plants show dark through the fog.
- Unity rewrites the Udon program assets on every compile. Leave them out of commits, and restore them by path, never with `git checkout -- .`, which also throws away other threads' work.
- Log new assets in `MADE_ASSETS.md`. When something is put off, add it to `FOR_LATER.md` with the date and where it came from.
- Check a change with `python Tools/check/check.py`, then follow the `verify` skill. In a new clone, run it once with `--install-hook`. `SETUP.md` covers the rest of setting up a machine.
