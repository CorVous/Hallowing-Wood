# Sleeping bag stuff sack: 0.38 m along X, radius ~0.1. One mesh, one material (fabric tinted by _Color; straps dark in
# the albedo). Wrinkles come from a dense copy baked to normal + AO.  blender -b --python sack.py
import bpy, bmesh, math, numpy as np
from mathutils import Vector, noise
OUT="D:/VRChat Worlds/Campsite/mech/sack/"
bpy.ops.wm.read_factory_settings(use_empty=True)
L=.38; R=.1; CAP=.16            # v < CAP of the sheet: the two ends (left half back end, right half mouth); u > .94: straps
def prof(t):                    # t 0..1 along X -> radius
    if t<.10: return R*math.sqrt(max(0,1-((.10-t)/.10)**2))*.55+R*.45*min(1,t/.10)**.4
    if t>.84: k=(t-.84)/.16; return R*(1-.80*k**1.25)
    return R*(1+.03*math.sin((t-.1)/.74*math.pi*3))
def wr(x,th,t,fine):            # radial wrinkle height, metres
    p=Vector((x*9,math.cos(th)*1.5,math.sin(th)*1.5)); h=.010*noise.noise(p)
    gather=max(0,(t-.60)/.40)**1.6; h+=.010*gather*math.sin(th*11+2*noise.noise(p*1.3))*(1-.5*max(0,(t-.9)/.1))
    back=max(0,(.22-t)/.22)**1.5; h+=.004*back*math.sin(th*9+1.3)
    if fine:
        q=Vector((x*22,math.cos(th)*3.2,math.sin(th)*3.2)); r=1-abs(noise.noise(q))*2.2; h+=.0035*max(0,r)**3
        q=Vector((x*50+7,math.cos(th)*6,math.sin(th)*6)); r=1-abs(noise.noise(q))*2.2; h+=.0012*max(0,r)**3
    for s in (.30,.66):         # the two compression straps pinch it
        h-=.007*math.exp(-((t-s)/.035)**2)
    return h
def make(name,nx,nr,fine):
    bm=bmesh.new(); uv=bm.loops.layers.uv.new('UVMap'); rings=[]
    ts=[0.012,.035,.07,.12,.2,.27,.30,.33,.42,.52,.62,.66,.70,.78,.84,.89,.94,1.0] if nx==0 else [.012+(1-.012)*i/nx for i in range(nx+1)]
    for t in ts:
        x=-L/2+L*t; row=[]
        for q in range(nr):
            th=2*math.pi*q/nr; r=prof(t)+wr(x,th,t,fine); flat=1-.10*max(0,-math.sin(th))**3   # sits a little flat underneath (-Z in Blender)
            row.append(bm.verts.new((x,r*math.cos(th),r*math.sin(th)*flat)))
        rings.append(row)
    V=lambda t: CAP+.01+(1-CAP-.012)*t
    for i in range(len(ts)-1):
        for q in range(nr):
            q2=(q+1)%nr; f=bm.faces.new((rings[i][q],rings[i][q2],rings[i+1][q2],rings[i+1][q]))
            for l,(a,b) in zip(f.loops,((i,q),(i,q+1),(i+1,q+1),(i+1,q))): l[uv].uv=(.005+.925*b/nr,V(ts[a]))
            f.smooth=True
    for row,x,cu,sgn in ((rings[0],-L/2-.001,.115,-1),(rings[-1],L/2-.012,.345,1)):   # ends
        c=bm.verts.new((x,0,0)); rr=max(v.co.yz.length for v in row)
        for q in range(nr):
            a,b=row[q],row[(q+1)%nr]; f=bm.faces.new((c,b,a) if sgn<0 else (c,a,b)); f.smooth=True
            for l in f.loops: l[uv].uv=(cu+l.vert.co.y/rr*.073,CAP/2+l.vert.co.z/rr*.073)
    # straps: flat bands standing 2 mm off the fabric, a buckle, and the draw cord with its toggle
    def su(l,u,v): l[uv].uv=(.955+.04*u,.02+.96*v)
    for s in (.30,.66):
        x=-L/2+L*s; n=nr
        edge=[]
        for dx,o in ((-.0125,.0005),(-.0125,.0035),(.0125,.0035),(.0125,.0005)):
            t=s+dx/L; edge.append([bm.verts.new((x+dx,(prof(s)+wr(x,2*math.pi*q/n,s,False)+o)*math.cos(2*math.pi*q/n),(prof(s)+wr(x,2*math.pi*q/n,s,False)+o)*math.sin(2*math.pi*q/n)*(1-.10*max(0,-math.sin(2*math.pi*q/n))**3))) for q in range(n)])
        for k in range(3):
            for q in range(n):
                q2=(q+1)%n; f=bm.faces.new((edge[k][q],edge[k][q2],edge[k+1][q2],edge[k+1][q])); f.smooth=False; f.tag=True
                for l,(a,b) in zip(f.loops,((k,q),(k,q+1),(k+1,q+1),(k+1,q))): su(l,(0,.1,.9,1)[a],.25+.75*b/n)
        r0=prof(s)+.002
        box(bm,uv,su,Vector((x,0,r0)),(.015,.018,.0045),.1)
    m=L/2; tube(bm,uv,su,[Vector((m-.028,0,.036)),Vector((m-.010,.004,.034)),Vector((m+.012,.008,.018)),Vector((m+.030,.004,-.006))],.0022)
    box(bm,uv,su,Vector((m+.010,.0075,.020)),(.011,.009,.008),.1)
    # carry loop on the back end
    tube(bm,uv,su,[Vector((-m+.010,-.032,.0)),Vector((-m-.016,-.020,0)),Vector((-m-.022,0,0)),Vector((-m-.016,.020,0)),Vector((-m+.010,.032,0))],.004)
    bmesh.ops.recalc_face_normals(bm,faces=[f for f in bm.faces if not f.smooth and not f.tag]); me=bpy.data.meshes.new(name); bm.to_mesh(me); o=bpy.data.objects.new(name,me); bpy.context.scene.collection.objects.link(o); return o
