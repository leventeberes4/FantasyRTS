using FantasyRTS.Simulation;
using NUnit.Framework;
using System.Linq;

public class GeneratedFrontierTests
{
    [TestCase("version")]
    [TestCase("seed")]
    [TestCase("grid")]
    [TestCase("site")]
    [TestCase("legacy")]
    [TestCase("match")]
    public void DeploymentRequiresMatchingSerializedMaps(string change)
    {
        var map=FrontierMap.Generate(16);
        var guest=FrontierMap.Generate(map.seed);
        var host=new DeploymentHost(map,false);
        Assert.IsEmpty(host.Apply(1,new BattleOrder{verb=Verb.StartMatch}));
        Assert.IsEmpty(host.Apply(1,map.LoadReport()));
        if(change=="grid") guest.grid.TrySetBlocked(0,0,guest.grid.IsWalkable(0,0));
        if(change=="site") guest.sites.Reverse();
        var report=guest.LoadReport();
        if(change=="version") report.mapVersion++;
        if(change=="seed") report.mapSeed++;
        if(change=="legacy") report=new BattleOrder{verb=Verb.Loaded};
        T Wire<T>(T value)=>UnityEngine.JsonUtility.FromJson<T>(UnityEngine.JsonUtility.ToJson(value));
        var setup=Wire(host.setup);
        var result=host.Apply(2,Wire(report));
        Assert.AreEqual(setup.CheckMap(map.seed,report),result);
        if(change=="match")
        {
            Assert.IsEmpty(result);
            Assert.AreEqual(DeploymentPhase.Placing,host.setup.phase);
            return;
        }
        Assert.IsNotEmpty(result);
        Assert.AreEqual(result,Wire(host.setup).mapError);
        Assert.IsNotEmpty(host.Apply(2,map.LoadReport()));
        Assert.AreEqual(DeploymentPhase.Loading,host.setup.phase);
    }

    [TestCase(0)]
    [TestCase(16)]
    [TestCase(7)]
    [TestCase(2)]
    [TestCase(14)]
    [TestCase(29)]
    [TestCase(1)]
    [TestCase(-1)]
    public void GuestRebuildsHostMapWithReachableMineSites(int requested)
    {
        var host=FrontierMap.Generate(requested);
        if(requested==0 || requested==16 || requested==2) Assert.AreEqual(requested,host.seed);
        var guest=FrontierMap.Generate(host.seed);
        Assert.AreEqual(1+(int)(unchecked((uint)requested)%3),(int)host.landscape.map.layout);
        Assert.AreEqual(host.seed,guest.seed);
        Assert.AreEqual(host.landscape.map.Fingerprint,guest.landscape.map.Fingerprint);
        Assert.IsTrue(host.sites.SequenceEqual(guest.sites));
        Assert.AreEqual(8,host.sites.Count);
        var setup=new DeploymentHost(host,false);
        var paths=new GridPathfinder(guest.grid);
        foreach(var vein in guest.sites)
        {
            Assert.IsTrue(guest.Clear(vein.pos,3));
            for(int p=1;p<=2;p++)
                Assert.IsTrue(paths.TryFindPath(setup.positions[p],vein.pos,out _));
        }
        for(int i=0;i<10000;i++)
            Assert.AreEqual(host.grid.IsWalkable(i%100,i/100),guest.grid.IsWalkable(i%100,i/100));
    }

    [Test]
    public void FireFramesRespectVisionAndStaticBlockersSurviveBuildingRemoval()
    {
        var map=FrontierMap.Generate(1);
        var state=new BattleState();
        var sight=new FrontierSight();
        var point=System.Numerics.Vector3.Zero;
        bool lit=false,blocked=false;
        for(int i=0;i<10000;i++)
        {
            map.grid.TryGetCellCenter(i%100,i/100,out var p);
            if(!blocked && !map.grid.IsWalkable(p))
            {
                map.Block(p,2,true);
                map.Block(p,2,false);
                Assert.IsFalse(map.grid.IsWalkable(p));
                blocked=true;
            }
            if(!lit && Wildfire.Ignite(state,map,p)) { point=p; lit=true; }
            if(blocked && lit) break;
        }
        Assert.IsTrue(lit && blocked);
        Assert.IsEmpty(sight.Frame(state,map,1).burnCells);
        state.pieces.Add(new ArmyPiece{owner=1,hp=100,kind=Kind.Hero,x=point.X,z=point.Z});
        Assert.AreEqual(1,sight.Frame(state,map,1).burnCells.Count);
        var world=new NavigationWorld(map.grid);
        map.ApplyCosts(world);
        Assert.Greater(world.Revision,0);
    }
}
