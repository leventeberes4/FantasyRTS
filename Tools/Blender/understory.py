"""Rooted deadwood, rushes, fungi and woodland herbs for the Frontier mesh builder."""
from math import cos, sin, tau
from mathutils import Vector


Z = Vector((0, 0, 1))
TURN = 2.39996323


def _out(angle):
    return Vector((cos(angle), sin(angle), 0))


def _stem(g, path, radii, sides, slot=0):
    """Keep the same bark facets through bends, including tapered root knees."""
    side = (path[1] - path[0]).orthogonal().normalized()
    previous = None
    for k, (p, r) in enumerate(zip(path, radii)):
        axis = (path[min(k+1, len(path)-1)] - path[max(k-1, 0)]).normalized()
        second = axis.cross(side).normalized()
        side = second.cross(axis)
        row = [g.vertex(p+r*(side*cos(i*tau/sides)+second*sin(i*tau/sides)))
               for i in range(sides)]
        if previous is not None:
            for i in range(sides):
                g.face(slot, previous[i-1], previous[i], row[i], row[i-1])
        previous = row
    g.face(slot, *previous)


def _deadwood(g, bowed):
    rand = g.rng.uniform
    if bowed:
        path = [(0, 0, 0), (.1, 0, 1), (-.43, .22, 2.7), (.15, .35, 4.1),
                (1.09, .12, 4.8), (2.12, .31, 5.2), (2.43, .12, 6)]
    else:
        path = [(0, 0, 0), (.05, 0, .73), (-.12, .16, 2.5), (.31, .12, 3.8),
                (.39, 0, 4.86), (.28, .12, 5.6), (.42, .05, 6)]
    path = list(map(Vector, path))
    _stem(g, path, [.44, .31, .24, .20, .15, .09, .036], 8)
    for i in range(7):
        direction = _out(i*TURN)
        base = path[0].lerp(path[1], rand(.5, .99))
        elbow = direction*rand(.58, .92) + Z*(rand(.45, .73) if bowed else rand(.14, .29))
        _stem(g, [base, elbow, direction*rand(1.05, 1.53)+Z*.04], [.21, .12, .035], 5)
    for i in range(8):
        j = i//2+1
        base = path[j].lerp(path[j+1], rand(.15, .85))
        direction = _out(i*TURN+.53)
        side = Z.cross(direction)
        length = rand(.83, 1.44)*(1-i*.055)
        fork = base+length*(direction+Z*rand(.18, .64))
        elbow = fork+length*(direction*.41+side*.31+Z*rand(.26, .68))
        tip = elbow+(direction*.16+Z*(-.8 if bowed else .52))*length
        _stem(g, [base, fork, elbow, tip], [.13*length, .085, .047, .009], 5)
        spur = fork+(direction*.34-side*.52+Z*.45)*length
        _stem(g, [fork, spur, spur+(Z*.37-side*.1)*length], [.063, .034, .008], 4)
        if i%2 == 0:
            g.taper(elbow, elbow+side*.53+Z*.17, .044, .008, 4)


def snag(g):
    _deadwood(g, False)


def swamp(g):
    _deadwood(g, True)


def _leaf(g, base, mid, tip, half, slot=0):
    # Fold along a raised midrib so highlights survive at the strategy camera.
    n = (tip-base).cross(half).normalized()
    a, b, c, d, e = (g.vertex(p) for p in (base, mid-half, mid+n*half.length*.36, mid+half, tip))
    g.face(slot, a, b, c)
    g.face(slot, a, c, d)
    g.face(slot, b, e, c)
    g.face(slot, c, e, d)


def _rushes(g, cylindrical):
    rand = g.rng.uniform
    for i in range(5 if not cylindrical else 3):
        d = _out(i*TURN)
        root = d*(.08+i*.087)
        height = 1.8 if i == 0 else rand(1.18, 1.72)
        head = root+d*rand(.065, .24)+Z*(height-.34)
        axis = (head-root).normalized()
        g.taper(root, head+axis*.02, .024, .012, 4)
        if cylindrical:
            _stem(g, [head+axis*t for t in (0, .036, .255, .29, .34)],
                  [.032, .065, .062, .018, .006], 6, 1)
        else:
            # Tapered feathery seed head.
            _stem(g, [head, head+axis*.14, head+axis*.34], [.026, .067, .009], 4, 1)
            for j in range(4):
                side = _out(j*TURN)
                g.taper(head+axis*.06, head+axis*.22+side*.11, .037, .008, 3, 1)
        for j in range(7):
            v = _out(i+j*TURN)
            reach = rand(.17, .56)
            h = height*rand(.39, .87)
            _leaf(g, root, root+v*reach*.33+Z*h*.69,
                  root+v*reach+Z*h, Z.cross(v)*rand(.036, .064))


