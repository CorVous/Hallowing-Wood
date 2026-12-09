# Swim: credits

Every sound in `Assets/Swim/Audio` is cut from a Freesound recording released under **CC0 1.0** (public domain
dedication; credit optional, given here anyway). Each licence was checked on the sound's own Freesound page on
2026-12-02. None is AI-generated. Sources are the Freesound HQ previews (Ogg). Processing (ffmpeg): trimmed, mixed to
mono, high-passed, loudness-normalised, short fades on one-shots, loops cross-faded at the seam (equal-power),
re-encoded as Ogg Vorbis q4.

| File | What | Recording | Author | Licence | Source |
|---|---|---|---|---|---|
| splash_in_1.ogg, splash_in_2.ogg, splash_in_3.ogg | Going into the water (3D one-shots, the three jumps of the recording, 0.25-3.0 s, 5.25-8.0 s, 9.6-12.4 s) | Foley_Natural_Water_Jump_Mono.wav | Nox_Sound | CC0 1.0 | https://freesound.org/people/Nox_Sound/sounds/585744/ |
| splash_out.ogg | Coming out of the water (3D one-shot, 0.5-4.2 s) | water movement body step out of pool splash drips | kyles | CC0 1.0 | https://freesound.org/people/kyles/sounds/637948/ |
| swim_loop.ogg | Swimming strokes at the surface (2D loop, 0.3-8.6 s, 1.2 s seam) | S21-29 Swimming in pool.wav | craigsmith | CC0 1.0 | https://freesound.org/people/craigsmith/sounds/675570/ |
| underwater_loop.ogg | Under the surface (2D loop, 0-45 s, 2.5 s seam) | Ambiance_Underwater_Stereo.wav | Nox_Sound | CC0 1.0 | https://freesound.org/people/Nox_Sound/sounds/482116/ |

The underwater screen effect is Mochie's "Underwater Visuals" shader from the Mochie shader package already in the
project (Assets/Mochie, MIT licence, MochiesCode/Mochies-Unity-Shaders); `Generated/underwater.mat` is a copy of
its sample material with the lake's colours.
