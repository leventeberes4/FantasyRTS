using System;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    [Serializable]
    public sealed class Wildfire
    {
        public int site, start;
        public float x,z;
        public Site Area(FrontierMap map) => site>=0 ? map.sites[site] :
            new Site(Landmark.Field,new Vector3(x,0,z),5);
        public const int Duration=160;
        public bool Ash(int tick) => tick-start>=Duration;

        public static string Cast(BattleState state,FrontierMap map,ArmyPiece caster,Vector3 point)
        {
            if (caster.kind!=Kind.Mage && caster.kind!=Kind.Dragon) return "Choose a mage or dragon";
            if (caster.spell>0) return "Fire is recharging";
            if (Vector3.Distance(point,caster.Pos)>22) return "Move within 22 m of the target";
            if (state.essence[caster.owner]<12) return "Requires 12 essence";
            if (!Ignite(state,map,point,true)) return "Choose an unburned field or forest";
            state.essence[caster.owner]-=12;
            caster.spell=100;
            return "";
        }

        public static bool Ignite(BattleState state,FrontierMap map,Vector3 point,bool openLand=false)
        {
            if(map.fire!=null) return map.fire.Ignite(100-point.Z,100+point.X,18);
            for (int i=0;i<map.sites.Count;i++)
            {
                var s=map.sites[i];
                if (s.kind!=Landmark.Field && s.kind!=Landmark.Forest) continue;
                if (!FrontierMap.Covers(s,point.X,point.Z,2)) continue;
                if (state.fires.Exists(f=>f.site==i)) return false;
                state.fires.Add(new Wildfire {site=i,start=state.tick});
                return true;
            }
            if (!openLand || !map.grid.IsWalkable(point) ||
                map.sites.Exists(s=>s.kind==Landmark.Vein && Vector3.Distance(s.pos,point)<4) ||
                state.fires.Exists(f=>Vector3.Distance(f.Area(map).pos,point)<8)) return false;
            state.fires.Add(new Wildfire {site=-state.fires.Count-1,start=state.tick,x=point.X,z=point.Z});
            return true;
        }

        public static bool Advance(BattleState state,FrontierMap map)
        {
            if(map.fire!=null)
            {
                if(state.tick%BattlefieldFire.StepTicks!=0 || map.fire.Active.Count==0) return false;
                map.fire.Step();
                // Batch cost changes rather than rebuilding the entire planner every spread step.
                return map.fire.Active.Count==0 || state.tick%80==0;
            }
            bool changed=false;
            foreach (var f in state.fires)
            {
                if (f.site<0 || state.tick-f.start!=Duration) continue;
                var s=map.sites[f.site];
                if (s.kind!=Landmark.Forest) continue;
                map.Burn(f.site);
                changed=true;
            }
            return changed;
        }
    }
}
