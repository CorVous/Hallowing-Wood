cd "/d/VRChat Worlds/Campsite"; B="/c/Program Files/Blender Foundation/Blender 5.2/blender.exe"
timeout 115 "$B" -b source/polyhaven/fir_tree_01/fir_tree_01_2k.blend --python tools/bake_boughs.py -- "D:/VRChat Worlds/Campsite/cards/bough_raw" 840 2>&1 | grep "CARD\|Error\|line "
python -c "
from PIL import Image
s=Image.new('RGB',(2100,1100),(150,165,180)); x=0
for n in ['top_a','top_b','top_c','side_a','side_b','leader']:
    i=Image.open(f'cards/bough_raw/{n}_albedo.png'); i=i.resize((i.width*6//10,i.height)) if 0 else i; i.thumbnail((420,1080)); s.paste(i,(x,0),i); x+=i.width+10
s.crop((0,0,x,760)).save('renders/pines/boughs.jpg',quality=92)"
