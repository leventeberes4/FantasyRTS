"""Original swept broadleaf trees for the Frontier foliage library, in metres."""
from math import cos, sin, tau
from mathutils import Vector
from fronds import crown


Z = Vector((0, 0, 1))


def radial(angle):
    return Vector((cos(angle), sin(angle), 0))


def limb(g, nodes, thickness, sides=5, furrow=0, light=1):
    """Sweep a continuously fluted cross section around a bent centreline."""
    ridge = [g.rng.uniform(.91, 1.08) for _ in range(sides)]
    last = None
    axis = (nodes[1]-nodes[0]).normalized()
    u = axis.orthogonal().normalized()
    distance = 0
    for level, (base, radius) in enumerate(zip(nodes, thickness)):
        if level:
            distance += (base-nodes[level-1]).length
        tangent = (nodes[min(level+1,len(nodes)-1)]-nodes[max(level-1,0)]).normalized()
        u = axis.rotation_difference(tangent) @ u
        axis = tangent
        v = axis.cross(u)
        row = []
        tones = []
        for i in range(sides):
            angle = i*tau/sides + .31*distance
            n = u*cos(angle)+v*sin(angle)
            flute = (1 if i%2 else -1)*furrow
            position = base+n*(radius*ridge[i]*(1+flute))
            position.z = max(0,position.z)
            row.append(g.vertex(position))
            tones.append((.88+flute+.24*n.z)*light)
        if last is None:
            g.face(0,*reversed(row),shade=.52)
        else:
            for i in range(sides):
                g.face(0,last[i-1],last[i],row[i],row[i-1],shade=tones[i])
        last = row
    g.face(0,*last,shade=1.1)


def bole(g, sections, feet, old=False, light=1):
    spine = [Vector(s[:3]) for s in sections]
    widths = [s[3] for s in sections]
    limb(g,spine,widths,18 if old else 10,.23 if old else .11,light)
    rand = g.rng.uniform
    foot = widths[0]
    for i in range(feet):
        direction = radial(tau*(i+rand(-.15,.15))/feet)
        curve = Z.cross(direction)*rand(-.65,.65)
        # Roots begin high on the bark and twist over a knee into the soil.
        upper = spine[2]+(direction*.53-curve*.8)*widths[2]
        shoulder = spine[1]+(direction*.88-curve*.52)*widths[1]
        knee = (direction*1.14+Z*rand(.29,.64))*foot
        knuckle = (direction*1.68+curve+Z*.19)*foot
        toe = (direction*rand(2.1,2.95)+curve*.61+Z*.04)*foot
        limb(g,[upper,shoulder,knee,knuckle,toe],
             [foot*f for f in (.15,.38,.31,.16,.03)],8 if old else 5,.18,light)
        if old:
            far = toe+Z.cross(direction)*rand(.55,1.15)
            limb(g,[knee,knuckle.lerp(far,.48)+Z*.13,far],[.24,.15,.035],5,.12)
            # Raised cap along the root, kept inside the bark material.
            limb(g,[shoulder+Z*.31,knee+Z*.41,knuckle+Z*.17],
                 [.09,.14,.044],5,.04,1.34)
    return spine


def fan(g, joint, head, radius, depth, width, count, pendulous=False, light=1):
    """Fork one main scaffold into an uneven tier of terminal leaf masses."""
    rand = g.rng.uniform
    out = head-joint
    side = Z.cross(out).normalized()
    across = side.cross(Z)
    bias = rand(-.37,.37)
    heel = joint+out*.28+side*(bias*radius)-Z*(depth*.28)
    arch = joint+out*.62-side*(bias*radius*.6)+Z*(depth*.22)
    neck = head-Z*(depth*.27)
    limb(g,[joint,heel,arch,neck],[width,width*.82,width*.55,width*.2],
         8 if width>.23 else 5,.12,light)
    crown(g,head,radius,depth)
    # Alternate the forks and vary their heights independently of the trunk.
    # One low skirt for each tier, then fill the back towards the centre.
    for j in range(count-1):
        lateral,reach,rise,scale = (
            ( .94, .08,-.32,.81),
            (-.81, .39,-.59,.66),
            (-.26,-.97, .21,.83),
            ( .36, .86,-.65,.53),
        )[j]
        end = head + (side*lateral+across*reach)*radius*rand(.9,1.12)
        end += Z*depth*(rise+rand(-.23,.23))
        takeoff = heel if j==2 else arch
        fork = takeoff.lerp(end,.53)+side*(lateral*radius*.27)
        fork += Z*depth*(.72 if pendulous else -.16)
        if pendulous:
            end -= Z*depth*.44
        limb(g,[takeoff,fork,end],[width*.49,width*.29,width*.089],4,light=light)
        crown(g,end,radius*scale,depth*scale*rand(.84,1.11))