def box(bm,uv,su,c,h,v):
    r=bmesh.ops.create_cube(bm,size=1); vs=r['verts']
    for q in vs: q.co=c+Vector((q.co.x*h[0]*2*.8,q.co.y*h[1]*2*.8,q.co.z*h[2]*2))
    for f in {f for q in vs for f in q.link_faces}:
        for l,(a,b) in zip(f.loops,((0,0),(1,0),(1,1),(0,1))): su(l,.2+.6*a,.05+.12*b)
def tube(bm,uv,su,pts,r):
    prev=None; N=4
    for i,p in enumerate(pts):
        d=(pts[min(i+1,len(pts)-1)]-pts[max(i-1,0)]).normalized(); a=d.cross(Vector((0,0,1)) if abs(d.z)<.9 else Vector((0,1,0))).normalized(); b=d.cross(a)
        ring=[bm.verts.new(p+(a*math.cos(2*math.pi*k/N)+b*math.sin(2*math.pi*k/N))*r) for k in range(N)]
        if prev:
            for k in range(N):
                f=bm.faces.new((prev[k],prev[(k+1)%N],ring[(k+1)%N],ring[k])); f.smooth=False
                for l,(x,y) in zip(f.loops,((0,0),(1,0),(1,1),(0,1))): su(l,.2+.6*x,.05+.12*y)
        prev=ring
hi=make('hi',220,288,True); lo=make('stuff_sack',0,20,False)
print('tris',sum(len(p.vertices)-2 for p in lo.data.polygons),'bounds',[tuple(round(v,3) for v in lo.bound_box[i]) for i in (0,6)])
sc=bpy.context.scene; sc.render.engine='CYCLES'; sc.cycles.device='CPU'; sc.cycles.samples=32
S=512; imgs={}
mat=bpy.data.materials.new('stuff_sack'); mat.use_nodes=True; lo.data.materials.append(mat); hm=bpy.data.materials.new('hi'); hm.use_nodes=True; hi.data.materials.append(hm)
nt=mat.node_tree; tn=nt.nodes.new('ShaderNodeTexImage'); nt.nodes.active=tn
w=bpy.data.worlds.new('w'); sc.world=w
for kind,typ in (('normal','NORMAL'),('ao','AO')):
    im=bpy.data.images.new(kind,S,S,float_buffer=False); im.colorspace_settings.name='Non-Color'; tn.image=im; imgs[kind]=im
    bpy.ops.object.select_all(action='DESELECT'); hi.select_set(True); lo.select_set(True); bpy.context.view_layer.objects.active=lo
    bpy.ops.object.bake(type=typ,use_selected_to_active=True,cage_extrusion=.012,max_ray_distance=.03,margin=6)
