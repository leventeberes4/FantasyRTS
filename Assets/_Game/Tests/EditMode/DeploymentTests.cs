using FantasyRTS.Simulation;
using NUnit.Framework;
using System.Numerics;

public class DeploymentTests
{
    [Test]
    public void GuestGenerationFailureStopsLaunch()
    {
        var host=new DeploymentHost(new FrontierMap(17),false);
        var error=host.Apply(2,new BattleOrder{verb=Verb.MapFailed});
        Assert.IsNotEmpty(error);
        Assert.AreEqual(error,host.Apply(1,new BattleOrder{verb=Verb.StartMatch}));
        Assert.AreEqual(DeploymentPhase.Lobby,host.setup.phase);
    }

    [Test]
    public void IsolatedPocketCannotReceiveZoneFallbackOrHero()
    {
        var map=new FrontierMap(17);
        var host=new DeploymentHost(map,true);
        var original=host.positions[1];
        var centre=new Vector3(-80,0,80);
        map.Block(centre,18,false);
        map.Block(centre,10,true);
        map.Block(centre,8,false);
        Assert.IsTrue(map.Clear(centre,1));
        var edit=new BattleOrder{verb=Verb.Zone,zoneOwner=1,zone=new StartZone(-86,74,-74,86)};
        Assert.IsNotEmpty(host.Apply(1,edit));
        Assert.AreEqual(0,host.setup.revision);
        Assert.AreEqual(original,host.positions[1]);
        edit.zone=new StartZone(-98,62,-62,98);
        Assert.IsEmpty(host.Apply(1,edit));
        var fallback=host.positions[1];
        Assert.Greater(Vector3.Distance(centre,fallback),10);
        Assert.IsEmpty(host.Apply(1,new BattleOrder{verb=Verb.StartMatch,target=1}));
        Assert.IsEmpty(host.Apply(1,map.LoadReport()));
        Assert.IsNotEmpty(host.Apply(1,new BattleOrder{verb=Verb.Deploy,x=-80,z=80}));
        Assert.AreEqual(fallback,host.positions[1]);
    }

    [TestCase(0)]
    [TestCase(16)]
    [TestCase(2)]
    public void GeneratedZonesRecheckRoutesBeforeLoading(int seed)
    {
        var map=FrontierMap.Generate(seed);
        var host=new DeploymentHost(map,true);
        var start=new BattleOrder{verb=Verb.StartMatch};
        Assert.IsEmpty(host.Apply(1,start));
        var second=new DeploymentHost(map,true);
        map.Block(map.sites[1].pos,3,true);
        Assert.IsNotEmpty(second.Apply(1,start));
        Assert.AreEqual(DeploymentPhase.Lobby,second.setup.phase);
    }

    [Test]
    public void DefaultsAndTimeoutFallbackAreLegal()
    {
        for(int seed=1;seed<=20;seed++)
        {
            var map=new FrontierMap(seed);
            var host=new DeploymentHost(map,true);
            Assert.AreEqual(60,host.setup.zones[1].bottom);
            Assert.AreEqual(-60,host.setup.zones[2].top);
            for(int i=1;i<=2;i++)
                Assert.IsTrue(Deployment.Legal(map,host.setup.zones[i],host.positions[i]));
        }
    }

    [Test]
    public void OnlyHostAndPromotedGuestCanEditAndOnlyHostStarts()
    {
        var host=new DeploymentHost(new FrontierMap(17),false);
        var original=host.setup.zones[1];
        var edit=new BattleOrder{verb=Verb.Zone,zoneOwner=1,zone=new StartZone(5,35,70,95)};
        Assert.IsNotEmpty(host.Apply(2,edit));
        Assert.IsEmpty(host.Apply(1,new BattleOrder{verb=Verb.Promote}));
        edit.target=1;
        Assert.IsEmpty(host.Apply(2,edit));
        Assert.AreNotEqual(original,host.setup.zones[1]);
        Assert.AreEqual(edit.zone,host.setup.zones[1]);
        Assert.IsNotEmpty(host.Apply(2,new BattleOrder{verb=Verb.StartMatch,target=2}));
        Assert.IsEmpty(host.Apply(1,new BattleOrder{verb=Verb.Promote,target=2}));
        edit.target=3;
        Assert.IsNotEmpty(host.Apply(2,edit));
        foreach(var invalid in new[]{new StartZone(0,-90,20,45),new StartZone(-110,25,40,65),
            new StartZone(0,0,2,2),new StartZone(float.NaN,0,40,90)})
            Assert.IsNotEmpty(host.Apply(1,new BattleOrder{verb=Verb.Zone,target=3,zoneOwner=1,zone=invalid}));
    }

    [Test]
    public void FramesHideEnemiesAndOrdersAndRememberExploredGround()
    {
        var sight=new FrontierSight();
        var map=new FrontierMap(17);
        var state=new BattleState();
        var scout=new ArmyPiece{id=1,owner=1,hp=100,kind=Kind.Hero};
        var enemy=new ArmyPiece{id=2,owner=2,hp=100,kind=Kind.Hero,x=80};
        enemy.builds.Add(new BuildPlan{x=60});
        state.pieces.Add(scout);
        state.pieces.Add(enemy);
        var frame=sight.Frame(state,map,1);
        Assert.IsNull(frame.Find(2));
        Assert.AreEqual(0,frame.gold[2]);
        scout.x=70;
        frame=sight.Frame(state,map,1);
        Assert.IsEmpty(frame.Find(2).builds);
        scout.x=0;
        Assert.IsNull(sight.Frame(state,map,1).Find(2));
        Assert.AreEqual(1,sight.cells[50*100+90]);
        Assert.AreEqual(0,sight.cells[0]);
    }

    [Test]
    public void WaitForBothLoadsThenSpawnAtValidatedChoices()
    {
        var map=new FrontierMap(17);
        var host=new DeploymentHost(map,false);
        host.Apply(1,new BattleOrder{verb=Verb.StartMatch});
        host.Apply(1,map.LoadReport());
        var point=host.positions[1];
        var order=new BattleOrder{verb=Verb.Deploy,x=point.X,z=point.Z};
        Assert.IsNotEmpty(host.Apply(1,order));
        host.Apply(2,map.LoadReport());
        Assert.AreEqual(10,host.setup.remaining);
        Assert.IsNotEmpty(host.Apply(2,order));
        Assert.IsEmpty(host.Apply(1,order));
        host.setup.remaining=0;
        Assert.IsNotEmpty(host.Apply(1,order));
        var units=new UnitRegistry();
        var game=new FrontierBattle(17,units,new MoveCommandQueue(units,new SimulationClock()),map,host.positions[1],host.positions[2]);
        Assert.AreEqual(point,game.state.Find(1).Pos);
        Assert.AreEqual(host.positions[2],game.state.Find(2).Pos);
    }
}
