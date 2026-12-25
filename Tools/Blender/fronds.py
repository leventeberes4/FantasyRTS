"""Opaque painted boughs. Z up, metres. Each crown is a terminal limb."""
from math import tau, cos, sin
from mathutils import Vector

Z=Vector((0,0,1))
TURN=2.39996323


def ray(a):
    return Vector((cos(a),sin(a),0))


def leaf(g, p, end, side, fold, tint):
    # A peaked spine with the two sides rolling away from the light.
    mid=p.lerp(end,.53)
    a=g.vertex(p)
    b=g.vertex(mid-side)
    c=g.vertex(mid+Z*fold)
    d=g.vertex(mid+side)
    e=g.vertex(end)
    g.face(1,a,b,c,shade=tint*.78)
    g.face(1,a,c,d,shade=tint*.66)
    g.face(1,b,e,c,shade=tint)
    g.face(1,c,e,d,shade=tint*.9)


def crown(g,center,radius,depth):
    p=Vector(center)
    rand=g.rng.uniform
    yaw=rand(0,tau)
    tint=rand(.84,1.08)
    # Nested uneven lobes give a convex, shaded body under the outer leaves.
    for j in range(4):
        a=yaw+j*TURN
        r=radius*(.68 if j==0 else .5)
        q=p+ray(a)*radius*(.11 if j==0 else .56)+Z*depth*(.34 if j==0 else rand(-.28,.15))
        h=depth*rand(.52,.74)
        top=g.vertex(q+Z*h)
        low=g.vertex(q-Z*h*.83)
        ring=[]
        for i in range(7):
            b=a+i*tau/7
            ring.append(g.vertex(q+ray(b)*r*rand(.74,1.12)+Z*h*rand(-.39,.38)))
        for i in range(7):
            g.face(1,ring[i-1],ring[i],top,shade=tint*rand(.9,1.13))
            g.face(1,ring[i],ring[i-1],low,shade=tint*.52)
        # Three staggered folded fans on each distal edge, plus the sunlit tips.
        for k in range(6):
            b=a+rand(-1.3,1.3) if j else a+k*TURN
            out=ray(b)
            side=Z.cross(out)
            tier=k%3
            root=q+Z*h*(.5-.32*tier)+out*r*.21
            tip=root+out*r*rand(.73,1.14)+Z*h*rand(-.38,.22)
            leaf(g,root,tip,side*r*rand(.245,.39),h*.27,tint*rand(.95,1.29)-tier*.09)


def fir(g, pine=False):
    rand=g.rng.uniform
    h=10.4 if pine else 12.6
    lean=ray(rand(0,tau))*rand(.2,.62)
    def axis(t):
        return lean*t*t+Z*h*t+ray(t*9)*.055
    for i in range(9):
        t=i/9
        g.taper(axis(t),axis((i+1)/9),.29*(1-t)+.014,.29*(1-t-1/9)+.014,7)
    for i in range(7):
        a=i*TURN
        mid=ray(a)*.54+Z*.17
        g.taper(axis(.066),mid,.21,.122,5)
        g.taper(mid,ray(a+.18)*rand(.89,1.28)+Z*.025,.122,.018,5)
    for i in range(9):
        t=rand(.085,.29)
        g.taper(axis(t),axis(t)+ray(i*TURN)*rand(.31,.77)-Z*.21,.041,.013,3)
    # Broken whorls. Upper branches stand up, older skirts bend under their weight.
    levels=10 if pine else 13
    phase=rand(0,tau)
    for i in range(levels):
        v=i/levels
        t=(.35+.63*v) if pine else (.15+.84*v)
        n=8-int(v*3)
        for j in range(n):
            angle=phase+i*TURN+tau*j/n+rand(-.16,.16)
            d=ray(angle)
            side=Z.cross(d)
            root=axis(t+rand(-.014,.014))
            length=(2.65*(1-v)**.46 if pine else 2.98*(1-v)**.76)*rand(.79,1.09)
            slope=length*(rand(-.03,.22) if pine else rand(-.4,-.23))+.54*v
            bow=root+d*length*.53+Z*(slope*.52-.12*length)
            end=root+d*length+Z*slope+side*rand(-.12,.12)
            tone=rand(.86,1.1)
            if pine or i<4:
                g.taper(root,bow,.057,.024,4)
            base=root.lerp(bow,.55 if pine else .1)
            width=length*(.285 if pine else .23)
            # Central fold and broken skirts with narrow descending fingers.
            leaf(g,base,end,side*width,width*.55,tone)
            for sign in (-1,1):
                for u in (.28,.55,.78):
                    origin=base.lerp(end,u-.18)
                    reach=length*(1.12-u)
                    lateral=side*sign*reach*rand(.32,.54)
                    tip=origin+d*reach*.66+lateral-Z*reach*rand(.19,.51)
                    leaf(g,origin,tip,side*reach*.24,reach*.145,tone*rand(.75,1.14))
                    if u<.6 and i<levels-2:
                        tip2=tip+side*sign*.1-Z*reach*rand(.08,.27)
                        leaf(g,origin.lerp(tip,.43),tip2,side*reach*.145,reach*.09,tone*.83)
    for i in range(7):
        d=ray(i*TURN)
        leaf(g,axis(.9),axis(1)+d*.07,Z.cross(d)*.155,.08,1.15)


def spruce(g):
    fir(g)


def pine(g):
    fir(g,True)