def oak(g):
    # A forked windward crown and a more upright, open-grown oak.
    forked = g.rng.random()<.5
    lean = -.56 if forked else .28
    p = bole(g,[(0,0,0,.49),(.06,-.07,.62,.34),(.21,.02,1.38,.26),
                (lean*.3,.16,2.09,.24),(lean,.22,2.89,.19),
                (lean*1.35,-.04,3.83,.14)],6)
    phase = g.rng.uniform(0,tau)
    for j,(reach,z,radius) in enumerate(((2.02,3.72,.92),(1.72,4.35,1.12),
                                         (2.24,3.55,.91),(1.63,4.92,1.02))):
        angle = phase+j*1.54+g.rng.uniform(-.24,.24)
        head = radial(angle)*reach+Z*(z+g.rng.uniform(-.2,.2))
        fan(g,p[2+j%3],head,radius,radius*.87,.158,4)
    other = Vector((1.22 if forked else -.62,-.52,5.63))
    fan(g,p[3],other,1.02,.92,.17,3)
    fan(g,p[5],Vector((lean*1.95,.34,6.04)),1.12,.96,.13,3)


def birch(g):
    # Separate pale leaders with drooping skirts leave the fork exposed.
    p = bole(g,[(0,0,0,.25),(-.08,.04,.57,.17),(-.12,.05,1.34,.14),
                (.12,.05,2.46,.11),(.34,-.16,3.53,.095),
                (.61,.04,4.32,.071),(.59,.22,5.29,.049)],4,light=1.42)
    twin = [p[2], Vector((-.59,.11,2.24)), Vector((-.78,-.19,3.33)),
            Vector((-1.06,-.22,4.64))]
    limb(g,twin,[.095,.085,.068,.04],6,light=1.42)
    for joint,tip,r in (
        (p[3], (1.29,-.74,3.50),.61), (p[4], (1.07,1.09,4.65),.74),
        (p[5], ( .68,-.84,5.44),.71), (p[6], (.38,.26,6.12),.76),
        (twin[1],(-1.32,.77,3.62),.65), (twin[2],(-1.25,-1.0,4.64),.67),
        (twin[3],(-.96,.29,5.63),.65)):
        fan(g,joint,Vector(tip),r,r*1.08,.054,3,True,1.42)


def ancient(g):
    p = bole(g,[(0,0,0,1.46),(-.34,.09,1.12,1.1),(-1.08,.4,2.74,.94),
                (-.96,.49,3.94,.76),(-.22,.19,4.98,.70),(.88,-.41,6.08,.63),
                (1.46,-.65,7.23,.51),(1.42,-.19,8.35,.42),
                (.97,.54,9.28,.32)],9,old=True)
    # Offset shelves around the bent trunk. The outer arms leave windows
    # below the high canopy and over the open side of the main fork.
    for level,tip,r in (
        (3,(-5.45,-1.52,7.32),1.69), (4,(-3.85,3.85,8.74),1.87),
        (4,(.29,4.74,9.55),2.02), (5,(4.95,2.53,8.71),1.72),
        (6,(5.32,-1.85,9.34),1.85), (6,(2.75,-4.41,10.05),1.77),
        (5,(-2.01,-3.42,10.25),2.07), (7,(-1.98,.38,11.67),2.31),
        (8,(1.92,.28,12.31),2.14)):
        fan(g,p[level],Vector(tip),r,r*.76,.52-.036*level,5 if level<6 else 4)


def moonwood(g):
    p = bole(g,[(0,0,0,.50),(.23,.05,.79,.38),(.54,.05,1.54,.28),
                (.25,-.11,2.46,.23),(-.61,.14,3.24,.16),(-.93,.44,4.14,.11)],6)
    for level,tip,r in (
        (2,(2.32,.84,3.77),.84),(3,(1.27,-1.65,4.32),.97),
        (3,(-1.05,-1.98,4.56),.91),(4,(-2.20,.69,4.65),.86),
        (4,(.54,1.53,5.28),1.04),(5,(-.84,.39,6.26),1.06)):
        fan(g,p[level],Vector(tip),r,r*.69,.21-level*.018,3 if level<4 else 4)


def spire(g):
    # A bowed silhouette with a crown that curls back over its roots.
    hand = 1 if g.rng.random()<.8 else -1
    p = bole(g,[(0,0,0,.41),(-.12*hand,.01,.77,.27),(-.55*hand,.21,1.86,.24),
                (-.67*hand,.27,3.08,.20),(-.37*hand,.26,4.09,.18),
                (.19*hand,.04,5.11,.16),(.61*hand,-.19,6.22,.136),
                (.78*hand,-.12,7.16,.11),(.55*hand,.08,8.13,.089)],5)
    for j in range(7):
        theta = j*2.19+g.rng.uniform(-.31,.31)
        tip = radial(theta)*(1.36-.064*j)+Z*(4.03+j*.82)
        tip.x += hand*(.47*sin(j*.91-1.42))
        fan(g,p[2+j],tip,.84,.83,.112-j*.009,3)
    fan(g,p[8],Vector((-.38*hand,.32,10.08)),.84,.91,.085,3)
