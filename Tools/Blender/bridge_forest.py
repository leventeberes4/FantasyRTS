"""Build the full library in a separate Blender scene via MCP."""
import bpy
import sys
import runpy
import tempfile
from pathlib import Path
from mathutils import Euler, Vector

here = Path(__file__).resolve().parent
old_path = sys.path[:]
old_cache = sys.dont_write_bytecode
prior = {key:sys.modules.pop(key,None) for key in ('grove','fronds','wildfloor')}
scene = bpy.data.scenes.new("Frontier - Woodland studies")
palette = [
    0x3E532A,0x4C5F29,0x52632B,0x586629,0x959733,0x81872F,0x989E3E,0xA969A5,
    0x594332,0x534336,0x9E9B47,0x896441,0x56D8FB,0x67782F,0x849044,0x748538,
    0xAD7DCF,0x9E9A51,0xAE6332,0x87549F,0x5452A0,0x6763AD]


def material(name,rgb):
    m=bpy.data.materials.new(name)
    m.diffuse_color=tuple((((rgb>>k)&255)/255)**2.2 for k in (16,8,0))+(1,)
    m.use_nodes=True
    nodes=m.node_tree.nodes
    bs=nodes.get("Principled BSDF")
    bs.inputs["Roughness"].default_value=.92
    attr=nodes.new("ShaderNodeVertexColor")
    attr.layer_name="Shade"
    attr.location=(-520,280)
    mix=nodes.new("ShaderNodeMixRGB")
    mix.blend_type='MULTIPLY'
    mix.inputs[0].default_value=1
    mix.inputs[1].default_value=m.diffuse_color
    mix.location=(-270,260)
    m.node_tree.links.new(attr.outputs["Color"],mix.inputs[2])
    m.node_tree.links.new(mix.outputs[0],bs.inputs["Base Color"])
    return m


try:
    module=runpy.run_path(str(here/"forest.py"))
    library=module["library"]
    assert len(library)==len(palette)==22
    with tempfile.TemporaryDirectory() as folder, bpy.context.temp_override(scene=scene,view_layer=scene.view_layers[0]):
        files=[]
        for i,(label,build) in enumerate(library):
            g=module['Geometry'](1739+i*137)
            build(g)
            name="Frontier_"+label
            tint=material("Woodland "+label,palette[i])
            mats=[tint]
            if max(g.slots)==1:
                base=0x5C4230
                if label=="Birch": base=0xB4AA96
                if label in ("Glow","Mushroom"): base=0xAB936D
                if label in ("Flowers","Reeds","Cattail"): base=0x69782C
                mats=[material("Stems "+label,base),tint]
            mesh=g.mesh(name,mats)
            if any(poly.area<1e-10 for poly in mesh.polygons):
                raise ValueError("Degenerate surface: "+label)
            obj=bpy.data.objects.new(name,mesh)
            scene.collection.objects.link(obj)
            layer=scene.view_layers[0]
            layer.objects.active=obj
            obj.select_set(True,view_layer=layer)
            layer.update()
            file=Path(folder)/(name+".fbx")
            with bpy.context.temp_override(selected_objects=[obj],active_object=obj,object=obj):
                result=bpy.ops.export_scene.fbx(filepath=str(file),use_selection=True,
                    object_types={'MESH'},axis_forward='-Z',axis_up='Y',
                    apply_scale_options='FBX_SCALE_UNITS',bake_space_transform=True,bake_anim=False,
                    use_triangles=True,colors_type='LINEAR')
            if 'FINISHED' not in result or file.stat().st_size<16000:
                raise RuntimeError("Export failed for "+label)
            files.append(file)
            obj.select_set(False,view_layer=layer)
            if i<8 or i>=19:
                j=i if i<8 else i-11
                obj.location=((j%6-2.5)*13,0 if j<6 else 19,0)
            else:
                obj.location=((i-13)*5,-12,0)
        layer.update()
        bpy.data.libraries.write(str(here/'Frontier_Forest.blend'),{scene},fake_user=True,compress=True)
        for file in files:
            (module['out']/file.name).write_bytes(file.read_bytes())
    if not bpy.app.background:
        bpy.context.window.scene=scene
        for area in bpy.context.screen.areas:
            if area.type!='VIEW_3D': continue
            space=area.spaces.active
            space.overlay.show_overlays=False
            space.region_3d.view_perspective="ORTHO"
            space.region_3d.view_rotation=Euler((.92,0,0),'XYZ').to_quaternion()
            space.region_3d.view_location=Vector((0,3,5))
            space.region_3d.view_distance=49
            space.shading.type='MATERIAL'
            area.tag_redraw()
    print("Published",len(files),scene.name)
finally:
    sys.path[:]=old_path
    sys.dont_write_bytecode=old_cache
    for name,value in prior.items():
        sys.modules.pop(name,None)
        if value is not None:
            sys.modules[name]=value
