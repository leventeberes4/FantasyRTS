using System;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    [Serializable]
    public struct StartZone
    {
        public float left,bottom,right,top;
        public StartZone(float l,float b,float r,float t)
        { left=l; bottom=b; right=r; top=t; }

        public bool Contains(float x,float z)=>x>=left && x<=right && z>=bottom && z<=top;
        public bool Valid(StartZone other)=>left>=-100 && right<=100 && bottom>=-100 && top<=100 &&
            right-left>=12 && top-bottom>=12 &&
            (left>=other.right || right<=other.left || bottom>=other.top || top<=other.bottom);
    }

    public enum DeploymentPhase { Lobby, Loading, Placing }

    [Serializable]
    public sealed class Deployment
    {
        public StartZone[] zones={default,new StartZone(-100,60,100,100),new StartZone(-100,-100,100,-60)};
        public bool promoted;
        public bool CanEdit(int player)=>player==1 || player==2 && promoted;
        public DeploymentPhase phase;
        public int mapVersion;
        public uint mapFingerprint;
        public string mapError="";
        public string CheckMap(int seed,BattleOrder report)
        {
            if(report.mapVersion!=mapVersion || mapVersion!=FrontierMap.GeneratorVersion)
                return "Map version mismatch. Use the same game build.";
            if(report.mapSeed!=seed) return "Battlefield seed mismatch. Rejoin the lobby.";
            if(report.mapFingerprint!=mapFingerprint) return "Generated maps differ. Check game builds and rejoin.";
            return "";
        }
        public int revision;
        public float remaining=10;

        public static bool Legal(FrontierMap map,StartZone zone,Vector3 position)
        {
            if(!zone.Contains(position.X-1,position.Z-1) || !zone.Contains(position.X+1,position.Z+1)
                || !map.Clear(position,1)) return false;
            // Both starts must share the mines' land component. Use a public
            // anchor so the preview never needs the opponent's hidden choice.
            Vector3? anchor=null;
            foreach(var site in map.sites)
            {
                if(site.kind!=Landmark.Vein) continue;
                if(Vector3.DistanceSquared(site.pos,position)<25) return false;
                anchor??=site.pos;
            }
            return anchor.HasValue && map.CanArrange(anchor.Value,position);
        }

        public static bool FindStart(FrontierMap map,StartZone zone,out Vector3 result)
        {
            var middle=new Vector3((zone.left+zone.right)/2,0,(zone.bottom+zone.top)/2);
            result=default;
            float best=float.MaxValue;
            for(int z=(int)Math.Ceiling(zone.bottom+1);z<=zone.top-1;z++)
            for(int x=(int)Math.Ceiling(zone.left+1);x<=zone.right-1;x++)
            {
                var point=new Vector3(x,0,z);
                float distance=Vector3.DistanceSquared(point,middle);
                if(distance>=best || !Legal(map,zone,point)) continue;
                best=distance;
                result=point;
            }
            return best<float.MaxValue;
        }
    }

    // Only the host holds the actual choices. The peer receives a public
    // deployment snapshot, followed by visibility-filtered match frames.
    public sealed class DeploymentHost
    {
        public readonly Deployment setup=new Deployment();
        public readonly Vector3[] positions=new Vector3[3];
        readonly FrontierMap map;
        readonly bool solo;
        readonly bool[] loaded=new bool[3];
        public DeploymentHost(FrontierMap map,bool solo)
        {
            this.map=map;
            this.solo=solo;
            setup.mapVersion=FrontierMap.GeneratorVersion;
            for(int i=1;i<=2;i++)
                if(!Deployment.FindStart(map,setup.zones[i],out positions[i]))
                    throw new InvalidOperationException("No valid deployment point");
        }

        public string Apply(int player,BattleOrder order)
        {
            if(player!=1 && player!=2) return "Unknown player";
            if(!string.IsNullOrEmpty(setup.mapError)) return setup.mapError;
            if(player==2 && !solo && order.verb==Verb.MapFailed && setup.phase!=DeploymentPhase.Placing)
                return setup.mapError="Guest could not generate this map. Check game builds and rejoin.";
            if(setup.phase==DeploymentPhase.Lobby)
            {
                if(order.target!=setup.revision) return "Zones changed. Review the map.";
                if(order.verb==Verb.Zone)
                {
                    if(!setup.CanEdit(player)) return "Only lobby managers can edit zones.";
                    int owner=order.zoneOwner;
                    if(owner!=1 && owner!=2) return "Invalid zone";
                    if(!order.zone.Valid(setup.zones[3-owner])) return "Keep zones separate and at least 12 m wide and deep.";
                    if(!Deployment.FindStart(map,order.zone,out var fallback)) return "Zone needs clear ground connected to the mines.";
                    setup.zones[owner]=order.zone;
                    positions[owner]=fallback;
                    setup.revision++;
                    return "";
                }
                if(player==1 && order.verb==Verb.Promote && !solo)
                {
                    setup.promoted=!setup.promoted;
                    setup.revision++;
                    return "";
                }
                if(player==1 && order.verb==Verb.StartMatch)
                {
                    for(int i=1;i<=2;i++)
                        if(!Deployment.Legal(map,setup.zones[i],positions[i]))
                            return "Move the disconnected starting zone before launching.";
                    foreach(var site in map.sites)
                        if(site.kind==Landmark.Vein && !map.CanArrange(positions[1],site.pos))
                            return "A gold vein is unreachable. Choose another map.";
                    // Freeze the comparison value only once lobby edits are complete.
                    setup.mapFingerprint=map.LoadReport().mapFingerprint;
                    setup.phase=DeploymentPhase.Loading;
                    return "";
                }
            }
            if(setup.phase==DeploymentPhase.Loading && order.verb==Verb.Loaded)
            {
                setup.mapError=setup.CheckMap(map.seed,order);
                if(setup.mapError!="") return setup.mapError;
                loaded[player]=true;
                if(loaded[1] && (solo || loaded[2])) setup.phase=DeploymentPhase.Placing;
                return "";
            }
            if(setup.phase==DeploymentPhase.Placing && order.verb==Verb.Deploy && setup.remaining>0)
            {
                var point=new Vector3(order.x,0,order.z);
                if(!Deployment.Legal(map,setup.zones[player],point)) return "Choose clear ground connected to the mines inside your zone.";
                positions[player]=point;
                return "";
            }
            return "Waiting for deployment";
        }
    }
}
