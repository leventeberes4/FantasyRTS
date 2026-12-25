"""Generate the first Frontier spruce. Run with Blender --background --factory-startup."""
from pathlib import Path
from math import sin, cos, tau
from random import Random
import bpy
from mathutils import Vector

if not bpy.app.background:
    raise RuntimeError("Run as a background job to protect the open scene")
root = Path(__file__).resolve().parents[2]
output = root / "Assets/_Game/Art/Forest"
output.mkdir(parents=True, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'
rng = Random(1739)
rand = rng.uniform
verts, faces, slots = [], [], []
up = Vector((0, 0, 1))
height = 13.2


def vertex(point):
    verts.append(tuple(point))
    return len(verts)-1


def face(slot, *indices):
    faces.append(indices)
    slots.append(slot)


def radial(angle):
    return Vector((cos(angle), sin(angle), 0))


def stem(z):
    return Vector((.1*sin(z*.51), .08*sin(z*.74), z))


def taper(a, b, r, tip, sides):
    axis = (b-a).normalized()
    x = axis.orthogonal().normalized()
    y = axis.cross(x)
    start = len(verts)
    for i in range(sides):
        v = x*cos(tau*i/sides)+y*sin(tau*i/sides)
        vertex(a+v*r)
        vertex(b+v*tip)
    for i in range(sides):
        j, k = start+2*i, start+2*((i+1)%sides)
        face(0, j, k, k+1, j+1)
    face(0, *[start+2*i+1 for i in range(sides)])


# Buttressed trunk and an uneven skirt of exposed roots.
levels = [(0,.46),(.38,.34),(1.6,.24),(4,.2),(7,.144),(10,.088),(12,.048),(height,.009)]
for (z,r),(end,t) in zip(levels, levels[1:]):
    taper(stem(z), stem(end), r, t, 9)
for i in range(8):
    d = radial(tau*i/8+rand(-.21,.21))
    taper(stem(.32), d*rand(.68,1.22)+up*.037, rand(.12,.21), .027, 5)


def spray(base, direction, length, width, drop, lift):
    # Convex upper keel, hanging asymmetric edges and a raised terminal bud.
    side = up.cross(direction)
    start = vertex(base)
    before = None
    for t, scale in ((.28,.82),(.54,1),(.78,.57)):
        core = base+direction*(t*length)+up*(lift*t-drop*sin(t*2.35))
        row = [vertex(core-side*width*scale*rand(.78,1.2)-up*width*rand(.52,1.1)),
               vertex(core+up*width*.26),
               vertex(core+side*width*scale*rand(.78,1.2)-up*width*rand(.52,1.1))]
        if before is None:
            face(1,start,row[0],row[1])
            face(1,start,row[1],row[2])
        else:
            for j in range(2):
                face(1,before[j],row[j],row[j+1],before[j+1])
        before = row
    end = vertex(base+direction*length+up*(lift-drop*1.12))
    face(1,before[0],end,before[1])
    face(1,before[1],end,before[2])


for i in range(13):
    d = radial(i*2.4)
    z = rand(1.05,3.8)
    taper(stem(z),stem(z)+d*rand(.25,.95)-up*rand(.01,.37),.055,.012,4)

for tier in range(16):
    t = tier/16
    z = 2.85+t*10.15
    radius = 3.14*(1-t)**.72*(.82 if tier==0 else 1)
    count = 9-int(t*4)
    for j in range(count):
        angle = tier*2.4+tau*j/count+rand(-.17,.17)
        d = radial(angle)
        origin = stem(z+rand(-.22,.22))
        length = radius*rand(.76,1.09)
        drop = length*rand(.16,.29)
        lift = -.05+.24*t
        if tier<9:
            taper(origin, origin+d*length*.7-up*(drop-lift*.7),.048,.013,4)
        spray(origin,d,length,length*.21,drop,lift)
        for sign in (-1,1):
            for f in ((.29,.57) if tier<10 else (.39,)):
                u = f+rand(-.05,.05)
                start = origin+d*length*u+up*(lift*u-drop*sin(u*2.35))
                branch = radial(angle+sign*rand(.43,.93))
                size = length*(1-u)*rand(.72,1.03)
                spray(start,branch,size,size*.24,drop*.58,rand(-.14,.12)+.19*t)
for i in range(7):
    spray(stem(12.25),radial(i*tau/7),.16,.19,.04,.99)

mesh = bpy.data.meshes.new("Frontier_Spruce_A")
mesh.from_pydata(verts, [], faces)
if mesh.validate():
    raise RuntimeError("Invalid generated spruce geometry")
for name, color in [('Bark',(.14,.068,.025,1)),('Needles',(.073,.139,.032,1))]:
    material = bpy.data.materials.new(name)
    material.diffuse_color = color
    mesh.materials.append(material)
for poly, slot in zip(mesh.polygons,slots):
    poly.material_index = slot
mesh.update()
obj = bpy.data.objects.new(mesh.name, mesh)
bpy.context.collection.objects.link(obj)
obj.select_set(True)
bpy.context.view_layer.objects.active = obj
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(Path(__file__).with_name("Frontier_Spruce_A.blend")))
result = bpy.ops.export_scene.fbx(filepath=str(output/"Frontier_Spruce_A.fbx"),
    use_selection=True, object_types={'MESH'}, axis_forward='-Z', axis_up='Y',
    apply_scale_options='FBX_SCALE_UNITS', bake_space_transform=True, bake_anim=False,
    use_triangles=True, add_leaf_bones=False, use_custom_props=False)
if 'FINISHED' not in result:
    raise RuntimeError("FBX export failed")
print("Spruce", len(mesh.vertices), "vertices", len(mesh.loop_triangles), "triangles")
