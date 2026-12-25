"""Frontier vegetation library. Run with BuildForest.ps1 in background Blender."""
import bpy
import sys
from pathlib import Path
from math import sin, cos, pi, tau
from mathutils import Vector
from random import Random

here = Path(__file__).resolve().parent
sys.path.insert(0, str(here))
sys.dont_write_bytecode = True
import grove
import wildfloor
import fronds

out = here.parents[1] / "Assets/_Game/Art/Forest/Library"
out.mkdir(exist_ok=True, parents=True)
up = Vector((0, 0, 1))


def radial(a):
    return Vector((cos(a), sin(a), 0))


class Geometry:
    def __init__(self, seed):
        self.rng = Random(seed)
        self.colors = Random(seed + 317)
        self.vertices, self.faces, self.slots, self.shades = [], [], [], []

    def vertex(self, point):
        self.vertices.append(tuple(point))
        return len(self.vertices)-1

    def face(self, slot, *indices, shade=None):
        self.faces.append(indices)
        self.slots.append(slot)
        self.shades.append(shade if shade is not None else self.colors.uniform(.85,1.08))

    def taper(self, a, b, r, tip, sides=6, slot=0):
        a,b = Vector(a),Vector(b)
        axis = (b-a).normalized()
        x = axis.orthogonal().normalized()
        y = axis.cross(x)
        start = len(self.vertices)
        for i in range(sides):
            d = x*cos(tau*i/sides)+y*sin(tau*i/sides)
            self.vertex(a+d*r)
            self.vertex(b+d*max(.0005,tip))
        for i in range(sides):
            j,k = start+2*i,start+2*((i+1)%sides)
            self.face(slot,j,k,k+1,j+1)
        self.face(slot, *[start+2*i+1 for i in range(sides)])

    def blob(self, center, radii, sides=7, rings=3, slot=1, rough=.14):
        center = Vector(center)
        rx,ry,rz = radii
        base = self.vertex(center-up*rz)
        phase = self.rng.random()*tau
        prev = []
        for j in range(rings):
            angle = pi*((j+1)/(rings+1)-.5)
            row = []
            for i in range(sides):
                a = phase+tau*(i+.33*(j%2))/sides
                d = Vector((rx*cos(a)*cos(angle),ry*sin(a)*cos(angle),rz*sin(angle)))
                row.append(self.vertex(center+d*self.rng.uniform(1-rough,1+rough)))
            for i in range(sides):
                k = (i+1)%sides
                if prev:
                    self.face(slot,prev[i],prev[k],row[k],row[i])
                else:
                    self.face(slot,base,row[k],row[i])
            prev = row
        peak = self.vertex(center+up*rz)
        for i in range(sides):
            self.face(slot,prev[i],prev[(i+1)%sides],peak)

    def mesh(self, name, materials=None):
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(self.vertices, [], self.faces)
        if mesh.validate() or len(mesh.polygons)!=len(self.slots):
            raise RuntimeError(name+" invalid faces")
        for slot in range(max(self.slots)+1):
            mesh.materials.append(materials[slot] if materials else bpy.data.materials["Crown" if slot else "Base"])
        values = mesh.color_attributes.new(name="Shade",type="BYTE_COLOR",domain="CORNER")
        for poly,slot,shade in zip(mesh.polygons,self.slots,self.shades):
            poly.material_index=slot
            value=min(1,max(.08,shade*.75))
            for idx in poly.loop_indices:
                values.data[idx].color=(value,value,value,1)
        mesh.update()
        mesh.calc_loop_triangles()
        print(name,len(mesh.loop_triangles),"triangles")
        return mesh


library=[
    ("Spruce_A",fronds.spruce),("Spruce_B",fronds.spruce),
    ("Pine_A",fronds.pine),("Pine_B",fronds.pine),
    ("Oak_A",grove.oak),("Oak_B",grove.oak),("Birch",grove.birch),
    ("Ancient",grove.ancient),("Snag",wildfloor.snag),("Swamp",wildfloor.swamp),
    ("Reeds",wildfloor.reeds),("Cattail",wildfloor.cattail),("Glow",wildfloor.glow),
    ("Shrub_A",wildfloor.shrub),("Shrub_B",wildfloor.shrub),("Fern",wildfloor.fern),
    ("Flowers",wildfloor.flowers),("Grass",wildfloor.grass),("Mushroom",wildfloor.mushroom),
    ("Moonwood",grove.moonwood),("Spire_A",grove.spire),("Spire_B",grove.spire)]
if __name__=="__main__":
    import runpy
    runpy.run_path(str(here/"bridge_forest.py"))
