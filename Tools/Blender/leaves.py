"""Paired leaflets and branching veins for the enchanted canopy cutouts."""
import bpy
import numpy as np
from random import Random
from math import atan2, cos, sin


def texture(out):
    rng=Random(235)
    size=512
    y,x=np.mgrid[0:size,0:size].astype(np.float32)/size
    rgba=np.zeros((size,size,4),dtype=np.float32)
    rgba[:,:,:3]=.45

    def blade(a,b,width,value,twig=False):
        dx,dy=b[0]-a[0],b[1]-a[1]
        l=(dx*dx+dy*dy)**.5
        u=((x-a[0])*dx+(y-a[1])*dy)/(l*l)
        v=((x-a[0])*dy-(y-a[1])*dx)/(l*width)
        inside=(u>=0)&(u<=1)&(np.abs(v)<(1 if twig else 1-(2*u-1)**2))
        shade=value*(.76+.32*u+.17*(v>0)+.16*(np.abs(v)<.07))
        rgba[inside,:3]=np.minimum(1,shade[inside,None])
        rgba[inside,3]=1

    blade((.5,0),(.5,.91),.009,.16,True)
    for sign in (-1,1):
        for j in range(6):
            a=(.5,.04+.129*j)
            b=(.5+sign*(.36-.04*j)*rng.uniform(.82,1.04),a[1]+rng.uniform(.16,.22))
            blade(a,b,.0045,.21,True)
            angle=atan2(b[1]-a[1],b[0]-a[0])
            for i in range(11):
                t=(i+1)/11
                p=(a[0]+(b[0]-a[0])*t,a[1]+(b[1]-a[1])*t)
                theta=angle+(-1 if i%2 else 1)*rng.uniform(.46,1.26)
                length=rng.uniform(.09,.166)*(1-.28*t)
                blade(p,(p[0]+length*cos(theta),p[1]+length*sin(theta)),length*rng.uniform(.21,.36),rng.uniform(.37,.91))
    rgba[:4,:,3]=rgba[-4:,:,3]=rgba[:,:4,3]=rgba[:,-4:,3]=0
    im=bpy.data.images.new("FrontierSpray",size,size,alpha=True)
    im.pixels.foreach_set(rgba.ravel())
    im.filepath_raw=str(out/"Frontier_Spray.png")
    im.file_format='PNG'
    im.save()
    bpy.data.images.remove(im)
