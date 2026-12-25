"""Frontier ground layer. All profiles use Z-up metres and solid, closed facets."""
from math import cos, sin, tau
from mathutils import Vector


UP = Vector((0, 0, 1))
ORIGIN = Vector((0, 0, 0))
WHORL = 2.39996323


def _dir(a):
    return Vector((cos(a), sin(a), 0))


def _size(g, start, metres):
    """Keep the soil line at zero even for sloping roots and twisted blades."""
    points = g.vertices[start:]
    ground = min(p[2] for p in points)
    factor = metres / (max(p[2] for p in points) - ground)
    g.vertices[start:] = [(x*factor, y*factor, (z-ground)*factor) for x, y, z in points]


def _shaft(g, nodes, sides=4, tone=.8, slot=0, grain=0):
    """Tapered path with parallel-transported cross sections and longitudinal grain."""
    tangents = [(q[0]-p[0]).normalized() for p, q in zip(nodes, nodes[1:])]
    axis = tangents[0].orthogonal().normalized()
    previous = None
    for level, (pos, radius) in enumerate(nodes):
        tangent = (tangents[max(0, level-1)] + tangents[min(level, len(tangents)-1)]).normalized()
        second = tangent.cross(axis).normalized()
        axis = second.cross(tangent)
        row = []
        for i in range(sides):
            angle = tau*i/sides
            width = radius*(1+grain*cos(3*angle+level*.51))
            row.append(g.vertex(pos+(axis*cos(angle)+second*sin(angle))*width))
        if previous is None:
            g.face(slot, *reversed(row), shade=tone*.53)
        else:
            for i in range(sides):
                stripe = .7+.35*level/(len(nodes)-1)+grain*cos(3*i)
                g.face(slot, previous[i-1], previous[i], row[i], row[i-1], shade=tone*stripe)
        previous = row
    g.face(slot, *row, shade=tone*1.15)


def _blade(g, foot, end, spread, bow, tone, slot=0, curved=False):
    """A triangular keel, two tapered ends and a shaded, closed underside."""
    start, tip = g.vertex(foot), g.vertex(end)
    spine = (end-foot).cross(spread).normalized()*spread.length*.39
    previous = None
    cuts = ((.34, .94), (.7, .69)) if curved else ((.48, 1),)
    for t, width in cuts:
        p = foot.lerp(end, t)+bow*(4*t*(1-t))
        row = [g.vertex(p+v*width) for v in (spread, spine, -spread)]
        for i, light in enumerate((.52, .94, .72)):
            if previous is None:
                g.face(slot, start, row[i], row[i-1], shade=tone*light)
            else:
                g.face(slot, previous[i-1], previous[i], row[i], row[i-1], shade=tone*(light+.13))
        previous = row
    for i, light in enumerate((.65, 1.22, 1.01)):
        g.face(slot, row[i-1], row[i], tip, shade=tone*light)


def _wood(g, leaning):
    first = len(g.vertices)
    rnd = g.rng.uniform
    # Worn trunks: a split lightning scar versus a leaning riverbank veteran.
    spine = ([(0, 0, 0), (.19, -.04, .67), (-.18, -.12, 1.51), (-.11, .13, 2.38),
              (.54, .29, 3.06), (1.45, .16, 3.35), (2.12, .28, 4.12), (2.01, .5, 5.19),
              (2.42, .61, 5.78)] if leaning else
             [(0, 0, 0), (-.18, .07, .81), (.17, .18, 1.64), (.12, -.11, 2.48),
              (-.34, -.19, 3.12), (-.38, .08, 3.97), (.04, .14, 4.8), (.23, .04, 5.33),
              (.19, -.08, 5.74)])
    p = list(map(Vector, spine))
    _shaft(g, list(zip(p, [.53, .36, .34, .255, .29, .21, .17, .121, .067])), 9, .92, grain=.19)
    for i in range(7):
        d = _dir(WHORL*i)
        s = UP.cross(d)
        a = p[0].lerp(p[1], .9)
        knee = d*rnd(.54, .86)+UP*(rnd(.45, .87) if leaning else rnd(.19, .39))
        ankle = d*rnd(.89, 1.26)+s*.23+UP*.11
        _shaft(g, [(a, .197), (knee, .149), (ankle, .105), (ankle+d*.42-s*.11-UP*.055, .03)], 5, .76)
    for i in range(6):
        d = _dir(WHORL*i+.2)
        s = UP.cross(d)
        top = p[i+1].lerp(p[i+2], .67)
        scale = rnd(.77, 1.18)*(.69 if i == 5 else 1)
        # Older arms sag before turning up into thinner broken forks.
        joint = top+(d*.74+s*.19+UP*rnd(.03,.51))*scale
        fork = joint+(d*.46-s*.38+UP*(.32 if not leaning else -.29))*scale
        wrist = fork+(d*.53+s*.13+UP*rnd(.31,.67))*scale
        point = wrist+(d*.19-s*.21+UP*(.38 if i%2 else -.24))*scale
        _shaft(g, [(top, .148), (joint, .122), (fork, .093), (wrist, .049), (point, .012)], 5, .97, grain=.14)
        for j, root in enumerate((joint, fork)):
            offset = s*(.57 if j else -.44)
            mid = root+offset+UP*rnd(.14,.47)
            end = mid+offset*.36+d*.32+UP*(.53 if j else -.14)
            _shaft(g, [(root,.069), (mid,.048), (end,.011)], 4, .94)
        _shaft(g, [(wrist,.03), (wrist+UP*.37+s*.25,.005)], 3, 1.11)
    # Nested knots with dark hollows interrupt the lit bark.
    for i in (2, 4, 5):
        outward = _dir(i*1.73)
        base = p[i]+outward*(.27 if i == 2 else .2)
        _shaft(g, [(base,.18), (base+outward*.143,.138)], 7, .92, grain=.17)
        _shaft(g, [(base+outward*.133,.091), (base+outward*.151,.092)], 6, .35)
    for i in range(3):
        d = _dir(i*tau/3)
        _shaft(g, [(p[-1]+d*.047, .035), (p[-1]+d*.12+UP*rnd(.1,.32), .004)], 3, 1.13)
    _size(g, first, 6)


