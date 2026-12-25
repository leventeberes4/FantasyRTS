using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace FantasyRTS.Simulation
{
    public enum Kind
    {
        None, Hero, Human, Orc, Archer, Mage, Reaver, Dragon, Valkyrie,
        Barracks, Tower, Aerie, Mine, Shrine, Treasury, Reservoir, Converter
    }
    public enum Verb { Move, Attack, Build, Once, Repeat, Stop, Raise, Salvage, Toggle, Burn, Zone, StartMatch, Loaded, Deploy, Promote, Arrange, MapFailed }

    [Serializable]
    public sealed class BuildPlan
    {
        public Kind kind;
        public float x,z;
        public int siteId;
        public Vector3 Pos => new Vector3(x,0,z);
        // Transient route bookkeeping belongs to the host only.
        [NonSerialized] internal int retryAt, expireAt;
    }

    [Serializable]
    public struct BattleOrder
    {
        public int mapVersion,mapSeed;
        public uint mapFingerprint;
        public StartZone zone;
        public int zoneOwner;
        public int[] ids;
        public int[] stroke;
        public int target;
        public float x,z;
        public Kind kind;
        public Verb verb;
    }

    [Serializable]
    public sealed class ArmyPiece
    {
        public int id, owner, hp, work, train, cooldown, spell, target, shot, victim, registryId;
        public Kind kind, product, repeatKind;
        public List<BuildPlan> builds = new List<BuildPlan>();
        public List<Kind> queue = new List<Kind>();
        public float x,z,dx,dz;
        public bool repeat, moving, paused;
        public Vector3 Pos => new Vector3(x,0,z);
        public bool Air => kind == Kind.Dragon || kind == Kind.Valkyrie;
        public bool Building => kind >= Kind.Barracks;
        public int Max => FrontierBattle.Health[(int)kind];
    }

    [Serializable]
    public sealed class BattleState
    {
        public Deployment deployment;
        public bool pregame;
        public int seed, tick, winner;
        public int[] gold = {0,380,380}, essence = {0,100,100};
        public List<ArmyPiece> pieces = new List<ArmyPiece>();
        public List<Wildfire> fires = new List<Wildfire>();
        public List<int> burnCells = new List<int>();
        public ArmyPiece Find(int id) => pieces.Find(a => a.id == id);
        public int Cap(int p,bool goldResource)
        {
            int cap = goldResource ? 450 : 200;
            Kind store = goldResource ? Kind.Treasury : Kind.Reservoir;
            foreach (var b in pieces)
                if (b.owner == p && b.kind == store && b.hp > 0 && b.work == 0) cap += 300;
            return cap;
        }
    }

    public sealed class FrontierBattle
    {
        public static readonly int[] Health = {0,500,90,145,60,55,65,260,150,360,290,320,220,220,250,250,240};
        public static readonly int[] Gold = {0,0,35,55,45,65,70,165,95,95,115,150,55,55,70,70,85};
        public static readonly int[] Essence = {0,0,0,5,0,20,25,70,40,0,10,30,0,0,0,0,10};
        static readonly int[] Damage = {0,28,16,24,13,23,11,34,26};
        static readonly int[] Range = {0,3,2,2,16,14,12,13,3};
        public readonly BattleState state;
        public readonly FrontierMap map;
        readonly UnitRegistry units;
        readonly MoveCommandQueue commands;
        public const int QueueLimit = 32;
        const float BuildReach = 6f;
        static readonly ConditionalWeakTable<NavigationGrid,GridPathfinder> accessChecks = new();
        int nextId;
        readonly Vector3 botHome;
        public bool NavigationChanged { get; set; }
        public Func<int,ArmyPiece,bool> HasSight;
        public static bool Produces(Kind factory,Kind k) =>
            factory == Kind.Barracks && (k == Kind.Human || k == Kind.Orc || k == Kind.Archer) ||
            factory == Kind.Tower && (k == Kind.Mage || k == Kind.Reaver) ||
            factory == Kind.Aerie && (k == Kind.Dragon || k == Kind.Valkyrie);
        public static int Duration(Kind k) => k == Kind.Dragon ? 240 : k >= Kind.Mage ? 140 : 90;

        public FrontierBattle(int seed,UnitRegistry registry, MoveCommandQueue queue)
            : this(seed,registry,queue,new FrontierMap(seed),new Vector3(-72,0,0),new Vector3(72,0,0)) {}

        public FrontierBattle(int seed,UnitRegistry registry,MoveCommandQueue queue,FrontierMap terrain,Vector3 first,Vector3 second)
        {
            state = new BattleState {seed=seed};
            units = registry;
            commands = queue;
            map = terrain;
            botHome=second;
            Spawn(1,Kind.Hero,first);
            Spawn(2,Kind.Hero,second);
        }

        ArmyPiece Spawn(int p,Kind k,Vector3 pos)
        {
            var a = new ArmyPiece {id=++nextId,owner=p,kind=k,hp=Health[(int)k],x=pos.X,z=pos.Z};
            state.pieces.Add(a);
            if (a.Building)
            {
                a.work = 60;
                map.Block(pos,2.4f,true);
                NavigationChanged = true;
            }
            else Register(a);
            return a;
        }

        void Register(ArmyPiece a)
        {
            if (!a.Air) a.registryId = units.Register(a.owner,a.Pos,a.hp,a.Max,6f);
        }

        bool Pay(int p,Kind k)
        {
            int i = (int)k;
            if (state.gold[p]<Gold[i] || state.essence[p]<Essence[i]) return false;
            state.gold[p]-=Gold[i];
            state.essence[p]-=Essence[i];
            return true;
        }

        void Refund(int p,Kind kind)
        {
            state.gold[p]=Math.Min(state.Cap(p,true),state.gold[p]+Gold[(int)kind]);
            state.essence[p]=Math.Min(state.Cap(p,false),state.essence[p]+Essence[(int)kind]);
        }

        // Shared by local previews and the authoritative server. A mine's
        // snapped point is returned even if the deposit is already taken.
        public static string ValidatePlacement(BattleState state,FrontierMap map,int player,
            ArmyPiece hero,Kind kind,ref Vector3 pos)
        {
            if (hero==null || hero.kind!=Kind.Hero || hero.hp<=0 || hero.owner!=player ||
                kind<Kind.Barracks || kind>Kind.Converter || state.winner!=0)
                return "Choose a hero and a building";
            if (!(Math.Abs(pos.X)<=98 && Math.Abs(pos.Z)<=98)) return "Outside the battlefield";
            pos.Y=0;
            bool onVein=false;
            foreach (var site in map.sites)
            {
                if (site.kind!=Landmark.Vein) continue;
                float d=Vector3.Distance(pos,site.pos);
                if (kind!=Kind.Mine && d<7) return "Reserve veins for mines";
                if (kind!=Kind.Mine || d>=5) continue;
                pos=site.pos;
                onVein=true;
                break;
            }
            if (kind==Kind.Mine && !onVein) return "Place a mine on a gold vein";
            if (hero.builds.Count>=QueueLimit) return "Construction queue full";
            if (!map.Clear(pos,3)) return "Site blocked";
            foreach (var b in state.pieces)
            {
                if (b.hp<=0 || b.Air) continue;
                if (b!=hero && Vector3.Distance(b.Pos,pos)<(b.Building ? 7 : 4)) return "Site occupied";
                foreach (var plan in b.builds)
                    if (Vector3.Distance(plan.Pos,pos)<7) return "Site already reserved";
            }
            if (state.gold[player]<Gold[(int)kind] || state.essence[player]<Essence[(int)kind])
                return "Insufficient resources";
            var paths=accessChecks.GetValue(map.grid,grid=>new GridPathfinder(grid));
            if (!paths.CanTraverse(hero.Pos,pos) && !paths.TryFindPath(hero.Pos,pos,out _))
                return "No route to this site";
            return "";
        }

        public string Order(int p,BattleOrder o)
        {
            if (state.winner != 0 || o.ids == null || o.ids.Length == 0 || o.ids.Length > 256 ||
                !(Math.Abs(o.x)<=98 && Math.Abs(o.z)<=98)) return "Invalid order";
            var a = state.Find(o.ids[0]);
            if (a == null || a.owner != p || a.hp <= 0 || a.work > 0) return "Select a ready unit";
            var pos = new Vector3(o.x,0,o.z);
            var victim = state.Find(o.target);
            switch (o.verb)
            {
                case Verb.Arrange:
                    var arrangement=DrawnArrangement.Plan(state,map,p,o.ids,o.stroke);
                    if(arrangement.error!="") return arrangement.error;
                    var groundIds=new List<int>();
                    var slots=new List<Vector3>();
                    for(int i=0;i<arrangement.members.Length;i++)
                    {
                        var member=arrangement.members[i];
                        if(member.Air) continue;
                        groundIds.Add(member.registryId);
                        slots.Add(arrangement.positions[i]);
                    }
                    if(groundIds.Count>0 && !commands.TrySubmit(new MoveCommand(p,groundIds,slots)))
                        return "Selection changed";
                    for(int i=0;i<arrangement.members.Length;i++)
                    {
                        var member=arrangement.members[i];
                        if(member.builds.Count>0) CancelBuilds(member,true);
                        member.target=0;
                        member.moving=true;
                        member.dx=arrangement.positions[i].X;
                        member.dz=arrangement.positions[i].Z;
                    }
                    break;
                case Verb.Move:
                case Verb.Attack:
                    if(o.verb==Verb.Move && o.ids.Length==1 && !a.Building &&
                        !DrawnArrangement.ResolveSingle(map,state,a,ref pos)) return "No reachable destination";
                    if (o.verb == Verb.Attack && (victim == null || victim.hp<=0 || victim.owner==p))
                        return "Choose an enemy";
                    var group = new List<int>();
                    foreach (int id in o.ids)
                    {
                        var u = state.Find(id);
                        if (u == null || u.hp<=0 || u.owner!=p || u.Building) continue;
                        if (o.verb == Verb.Attack && !CanHit(u,victim)) continue;
                        if (u.builds.Count>0) CancelBuilds(u);
                        u.target = o.verb == Verb.Attack ? victim.id : 0;
                        u.moving = u.target == 0;
                        u.dx = pos.X;
                        u.dz = pos.Z;
                        if (!u.Air && u.moving) group.Add(u.registryId);
                    }
                    if (group.Count>0) commands.TrySubmit(new MoveCommand(p,group,pos));
                    break;
                case Verb.Build:
                    string error=ValidatePlacement(state,map,p,a,o.kind,ref pos);
                    if (error.Length!=0) return error;
                    if (!Pay(p,o.kind)) return "Insufficient resources";
                    if (a.builds.Count==0) StopWalking(a);
                    a.builds.Add(new BuildPlan {kind=o.kind,x=pos.X,z=pos.Z});
                    break;
                case Verb.Once:
                case Verb.Repeat:
                    if (!Produces(a.kind,o.kind)) return "Wrong production building";
                    if (o.verb==Verb.Repeat)
                    {
                        a.repeat=a.repeatKind!=o.kind;
                        a.repeatKind=a.repeat ? o.kind : Kind.None;
                        // Keep any paid recruit. The new setting starts after
                        // that recruit and all explicitly queued orders.
                        if (a.train==0) StartNext(a);
                        break;
                    }
                    if (a.queue.Count+1>=QueueLimit) return "Training queue full";
                    if (!Pay(p,o.kind)) return "Insufficient resources";
                    a.queue.Add(o.kind);
                    if (a.train==0) StartNext(a);
                    break;
                case Verb.Stop:
                    if (a.builds.Count>0) CancelBuilds(a);
                    if (a.train>0) Refund(p,a.product);
                    foreach (var k in a.queue) Refund(p,k);
                    a.queue.Clear();
                    a.product = a.repeatKind = Kind.None;
                    a.repeat = false;
                    a.train = 0;
                    break;
                case Verb.Toggle:
                    if (a.kind != Kind.Converter) return "Select a converter";
                    a.paused = !a.paused;
                    break;
                case Verb.Burn:
                    return Wildfire.Cast(state,map,a,pos);
                case Verb.Raise:
                case Verb.Salvage:
                    if (a.kind!=Kind.Reaver || a.spell>0 || victim==null || victim.hp>0 ||
                        victim.Building || Vector3.Distance(a.Pos,victim.Pos)>14) return "Need a body within 14 metres";
                    if (o.verb == Verb.Raise)
                    {
                        if (victim.owner != p || state.essence[p]<20 || (!victim.Air && !Free(victim.Pos)))
                            return "Need a clear allied body and 20 essence";
                        state.essence[p]-=20;
                        victim.hp = victim.Max/2;
                        victim.work = victim.target = 0;
                        victim.moving = false;
                        Register(victim);
                    }
                    else
                    {
                        state.gold[p] = Math.Min(state.Cap(p,true),state.gold[p]+Gold[(int)victim.kind]/2);
                        state.pieces.Remove(victim);
                    }
                    a.spell=40;
                    break;
                default: return "Unknown command";
            }
            return "";
        }

        bool Free(Vector3 pos) => map.Clear(pos,1) && !state.pieces.Exists(b => b.hp>0 &&
            (Vector3.Distance(b.Pos,pos)<(b.Building ? 4 : 1.6f) ||
             b.builds.Count>0 && b.builds.Exists(plan => Vector3.Distance(plan.Pos,pos)<4)));

        void StopWalking(ArmyPiece hero)
        {
            hero.moving=false;
            hero.target=0;
            if (units.TryGet(hero.registryId,out var unit) && unit.Destination.HasValue)
                units.SetDestination(hero.registryId,null);
        }

        void CancelBuilds(ArmyPiece hero,bool moveQueued=false)
        {
            // An approach submitted by the previous simulation step may
            // still be waiting for MoveCommandQueue.ProcessTick.
            if (!moveQueued && hero.moving && units.TryGet(hero.registryId,out var unit) && !unit.Destination.HasValue)
                commands.TrySubmit(new MoveCommand(hero.owner,new[]{hero.registryId},hero.Pos));
            StopWalking(hero);
            foreach (var plan in hero.builds)
            {
                if (plan.siteId!=0)
                {
                    var site=state.Find(plan.siteId);
                    if (site==null || site.hp<=0 || site.work==0) continue;
                    map.Block(site.Pos,2.4f,false);
                    NavigationChanged=true;
                    state.pieces.Remove(site);
                }
                Refund(hero.owner,plan.kind);
            }
            hero.builds.Clear();
        }

        // Select an accessible point just outside the eventual footprint.
        // Check the near side first, then alternate clockwise and anticlockwise.
        bool Approach(ArmyPiece hero,BuildPlan plan,GridPathfinder paths)
        {
            var delta=hero.Pos-plan.Pos;
            double angle=Math.Atan2(delta.Z,delta.X);
            for (int i=0;i<16;i++)
            {
                double theta=angle+((i+1)/2)*(i%2==0 ? -1 : 1)*Math.PI/8;
                var point=plan.Pos+new Vector3((float)Math.Cos(theta),0,(float)Math.Sin(theta))*5.2f;
                if (!map.Clear(point,1) || !paths.CanTraverse(point,plan.Pos)) continue;
                if (state.pieces.Exists(b => b!=hero && !b.Air && b.hp>0 &&
                    Vector3.Distance(point,b.Pos)<(b.Building ? 4 : 1.3f))) continue;
                if (!paths.TryFindPath(hero.Pos,point,out _)) continue;
                hero.dx=point.X;
                hero.dz=point.Z;
                hero.moving=commands.TrySubmit(new MoveCommand(hero.owner,new[]{hero.registryId},point));
                return hero.moving;
            }
            return false;
        }

        void Construct(ArmyPiece hero)
        {
            var plan=hero.builds[0];
            if (plan.siteId!=0)
            {
                var active=state.Find(plan.siteId);
                if (active==null || active.hp<=0 || active.work==0) hero.builds.RemoveAt(0);
                return;
            }
            if (plan.expireAt==0) plan.expireAt=state.tick+1800;
            var paths=accessChecks.GetValue(map.grid,grid=>new GridPathfinder(grid));
            float distance=Vector3.Distance(hero.Pos,plan.Pos);
            if (distance>=4.5f && distance<=BuildReach && paths.CanTraverse(hero.Pos,plan.Pos))
            {
                StopWalking(hero);
                // Other armies can cross a reservation before construction.
                // Wait for passing troops, but a blocked order must not stall
                // the entire queue indefinitely.
                if (map.Clear(plan.Pos,3) && !state.pieces.Exists(b => !b.Air && b.hp>0 &&
                    Vector3.Distance(plan.Pos,b.Pos)<(b.Building ? 7 : 4)))
                {
                    plan.siteId=Spawn(hero.owner,plan.kind,plan.Pos).id;
                    return;
                }
                plan.expireAt=Math.Min(plan.expireAt,state.tick+100);
            }
            else if (!hero.moving && state.tick>=plan.retryAt)
            {
                plan.retryAt=state.tick+20;
                if (!Approach(hero,plan,paths)) plan.expireAt=Math.Min(plan.expireAt,state.tick+100);
            }
            if (state.tick<plan.expireAt) return;
            StopWalking(hero);
            hero.builds.RemoveAt(0);
            Refund(hero.owner,plan.kind);
        }

        void StartNext(ArmyPiece a)
        {
            if (a.queue.Count>0)
            {
                a.product=a.queue[0];
                a.queue.RemoveAt(0);
                a.train=Duration(a.product);
                return;
            }
            a.product=a.repeatKind;
            a.train=a.repeat && Pay(a.owner,a.repeatKind) ? Duration(a.product) : 0;
        }

        void Produce(ArmyPiece a)
        {
            if (a.work>0) { a.work--; return; }
            if (a.product==Kind.None) return;
            if (a.train==0)
            {
                if (!Pay(a.owner,a.product)) return;
                a.train=Duration(a.product);
            }
            if (a.train>1) { a.train--; return; }
            for (int i=0;i<32;i++)
            {
                float angle = (float)(i*Math.PI/8);
                var pos = a.Pos+new Vector3((float)Math.Cos(angle),0,(float)Math.Sin(angle))*(5+i/16*3);
                if (!Free(pos)) continue;
                Spawn(a.owner,a.product,pos);
                StartNext(a);
                break;
            }
        }

        void Economy(int p)
        {
            int cap = state.Cap(p,true);
            foreach (var b in state.pieces)
            {
                if (b.owner!=p || b.hp<=0 || b.work>0) continue;
                if (b.kind==Kind.Mine) state.gold[p]+=9;
                if (b.kind==Kind.Shrine) state.essence[p]+=5;
                if (b.kind==Kind.Converter && !b.paused && state.essence[p]>=5 && state.gold[p]+8<=cap)
                {
                    state.essence[p]-=5;
                    state.gold[p]+=8;
                }
            }
            state.gold[p]=Math.Min(cap,state.gold[p]);
            state.essence[p]=Math.Min(state.Cap(p,false),state.essence[p]);
        }

        static bool CanHit(ArmyPiece a,ArmyPiece b) => !b.Air || a.Air || Range[(int)a.kind]>3 || a.kind==Kind.Hero;
        static float Distance(ArmyPiece a,ArmyPiece b) => Vector3.Distance(a.Pos,b.Pos)-(b.Building ? 2.7f : 0);

        void Hit(ArmyPiece attacker,ArmyPiece victim,int damage)
        {
            victim.hp-=damage;
            if (attacker.kind==Kind.Mage || attacker.kind==Kind.Dragon)
                Wildfire.Ignite(state,map,victim.Pos);
            if (victim.hp>0) return;
            victim.work=victim.Building ? 0 : 500;
            if (victim.Building)
            {
                map.Block(victim.Pos,2.4f,false);
                NavigationChanged=true;
            }
            else if (!victim.Air) units.Remove(victim.registryId);
            if (victim.kind==Kind.Hero) state.winner=attacker.owner;
        }

        void Combat(ArmyPiece a)
        {
            if (a.spell>0) a.spell--;
            if (a.cooldown>0) a.cooldown--;
            var b = a.target==0 ? null : state.Find(a.target);
            if (b==null || b.hp<=0 || (HasSight!=null && !HasSight(a.owner,b))) { a.target=0; b=null; }
            int range = Range[(int)a.kind];
            if (b==null && !a.moving && state.tick%5==0)
            {
                float best = Math.Max(9,range);
                foreach (var other in state.pieces)
                {
                    if (other.owner==a.owner || other.hp<=0 || !CanHit(a,other)) continue;
                    float d = Distance(a,other);
                    if (d>best) continue;
                    best=d;
                    b=other;
                }
                if (b!=null) a.target=b.id;
            }
            if (b!=null)
            {
                if (Distance(a,b)<=range)
                {
                    if (!a.Air && units.TryGet(a.registryId,out var unit) && unit.Destination.HasValue)
                        units.SetDestination(a.registryId,null);
                    if (a.cooldown>0) return;
                    a.cooldown=20;
                    a.shot=state.tick;
                    a.victim=b.id;
                    Hit(a,b,Damage[(int)a.kind]);
                    if (a.kind==Kind.Mage || a.kind==Kind.Dragon)
                    {
                        foreach (var other in state.pieces)
                            if (other!=b && other.hp>0 && other.owner!=a.owner && Vector3.Distance(other.Pos,b.Pos)<=4)
                                Hit(a,other,Damage[(int)a.kind]/2);
                    }
                    return;
                }
                var aim = b.Pos;
                if (b.Building) aim += Vector3.Normalize(a.Pos-b.Pos)*3.6f;
                a.dx=aim.X;
                a.dz=aim.Z;
                if (!a.Air && (state.tick+a.id)%12==0 &&
                    (!units.TryGet(a.registryId,out var chasing) || !chasing.Destination.HasValue ||
                     Vector3.Distance(chasing.Destination.Value,aim)>1))
                    commands.TrySubmit(new MoveCommand(a.owner,new[]{a.registryId},aim));
            }
            if (a.Air && (a.moving || b!=null))
            {
                Vector3 delta=new Vector3(a.dx,0,a.dz)-a.Pos;
                if (delta.Length()<=.5f) { a.moving=false; return; }
                var next = a.Pos+Vector3.Normalize(delta)*.5f;
                a.x=next.X;
                a.z=next.Z;
            }
        }

        public void Step(bool solo)
        {
            if (state.winner!=0) return;
            state.tick++;
            if (Wildfire.Advance(state,map)) NavigationChanged=true;
            state.pieces.RemoveAll(a => a.hp<=0 && --a.work<=0);
            foreach (var a in state.pieces)
            {
                if (a.hp<=0 || a.Building || a.Air || !units.TryGet(a.registryId,out var u)) continue;
                a.x=u.Position.X;
                a.z=u.Position.Z;
                if (!u.Destination.HasValue) a.moving=false;
            }
            if (solo && state.tick%20==0) Bot();
            int count=state.pieces.Count;
            for (int i=0;i<count && state.winner==0;i++)
            {
                var a=state.pieces[i];
                if (a.hp<=0) continue;
                if (a.Building) Produce(a);
                else if (a.builds.Count>0) Construct(a);
                else Combat(a);
            }
            if (state.tick%20==0) { Economy(1); Economy(2); }
        }

        void Bot()
        {
            Kind[] plan = {Kind.Mine,Kind.Barracks,Kind.Shrine,Kind.Tower,Kind.Aerie};
            for (int i=0;i<plan.Length;i++)
            {
                if (state.pieces.Exists(a => a.owner==2 && a.kind==plan[i]) ||
                    state.Find(2).builds.Exists(order => order.kind==plan[i])) continue;
                bool BuildAt(Vector3 p)=>string.IsNullOrEmpty(Order(2,new BattleOrder
                    {ids=new[]{2},verb=Verb.Build,kind=plan[i],x=p.X,z=p.Z}));
                if(state.gold[2]<Gold[(int)plan[i]] || state.essence[2]<Essence[(int)plan[i]]) break;
                if(plan[i]==Kind.Mine)
                {
                    var veins=map.sites.FindAll(site=>site.kind==Landmark.Vein);
                    veins.Sort((a,b)=>Vector3.DistanceSquared(a.pos,botHome).CompareTo(Vector3.DistanceSquared(b.pos,botHome)));
                    foreach(var vein in veins) if(BuildAt(vein.pos)) break;
                }
                else
                {
                    bool found=false;
                    for(int radius=9;radius<=27 && !found;radius+=9)
                    for(int j=0;j<12 && !found;j++)
                    {
                        double angle=j*Math.PI/6;
                        found=BuildAt(botHome+new Vector3((float)Math.Cos(angle)*radius,0,(float)Math.Sin(angle)*radius));
                    }
                }
                break;
            }
            foreach (var a in state.pieces)
            {
                if (a.owner!=2 || a.hp<=0 || a.work>0 || a.kind==Kind.Hero) continue;
                if (a.Building && a.product==Kind.None)
                {
                    var k=a.kind==Kind.Barracks ? Kind.Orc : a.kind==Kind.Tower ? Kind.Mage : Kind.Valkyrie;
                    if (Produces(a.kind,k)) Order(2,new BattleOrder {ids=new[]{a.id},kind=k,verb=Verb.Repeat});
                }
                else if (!a.Building && state.tick>=1200 && a.target==0)
                    Order(2,new BattleOrder {ids=new[]{a.id},verb=Verb.Attack,target=1});
            }
        }
    }
}