ao=np.array(imgs['ao'].pixels[:]).reshape(S,S,4)[:,:,0]
rng=np.random.default_rng(3); y,x=np.mgrid[0:S,0:S]
base=np.full((S,S),.80); rip=((x%16==0)|(y%16==0)); base[rip]*=.94; base*=1+rng.normal(0,.012,(S,S))
A=(base*(.45+.55*np.clip(ao,0,1)))[:,:,None]*np.array([1,1,1.0]); strap=x>=int(.945*S); weave=.085+.02*((y//2)%2); A[strap]=weave[strap][:,None]
al=np.ones((S,S,4)); al[:,:,:3]=A
# the mouth: dark in the middle where it closes
im=bpy.data.images.new('albedo',S,S); im.pixels=al.ravel().tolist(); 
for n,i in (('sack_albedo',im),('sack_normal',imgs['normal'])): i.filepath_raw=OUT+n+'.png'; i.file_format='PNG'; i.save()
bpy.data.objects.remove(hi)
bpy.ops.wm.save_as_mainfile(filepath=OUT+'sack.blend')
bpy.ops.object.select_all(action='DESELECT'); lo.select_set(True); bpy.context.view_layer.objects.active=lo
bpy.ops.export_scene.fbx(filepath=OUT+'stuff_sack.fbx',use_selection=True,object_types={'MESH'},bake_space_transform=True,apply_scale_options='FBX_SCALE_UNITS',mesh_smooth_type='FACE',add_leaf_bones=False,path_mode='STRIP')
# a look
nt.nodes.clear(); out=nt.nodes.new('ShaderNodeOutputMaterial'); b=nt.nodes.new('ShaderNodeBsdfPrincipled'); b.inputs['Roughness'].default_value=.55; t=nt.nodes.new('ShaderNodeTexImage'); t.image=im; mx=nt.nodes.new('ShaderNodeVectorMath'); mx.operation='MULTIPLY'; mx.inputs[1].default_value=(.75,.13,.1); ni=nt.nodes.new('ShaderNodeTexImage'); ni.image=imgs['normal']; nn=nt.nodes.new('ShaderNodeNormalMap')
L_=nt.links.new; L_(t.outputs[0],mx.inputs[0]); L_(mx.outputs[0],b.inputs['Base Color']); L_(ni.outputs[0],nn.inputs[1]); L_(nn.outputs[0],b.inputs['Normal']); L_(b.outputs[0],out.inputs[0])
w.use_nodes=True; w.node_tree.nodes['Background'].inputs[0].default_value=(.6,.65,.7,1); w.node_tree.nodes['Background'].inputs[1].default_value=.5
s=bpy.data.objects.new('s',bpy.data.lights.new('s','SUN')); s.data.energy=3; s.rotation_euler=Vector((.6,-.5,1)).to_track_quat('Z','Y').to_euler(); sc.collection.objects.link(s)
cam=bpy.data.objects.new('c',bpy.data.cameras.new('c')); sc.collection.objects.link(cam); sc.camera=cam; sc.render.resolution_x,sc.render.resolution_y=700,500
for n,p in (('a',(.45,-.55,.35)),('b',(-.5,-.45,.25)),('c',(.75,0,.06))):
    cam.location=p; cam.rotation_euler=(Vector((0,0,0))-Vector(p)).to_track_quat('-Z','Y').to_euler(); sc.render.filepath=OUT+'look_'+n+'.png'; bpy.ops.render.render(write_still=True)