def snag(g):
    _wood(g, False)


def swamp(g):
    _wood(g, True)


def _wetland(g, club):
    first = len(g.vertices)
    rnd = g.rng.uniform
    for i in range(4):
        d = _dir(i*WHORL)
        s = UP.cross(d)
        base = d*(.08+i*.087)
        stem = base + d*rnd(.02,.25) + s*rnd(-.19,.25) + UP*rnd(.96,1.52)
        axis = (UP+d*.17-s*.1).normalized()
        _shaft(g, [(base,.019), (base.lerp(stem,.47)+s*.125,.016), (stem,.012)], tone=.92)
        if club:
            profile = [(0,.02),(.034,.059),(.246,.055),(.272,.017),(.363,.006)]
            _shaft(g, [(stem+axis*t,r) for t,r in profile], 6, .96, 1)
        else:
            _shaft(g, [(stem,.013), (stem+axis*.39,.006)], 3, 1.03, 1)
            for j in range(9):
                v = _dir(j*WHORL+i)
                origin = stem+axis*(.034*j)
                _blade(g, origin, origin+axis*.164+v*(.135-.012*j), UP.cross(v)*.033,
                       axis*.018-v*.026, .87+.05*j, 1)
        for j in range(9):
            v = _dir(j*WHORL+i*.82)
            reach = rnd(.19,.62)
            tip = base+v*reach+UP*(1.55-reach*1.62)*rnd(.65,1.09)
            _blade(g, base, tip, UP.cross(v)*rnd(.038,.062), UP*.18-v*.114+s*.055,
                   rnd(.71,1.16), curved=True)
    _size(g, first, 1.8)


def reeds(g):
    _wetland(g, False)


def cattail(g):
    _wetland(g, True)


def _toadstools(g, magic):
    first = len(g.vertices)
    rnd = g.rng.uniform
    for i, size in enumerate((1, .71, .58, .36, .47, .28)):
        d = _dir(i*WHORL)
        root = d*(0 if i==0 else rnd(.39,.73))
        tall = .72 if magic else .55
        neck = root+(d*.12+UP*tall)*size
        _shaft(g, [(root,.119*size), (root.lerp(neck,.31)-d*.056*size,.076*size),
                   (root.lerp(neck,.77)-d*.041*size,.051*size), (neck,.092*size)], 5, .83)
        # Raised scalloped lips, alternating dark gills and a gently tilted apex.
        span = (.327 if magic else .53)*size
        profile = [(1,-.068),(.92,.032),(.59,.238 if magic else .159),(.26,.316 if magic else .203)]
        count = 10 if i<2 else 7
        start = g.vertex(neck-UP*.029*size)
        previous = None
        for k, (radius,h) in enumerate(profile):
            row = []
            for j in range(count):
                v = _dir(tau*j/count)
                lift = h + (.034*sin(tau*j*3/count)-.09*d.dot(v))*radius
                row.append(g.vertex(neck+v*radius*span+UP*lift*size+d*h*.25*size))
            for j in range(count):
                if previous is None:
                    g.face(1, start, row[j], row[j-1], shade=.46+.23*(j%2))
                else:
                    shade = (0,1.29,.87,1.07)[k] + rnd(-.09,.04)
                    g.face(1, previous[j-1], previous[j], row[j], row[j-1], shade=shade)
            previous = row
        apex = g.vertex(neck+(UP*(.38 if magic else .215)+d*.091)*size)
        for j in range(count):
            g.face(1, row[j-1], row[j], apex, shade=1.26)
    _size(g, first, 2 if magic else .5)


