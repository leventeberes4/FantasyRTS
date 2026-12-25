# Formation CPU benchmark

Run the C# block as a Unity MCP execute_code method body in Edit Mode.
The fixture creates a private battle on seed 123 with cleared terrain.
Each row times one first call and 40 repeats, with no simulation ticks.
Single units use Order. Groups use Plan except order-wall, which includes
host validation and enqueueing. Repeated orders leave units flagged moving.
Adjusted counts apply only to previews. The wall splits the map at x = -6.
Open spans 160 m, so 256 units still require corrections. Tight spans 4 m.
Only open and wall start with cold reachability data. Timings exclude rendering,
input, networking and path execution.

## Local Unity Editor baseline

```csv
units,case,first_ms,median_ms,p95_ms,max_ms,adjusted,failed
1,open,15.089,0.002,0.003,0.004,0,0
1,wall,14.330,0.022,0.025,0.027,0,0
8,open,14.604,0.007,0.009,0.023,0,0
8,tight,0.039,0.038,0.038,0.045,4,0
8,wall,14.701,0.195,0.252,0.258,8,0
8,order-wall,0.263,0.232,0.309,0.492,0,0
32,open,14.870,0.046,0.048,0.061,0,0
32,tight,0.994,0.916,1.380,1.439,28,0
32,wall,16.986,0.776,1.110,1.299,32,0
32,order-wall,0.789,0.716,0.901,0.906,0,0
128,open,15.207,0.533,0.722,0.785,0,0
128,tight,17.514,18.625,19.433,20.015,124,0
128,wall,21.093,6.500,6.912,7.026,128,0
128,order-wall,6.658,4.572,4.989,5.401,0,0
256,open,28.965,13.785,14.633,16.236,128,0
256,tight,97.434,97.203,107.154,114.484,252,0
256,wall,40.721,25.818,27.630,28.063,256,0
256,order-wall,25.888,15.631,20.753,23.591,0,0
```

## Reproduction

```csharp
var output=new System.Text.StringBuilder("units,case,first_ms,median_ms,p95_ms,max_ms,adjusted,failed\n");
foreach(int n in new[]{1,8,32,128,256})
{
    var registry=new FantasyRTS.Simulation.UnitRegistry();
    var queue=new FantasyRTS.Simulation.MoveCommandQueue(registry,new FantasyRTS.Simulation.SimulationClock(),false);
    var game=new FantasyRTS.Simulation.FrontierBattle(123,registry,queue);
    var grid=game.map.grid;
    for(int x=0;x<grid.Width;x++)
        for(int z=0;z<grid.Depth;z++) grid.TrySetBlocked(x,z,false);
    var ids=new int[n];
    for(int i=0;i<n;i++)
    {
        var unit=new FantasyRTS.Simulation.ArmyPiece{id=3+i,owner=1,kind=FantasyRTS.Simulation.Kind.Human,hp=90,x=-60+2*(i/64),z=(i%64-32)*2};
        unit.registryId=registry.Register(1,unit.Pos,90,90,6);
        game.state.pieces.Add(unit);
        ids[i]=unit.id;
    }
    foreach(string scenario in new[]{"open","tight","wall","order-wall"})
    {
        if(n==1 && (scenario=="tight" || scenario=="order-wall")) continue;
        if(scenario=="wall") grid.BlockRectangle(new System.Numerics.Vector3(-6,0,-100),new System.Numerics.Vector3(-4,0,100));
        float half=scenario=="tight"?2:80;
        var order=new FantasyRTS.Simulation.BattleOrder{ids=ids,verb=n==1?FantasyRTS.Simulation.Verb.Move:FantasyRTS.Simulation.Verb.Arrange,x=20,z=0,
            stroke=new[]{FantasyRTS.Simulation.DrawnArrangement.Pack(20,-half),FantasyRTS.Simulation.DrawnArrangement.Pack(20,half)}};
        var times=new double[41];
        int adjusted=0, failed=0;

        for(int k=0;k<times.Length;k++)
        {

            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            if(n==1 || scenario=="order-wall")
            {
                if(game.Order(1,order)!="") failed++;
            }
            else
            {
                var plan=FantasyRTS.Simulation.DrawnArrangement.Plan(game.state,game.map,1,ids,order.stroke);
                adjusted=plan.corrections;
                if(plan.error!="") failed++;
            }
            times[k]=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;

        }
        System.Array.Sort(times,1,40);
        output.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,"{0},{1},{2:F3},{3:F3},{4:F3},{5:F3},{6},{7}\n",
            n,scenario,times[0],(times[20]+times[21])/2,times[38],times[40],adjusted,failed);
    }
}
return output.ToString();
```
