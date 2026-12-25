"""Broadleaf silhouettes for Frontier's two-material foliage renderer (Z up)."""
from math import cos, sin, tau
from mathutils import Vector


UP = Vector((0, 0, 1))
TURN = 2.39996323


def _dir(a):
    return Vector((cos(a), sin(a), 0))


def _wood(g, points, radii, sides=5, twist=.13):
    """Transport a fluted cross section around bends without seams at joints."""
    ridge = [g.rng.uniform(.85, 1.13) for _ in range(sides)]
    previous = None
    axis = (points[1] - points[0]).orthogonal().normalized()
    for i, p in enumerate(points):
        tangent = (points[min(i+1, len(points)-1)] - points[max(i-1, 0)]).normalized()
        axis = (axis - tangent*axis.dot(tangent)).normalized()
        side = tangent.cross(axis)
        row = []
        for j in range(sides):
            angle = tau*j/sides + i*twist
            offset = axis*cos(angle) + side*sin(angle)
            surface = p + offset*(radii[i]*ridge[j])
            surface.z = max(0, surface.z)
            row.append(g.vertex(surface))
        if previous is None:
            g.face(0, *reversed(row))
        else:
            for j in range(sides):
                g.face(0, previous[j-1], previous[j], row[j], row[j-1],
                       shade=.7 + .28*ridge[j])
        previous = row
    g.face(0, *previous)


def _pad(g, p, radius, depth, droop=False):
    """Layer scalloped leaf masses with folded sprays along the exposed rim."""
    rand = g.rng.uniform
    phase = rand(0, tau)
    n = 7
    bottom = g.vertex(p - UP*depth*.68)
    top = g.vertex(p + UP*depth)
    lower, upper = [], []
    for j in range(n):
        a = phase + tau*j/n
        out = _dir(a)
        lower.append(g.vertex(p + out*(radius*rand(.8, 1.12)) - UP*depth*rand(.04, .4)))
        upper.append(g.vertex(p + _dir(a+.29)*(radius*rand(.43, .9)) + UP*depth*rand(.4, .82)))
        # A spray starts inside the crown. Two different pitches catch light
        # across its length even at the shallow strategic camera angle.
        side = UP.cross(out)
        mid = p + out*radius*.87 + UP*depth*rand(-.15, .29)
        v = g.vertex(mid - out*radius*.46)
        l = g.vertex(mid - side*radius*.19)
        r = g.vertex(mid + side*radius*.21)
        peak = g.vertex(mid + UP*depth*.20)
        tip = g.vertex(mid + out*radius*rand(.23, .49)
                       - UP*depth*(rand(.72, 1.52) if droop else rand(.10, .48)))
        g.face(1, v, l, peak)
        g.face(1, v, peak, r)
        g.face(1, peak, l, tip)
        g.face(1, peak, tip, r)
    for j in range(n):
        g.face(1, bottom, lower[j], lower[j-1], shade=.57)
        g.face(1, lower[j-1], lower[j], upper[j-1], shade=.82)
        g.face(1, lower[j], upper[j], upper[j-1])
        g.face(1, upper[j-1], upper[j], top, shade=1.13)


def _roots(g, radius, count, fork=False):
    rand = g.rng.uniform
    for i in range(count):
        d = _dir(tau*i/count + rand(-.19, .19))
        side = UP.cross(d)
        a = d*radius*.34 + UP*radius*.52
        b = d*radius*1.5 + UP*radius*.42 + side*radius*rand(-.5, .5)
        c = d*radius*2.6 + UP*radius*.24
        end = d*radius*rand(3.2, 4.7) + side*radius*rand(-.86, .86) + UP*.044
        _wood(g, [a,b,c,end], [radius*.57,radius*.37,radius*.23,.032])
        if fork:
            _wood(g, [b, c + side*radius*.79, end + side*radius*1.23],
                  [radius*.28,radius*.15,.025], 4)


def _bloom(g, p, radius, depth, old):
    """Flattened shadow core with staggered fans of folded, pointed leaves."""
    rand = g.rng.uniform
    depth *= .61
    # Small dark inner mass behind leaf-bearing branch tips.
    g.blob(p, (radius*.61, radius*.60, depth*.62), sides=6, rings=2, rough=.21)
    phase=rand(0,tau)
    for j in range(19 if old else 13):
        out=_dir(phase+j*TURN)
        side=UP.cross(out)
        t=(j%4)/3
        start=p-out*radius*.16+UP*depth*(.13-t*.25)
        end=p+out*radius*rand(.86,1.38)*( .68+.32*t )+UP*depth*(1.34-t*2.08)
        span=radius*rand(.43,.69)
        g.card(start,end,side*span+UP*rand(-.43,.43)*span,rand(.88,1.23)-t*.21)