def glow(g):
    _toadstools(g, True)


def mushroom(g):
    _toadstools(g, False)


def shrub(g):
    first = len(g.vertices)
    rnd = g.rng.uniform
    low = g.rng.random()<.5
    for i in range(8):
        a = WHORL*i+rnd(-.2,.2)
        d = _dir(a)
        reach = (.92 if low else .49)*rnd(.67,1.09) if i else .09
        top = d*reach+UP*(1-reach*.52)*rnd(.84,1.15)
        split = top*.49+UP.cross(d)*.11
        _shaft(g, [(ORIGIN,.04),(split,.032),(top,.009)], 3, .46)
        for j in range(14):
            t = (j+.5)/14
            origin = split.lerp(top,t)
            v = _dir(a+WHORL*j)
            span = rnd(.225,.384)*(1-.32*t)
            tip = origin+v*span+UP*(.04+t*(.07 if low else .16))
            _blade(g,origin,tip,UP.cross(v)*span*(.41 if low else .31),
                   UP*.071,.66+.41*t+rnd(-.093,.14))
    _size(g,first,1)


def fern(g):
    first = len(g.vertices)
    rnd = g.rng.uniform
    for i in range(7):
        d = _dir(WHORL*i+rnd(-.21,.21))
        side = UP.cross(d)
        reach = .41+.107*i
        height = 1.28-.7*reach
        bend = rnd(-.23,.23)
        # Each pair of pinnae grows from the same curved rachis.
        nodes = [d*(reach*t)+side*bend*t*t+UP*height*(2.15*t-1.42*t*t) for t in (0,.27,.54,.79,1)]
        _shaft(g,list(zip(nodes,(.022,.02,.017,.013,.004))),3,.9)
        for j in range(8):
            for sign in (-1,1):
                u = .81+.395*j+.07*sign
                k = int(u)
                root = nodes[k].lerp(nodes[k+1],u-k)
                front = (nodes[k+1]-nodes[k]).normalized()
                length = (.108+.112*sin((j+2)*tau/19))*(1-.043*j)
                tip = root + side*sign*length+front*(.095+.007*j)+UP*.036
                _blade(g,root,tip,UP.cross(tip-root).normalized()*(.049-.003*j),
                       UP*.033,.71+.055*j+rnd(-.04,.12))
    _size(g, first, 1)


def flowers(g):
    first = len(g.vertices)
    rnd = g.rng.uniform
    for i in range(5):
        d = _dir(WHORL*i)
        root = d*(.086*i)
        top = root+d*.087+UP*(1.04-.105*i)
        _shaft(g,[(root,.017),(root.lerp(top,.56)+d*.026,.012),(top,.004)],3,.91)
        for j in range(5):
            v = _dir(i+j*WHORL)
            base = root.lerp(top,.064*j)
            _blade(g,base,base+v*.193+UP*.173,UP.cross(v)*.058,UP*.037,rnd(.67,1.02))
        # Spiralling cupped blooms narrow toward the tip of each violet spire.
        for j in range(5):
            v = _dir(i+WHORL*j)
            stem = root.lerp(top, .55+.106*j)+d*.026*(1-j/5)
            length = .137-.012*j
            for n in range(4):
                side = _dir(tau*n/4+i)
                tip = stem+length*(v*.57+side*.61+UP*.86)
                _blade(g, stem, tip, UP.cross(side)*length*.29, -UP*length*.17,
                       rnd(.86,1.1)+.036*j, slot=1)
    _size(g,first,1)


def grass(g):
    first = len(g.vertices)
    rnd = g.rng.uniform
    for i in range(52):
        d = _dir(i*WHORL)
        bend = rnd(.11,.49)
        foot = d*rnd(.02,.44)
        tip = foot+d*bend+UP*(1.11-bend)*rnd(.55,1.13)+Vector((.12,-.07,0))
        _blade(g, foot, tip, UP.cross(d)*rnd(.023,.055),
               UP*.104-d*.051, rnd(.71,1.14), curved=True)
    _size(g,first,1)