def reeds(g):
    _rushes(g, False)


def cattail(g):
    _rushes(g, True)


def _fungi(g, luminous):
    rand = g.rng.uniform
    for i, size in enumerate((1, .77, .43, .62, .32)):
        scale = 2 if luminous else .5
        h = scale*size
        d = _out(i*TURN)
        foot = d*scale*(0 if i == 0 else rand(.29, .55))
        neck = foot+h*(d*.14+Z*(.56 if luminous else .68))
        _stem(g, [foot, foot.lerp(neck, .51)-d*h*.076, neck], [.084*h, .058*h, .075*h], 5)
        # A scalloped lip over a shadowed underside, then the domed crown.
        n = 8 if i < 3 else 6
        radius = h*(.26 if luminous else .49)
        center = g.vertex(neck-Z*.025*h)
        apex = g.vertex(foot+d*h*.19+Z*h)
        rings = []
        for width, rise in ((1, -.06), (.93, .12), (.55, .63)):
            ring = []
            for j in range(n):
                v = _out(tau*j/n)
                wave = .046*sin(j*tau*3/n) - .064*v.dot(d)
                p = neck+v*radius*width+Z*((h+foot.z-neck.z)*rise+wave*h*width)
                ring.append(g.vertex(p))
            rings.append(ring)
        lip, rim, dome = rings
        for j in range(n):
            g.face(1, center, lip[j], lip[j-1], shade=.46)
            g.face(1, lip[j-1], lip[j], rim[j], rim[j-1], shade=1.2)
            g.face(1, rim[j-1], rim[j], dome[j], dome[j-1])
            g.face(1, dome[j-1], dome[j], apex)


def glow(g):
    _fungi(g, True)


def mushroom(g):
    _fungi(g, False)


def shrub(g):
    rand = g.rng.uniform
    for i in range(9):
        d = _out(i*TURN)
        radius = rand(.3, .56) if i else 0
        p = d*radius+Z*(.76-.65*radius+rand(-.08, .08))
        g.taper(Z*.01, p, .046, .014, 4)
        g.blob(p, (.37, .31, .29), sides=6, rings=2, slot=0, rough=.23)
        for j in range(4):
            v = _out(i+j*TURN)
            _leaf(g, p, p+v*.22+Z*.17, p+v*.39+Z*rand(.16, .29), Z.cross(v)*.085)


def fern(g):
    rand = g.rng.uniform
    for i in range(8):
        d = _out(i*TURN)
        side = Z.cross(d)
        length = rand(.53, .95)
        height = 1.34-.51*length
        def stalk(t):
            return d*length*t+Z*height*(2.08*t-1.23*t*t)
        _stem(g, [stalk(t) for t in (0, .35, .68, 1)], [.024, .021, .016, .006], 3)
        for j in range(6):
            t = .19+.135*j
            for sign in (-1, 1):
                base = stalk(t+.025*sign)
                tip = base+(d*.12+side*.22*sign)*(1-.11*j)+Z*(.12-.025*j)
                half = Z.cross(tip-base).normalized()*(.049-.004*j)
                _leaf(g, base, base.lerp(tip, .54)+Z*.035, tip, half)


def flowers(g):
    rand = g.rng.uniform
    for i in range(6):
        d = _out(i*TURN)
        root = d*(i*.065)
        top = root+Z*rand(.53, .94)+d*.14
        g.taper(root, top, .017, .011, 3)
        for j in range(4):
            v = _out(j*TURN+i)
            base = root.lerp(top, .13*j)
            _leaf(g, base, base+v*.12+Z*.1, base+v*.2+Z*.15, Z.cross(v)*.05)
        for j in range(6):
            v = _out(tau*j/6+i)
            _leaf(g, top, top+v*.078+Z*.045, top+v*.134+Z*.054, Z.cross(v)*.051, 1)


def grass(g):
    rand = g.rng.uniform
    for i in range(47):
        d = _out(i*TURN)
        root = d*rand(.04, .46)
        reach = rand(.14, .42)
        h = rand(.45, 1.08)-reach*.45
        _leaf(g, root, root+Z*h*.66+d*reach*.26, root+Z*h+d*reach, Z.cross(d)*rand(.024, .054))
