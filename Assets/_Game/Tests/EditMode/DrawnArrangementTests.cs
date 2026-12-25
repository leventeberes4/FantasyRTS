using FantasyRTS.Simulation;
using NUnit.Framework;
using System.Numerics;

public class DrawnArrangementTests
{
    FrontierBattle game;
    UnitRegistry registry;
    MoveCommandQueue commands;
    SimulationClock clock;
    int[] ids={1,3,4};
    static int P(float x,float z)=>DrawnArrangement.Pack(x,z);

    [SetUp]
    public void Setup()
    {
        clock=new SimulationClock();
        registry=new UnitRegistry();
        commands=new MoveCommandQueue(registry,clock,false);
        game=new FrontierBattle(123,registry,commands);
        for(int x=0;x<100;x++)
        for(int z=0;z<100;z++) game.map.grid.TrySetBlocked(x,z,false);
        for(int i=0;i<2;i++)
        {
            var a=new ArmyPiece{id=3+i,owner=1,kind=Kind.Human,hp=90,x=-72,z=4+4*i};
            a.registryId=registry.Register(1,a.Pos,90,90,6);
            game.state.pieces.Add(a);
        }
    }

    DrawnArrangement Plan(params int[] stroke)=>DrawnArrangement.Plan(game.state,game.map,1,ids,stroke);

    [Test]
    public void ArcLengthControlsSpacingAndCrowdedSlotsAreCorrected()
    {
        var curve=Plan(P(0,0),P(0,2),P(0,8),P(8,8));
        Assert.IsEmpty(curve.error);
        Assert.AreEqual(new Vector3(0,0,8),curve.positions[1]);
        Assert.AreEqual(2,Plan(P(0,0),P(4,0)).positions[1].X);
        foreach(var plan in new[]{Plan(P(0,0),P(1,0)),Plan(P(0,0),P(8,0),P(0,0)),Plan(P(0,0),P(112,0))})
        {
            Assert.IsEmpty(plan.error);
            Assert.Greater(plan.corrections,0);
            for(int i=0;i<3;i++)
            for(int j=0;j<i;j++)
                Assert.GreaterOrEqual(Vector3.Distance(plan.positions[i],plan.positions[j]),1);
        }
    }

    [Test]
    public void ConnectivityRefreshesAndInvalidOrdersAreAtomic()
    {
        var stroke=new[]{P(3,1),P(3,9)};
        Assert.IsEmpty(Plan(stroke).error);
        game.map.grid.BlockRectangle(new Vector3(-6,0,-100),new Vector3(-4,0,100));
        var plan=Plan(stroke);
        Assert.IsEmpty(plan.error);
        Assert.AreEqual(3,plan.corrections);
        for(int i=0;i<3;i++)
        {
            var slot=plan.positions[i];
            Assert.That(slot.X,Is.InRange(-6.501f,-6.499f));
            Assert.Less(Vector3.Cross(slot-plan.requested[i],plan.members[i].Pos-plan.requested[i]).Length(),.001f);
        }
        Assert.IsEmpty(game.Order(1,new BattleOrder{ids=ids,verb=Verb.Arrange,stroke=stroke}));
        commands.ProcessTick(1);
        registry.TryGet(game.state.Find(1).registryId,out var assigned);
        Assert.AreEqual(plan.positions[0],assigned.Destination);
    }

    [Test]
    public void ImpossibleOrderDoesNotIssuePartialMoves()
    {
        var stroke=new[]{P(3,1),P(3,9)};
        game.map.grid.BlockRectangle(new Vector3(-100,0,-100),new Vector3(100,0,100));
        Assert.IsNotEmpty(game.Order(1,new BattleOrder{ids=ids,verb=Verb.Arrange,stroke=stroke}));
        Assert.IsNotEmpty(game.Order(1,new BattleOrder{ids=new[]{1,2},verb=Verb.Arrange,stroke=stroke}));
        commands.ProcessTick(1);
        registry.TryGet(game.state.Find(1).registryId,out var hero);
        Assert.IsNull(hero.Destination);
        Assert.IsFalse(game.state.Find(1).moving);
    }

    [Test]
    public void UnitsDetourAndReachDistinctSlotsThenShareAnOrdinaryMove()
    {
        game.map.grid.BlockRectangle(new Vector3(-56,0,-3),new Vector3(-52,0,6));
        var world=new NavigationWorld(game.map.grid);
        var layout=new SectorLayout(100,100,16,16);
        var snapshot=world.BuildProfileSnapshot(0);
        var topology=new SectorTopologyBuilder(layout).Build(snapshot);
        using var planner=new NavigationPlanner(registry,world,1,new[]{topology},new NavigationFieldCache());
        planner.EnableFirstStep(4096);
        commands.ConfigurePlanner(planner);
        commands.GroupAccepted+=(owner,slots,tick)=>planner.AcceptGroup(owner,slots,tick);
        using var movement=new MovementSystem(registry,clock,planner,new NavigationWorkBudget(32768,16384,64,8),subscribeToClock:false);
        var stroke=new[]{P(-33,1),P(-33,9)};
        Assert.IsEmpty(game.Order(1,new BattleOrder{ids=ids,verb=Verb.Arrange,stroke=stroke}));
        for(int t=1;t<=400;t++)
        {
            commands.ProcessTick(t);
            movement.ProcessTick(t);
            game.Step(false);
        }
        for(int i=0;i<ids.Length;i++)
            Assert.AreEqual(new Vector3(-33,0,1+4*i),game.state.Find(ids[i]).Pos);
        Assert.IsEmpty(game.Order(1,new BattleOrder{ids=ids,verb=Verb.Move,x=-22,z=4}));
        commands.ProcessTick(401);
        foreach(int id in ids)
        {
            registry.TryGet(game.state.Find(id).registryId,out var unit);
            Assert.AreEqual(new Vector3(-22,0,4),unit.Destination);
            Assert.Greater(unit.SharedMoveId,0);
        }
    }
}
