using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed partial class FrontierMap
    {
        long arrangementRevision=-1;
        SharedDestinationResolver arrangementResolver;
        internal bool CanArrange(Vector3 from,Vector3 to)
        {
            if(arrangementRevision!=grid.Revision)
            {
                var world=new NavigationWorld(grid);
                arrangementResolver=new SharedDestinationResolver(world,new SectorLayout(grid.Width,grid.Depth),
                    new[]{world.BuildProfileSnapshot(MovementProfile.DefaultLand.Id)});
                arrangementRevision=grid.Revision;
            }
            return arrangementResolver.CanReachExact(from,to);
        }
    }

    // Only the sampled curve crosses the wire. The host derives exact slots
    // using the same quantized points and clearance checks as the preview.
    public sealed class DrawnArrangement
    {
        public const int MaxPoints=128;
        public ArmyPiece[] members=Array.Empty<ArmyPiece>();
        public Vector3[] positions=Array.Empty<Vector3>();
        public bool[] invalid=Array.Empty<bool>();
        public Vector3[] requested=Array.Empty<Vector3>();
        public int corrections;
        public string error="";
        const float Diameter=2*UnitState.DefaultCollisionRadius;

        public static int Pack(float x,float z)=>
            ((int)Math.Round(Math.Clamp(x,-2000,2000)*16)<<16) |
            ((int)Math.Round(Math.Clamp(z,-2000,2000)*16)&65535);
        public static Vector3 Unpack(int p)=>new Vector3((p>>16)/16f,0,unchecked((short)p)/16f);

        public static DrawnArrangement Plan(BattleState state,FrontierMap map,int owner,int[] ids,int[] stroke)
        {
            var plan=new DrawnArrangement();
            plan.error=plan.Resolve(state,map,owner,ids,stroke);
            return plan;
        }

        string Resolve(BattleState state,FrontierMap map,int owner,int[] ids,int[] stroke)
        {
            if(ids==null || ids.Length<2 || ids.Length>256 || stroke==null ||
                stroke.Length<2 || stroke.Length>MaxPoints) return "Select at least two units and draw a line";
            var selected=new HashSet<int>();
            members=new ArmyPiece[ids.Length];
            for(int i=0;i<ids.Length;i++)
            {
                var unit=state.Find(ids[i]);
                if(unit==null || unit.owner!=owner || unit.hp<=0 || unit.Building || !selected.Add(unit.id))
                    return "Select your own living units";
                members[i]=unit;
            }

            var cumulative=new float[stroke.Length];
            for(int i=1;i<stroke.Length;i++)
                cumulative[i]=cumulative[i-1]+Vector3.Distance(Unpack(stroke[i-1]),Unpack(stroke[i]));
            float length=cumulative[stroke.Length-1];
            var axis=Unpack(stroke[stroke.Length-1])-Unpack(stroke[0]);
            Array.Sort(members,(a,b)=>{
                int order=Vector3.Dot(a.Pos,axis).CompareTo(Vector3.Dot(b.Pos,axis));
                return order!=0 ? order : a.id.CompareTo(b.id);
            });

            positions=new Vector3[ids.Length];
            invalid=new bool[ids.Length];
            int segment=1;
            for(int i=0;i<ids.Length;i++)
            {
                float distance=length*i/(ids.Length-1);
                while(segment<stroke.Length-1 && cumulative[segment]<distance) segment++;
                float span=cumulative[segment]-cumulative[segment-1];
                float t=span==0 ? 0 : (distance-cumulative[segment-1])/span;
                var point=Vector3.Lerp(Unpack(stroke[segment-1]),Unpack(stroke[segment]),Math.Clamp(t,0,1));
                positions[i]=point;
            }
            requested=(Vector3[])positions.Clone();

            // Reserve every valid requested slot first. A correction cannot
            // steal a later unit's valid position or overlap an earlier repair.
            for(int i=0;i<positions.Length;i++)
            {
                invalid[i]=!Available(map,state,members[i],positions[i],selected);
                for(int j=0;j<i;j++)
                    if(!invalid[j] && Vector3.DistanceSquared(positions[i],positions[j])<Diameter*Diameter-.0001f)
                        invalid[i]=true;
            }
            for(int i=0;i<positions.Length;i++)
            {
                if(!invalid[i]) continue;
                if(!PullBack(map,state,members[i],requested[i],selected,out var corrected)) continue;
                invalid[i]=false;
                positions[i]=corrected;
                corrections++;
            }
            return Array.IndexOf(invalid,true)>=0 ? "No clear position toward the unit for a red slot" : "";
        }

        internal static bool ResolveSingle(FrontierMap map,BattleState state,ArmyPiece member,ref Vector3 point)
        {
            var selected=new HashSet<int>{member.id};
            if(Available(map,state,member,point,selected)) return true;
            if(!new DrawnArrangement().PullBack(map,state,member,point,selected,out var corrected)) return false;
            point=corrected;
            return true;
        }

        static bool Available(FrontierMap map,BattleState state,ArmyPiece member,Vector3 candidate,HashSet<int> selected)
        {
            var grid=map.grid;
            if(candidate.X<grid.Origin.X+grid.CellSize || candidate.Z<grid.Origin.Z+grid.CellSize ||
                candidate.X>grid.Origin.X+(grid.Width-1)*grid.CellSize ||
                candidate.Z>grid.Origin.Z+(grid.Depth-1)*grid.CellSize ||
                (!member.Air && !map.CanArrange(member.Pos,candidate))) return false;
            foreach(var other in state.pieces)
                if(other.hp>0 && !other.Building && !other.moving && member.Air==other.Air &&
                    !selected.Contains(other.id) && Vector3.DistanceSquared(candidate,other.Pos)<Diameter*Diameter)
                    return false;
            return true;
        }

        bool PullBack(FrontierMap map,BattleState state,ArmyPiece member,Vector3 goal,HashSet<int> selected,out Vector3 corrected)
        {
            corrected=goal;
            var delta=member.Pos-goal;
            float distance=delta.Length();
            if(distance==0) return false;
            var direction=delta/distance;
            bool Clear(Vector3 candidate)
            {
                if(!Available(map,state,member,candidate,selected)) return false;
                for(int j=0;j<positions.Length;j++)
                    if(!invalid[j] && Vector3.DistanceSquared(candidate,positions[j])<Diameter*Diameter)
                        return false;
                return true;
            }
            // Search from the goal first, then refine only the first clear
            // interval. The whole segment may cross several separate walls.
            const float increment=.25f;
            for(float low=0;low<distance;low+=increment)
            {
                float high=Math.Min(distance,low+increment);
                var candidate=high==distance ? member.Pos : goal+direction*high;
                if(!Clear(candidate)) continue;
                corrected=candidate;
                for(int step=0;step<9;step++)
                {
                    float mid=(low+high)*.5f;
                    candidate=goal+direction*mid;
                    if(Clear(candidate)) { high=mid; corrected=candidate; }
                    else low=mid;
                }
                return true;
            }
            return false;
        }
    }
}
