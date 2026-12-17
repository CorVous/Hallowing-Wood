cd "/d/VRChat Worlds/Campsite"; B="/c/Program Files/Blender Foundation/Blender 5.2/blender.exe"
g(){ "$B" -b --python tools/grow_fir2.py -- "$@" 2>&1 | grep "COUNTS\|Error\|  File"
  "$B" -b trees/${1}2.blend --python tools/bake_impostor.py -- "D:/VRChat Worlds/Campsite/export/${1}2" 256 2>&1 | grep "IMPOSTOR\|Error\|Trace"
  tools/.venv/Scripts/python tools/pack_impostor.py "D:/VRChat Worlds/Campsite/export/${1}2"; }
(g fir_v1 11 H=31 base=.07 R=5.6 r0=.55 gap=.74; g fir_v4 44 H=32 base=.17 R=5.2 r0=.5 gap=.88 bough=1.12) &
(g fir_v2 22 H=35 base=.09 R=5.8 r0=.6 gap=.76; g fir_v5 55 H=29 base=.13 R=4.9 r0=.46 gap=.82 bough=1.12) &
(g fir_v3 33 H=32.5 base=.06 R=5.9 r0=.52 gap=.72; g fir_v6 66 H=29 base=.15 R=5.1 r0=.5 gap=.82 bough=1.12) &
(g fir_big 101 H=64.5 base=.31 R=11.5 r0=1.9 gap=.56 bough=1 "bark_from=D:/VRChat Worlds/Campsite/export/fir_big_bark.bin") &
wait; echo REGROWN