def _oak(g, old, magic=False):
    rand = g.rng.uniform
    size = 2 if old else 1
    trunk = [Vector(p)*size for p in [
        (0,0,0), (.04,-.03,.56), (-.18,.03,1.58), (-.23,.18,2.38),
        (.14,.21,3.04), (.42,-.07,3.74), (.22,-.23,4.52),
        (-.08,-.13,5.25), (.14,.04,6.17)]]
    girth = 2.65 if old else 1
    widths = [v*girth for v in (.50,.34,.29,.26,.23,.18,.13,.09,.04)]
    _wood(g, trunk, widths, 11 if old else 8, .26)
    _roots(g, widths[1], 9 if old else 6, old)
    if old:
        # Spiral buttresses carry the root ridges up the twisted bole.
        for j in range(6):
            knots = [trunk[i] + _dir(j*tau/6 + i*.59)*widths[i]*.91 for i in range(7)]
            _wood(g, knots, [.34,.27,.25,.19,.16,.12,.04], 5)

    def foliage(p, radius, depth):
        if magic:
            _bloom(g,p,radius,depth,old)
        else:
            _pad(g,p,radius,depth)
    count = 12 if old else 9
    for j in range(count):
        t = j/(count-1)
        d = _dir(j*TURN + rand(-.19,.19))
        side = UP.cross(d)
        start = trunk[3+int(t*4)]
        reach = (2.32 - 1.12*t)*rand(.91,1.09)
        tip = (d*reach + UP*(3.74 + t*2.46 + rand(-.23,.23)))*size
        bend = side*size*rand(-.58,.58)
        elbow = start.lerp(tip,.57) + bend - UP*size*.29
        points = [start, start.lerp(tip,.25) + UP*size*.18, elbow,
                  elbow.lerp(tip,.53) - bend*.48 + UP*size*.08, tip]
        r = (.17-.1*t)*girth
        _wood(g, points, [r,r*.87,r*.68,r*.51,r*.22], 6)
        width = size*rand(.78,1.02)
        foliage(tip, width, width*.93)
        for sign in (-1,1):
            fork = tip + side*(sign*.65*size) + UP*size*rand(-.46,.17)
            _wood(g, [elbow, elbow.lerp(fork,.64) + side*sign*.18*size, fork],
                  [r*.64,r*.41,r*.13], 4)
            foliage(fork, width*.72, width*.54)
            if old:
                foliage(fork+d*width*.36-UP*width*.22, width*.54, width*.38)
        foliage(tip-d*width*.76+UP*width*.15, width*.82, width*.69)
    foliage(trunk[-1], size*.94, size*.89)


def oak(g):
    _oak(g, False)


def ancient(g):
    _oak(g, True, True)


def moonwood(g):
    _oak(g, False, True)


def spire(g):
    rand=g.rng.uniform
    stem=[Vector((.29*sin(1.3*i),.24*cos(i)-.24,i*1.14)) for i in range(10)]
    _wood(g,stem,[.55,.32,.28,.24,.21,.17,.14,.10,.07,.03],8,.27)
    _roots(g,.32,6)
    for j in range(15):
        t=j/15
        start=stem[2+int(6*t)]
        d=_dir(j*TURN+rand(-.25,.25))
        side=UP.cross(d)
        end=start+d*(1.68-t*.73)+UP*rand(1.1,2.25)
        mid=start.lerp(end,.6)+side*.32-UP*.3
        _wood(g,[start,mid,end],[.12,.071,.013],4)
        r=rand(.71,1.09)
        _bloom(g,end,r,r*.79,False)
        _bloom(g,end-side*.54-UP*.47,r*.76,r*.65,False)
    _bloom(g,stem[-1],.93,1.13,False)


def birch(g):
    rand = g.rng.uniform
    stem = [Vector((.12*sin(i*.88)+.035*i,.11*sin(i*.72),i*.82)) for i in range(9)]
    _wood(g, stem, [.25,.17,.14,.12,.10,.08,.065,.044,.02], 7)
    _roots(g, .17, 5)
    for i in range(13):
        t = i/12
        start = stem[2+int(5*t)]
        d = _dir(i*TURN + rand(-.14,.14))
        side = UP.cross(d)
        tip = start + d*((1.73-t*.9)*rand(.8,1.13)) + UP*rand(.81,1.18)
        elbow = start.lerp(tip,.65) + UP*.47 + side*rand(-.19,.19)
        _wood(g, [start,elbow,tip], [.072-t*.04,.039-t*.02,.009], 4)
        r = rand(.61,.79)*(1-.24*t)
        _pad(g, tip, r, r*.83, True)
        _pad(g, elbow, r*.83, r*.92, True)
        _pad(g, tip+side*r*.66-UP*r*.39, r*.68, r*.76, True)
    _pad(g, stem[-1], .64, .75, True)
