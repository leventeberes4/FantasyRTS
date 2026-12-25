using System;
using System.Numerics;
using FantasyRTS.Simulation;
using NUnit.Framework;

public class FrontierTests
{
    FrontierBattle game;
    SimulationClock clock;
    UnitRegistry registry;
    MovementSystem movement;
    BattleState State => game.state;

    [SetUp]
    public void Init()
    {
        clock=new SimulationClock();
        registry=new UnitRegistry();
        game=new FrontierBattle(123,registry,new MoveCommandQueue(registry,clock));
        movement=new MovementSystem(registry,clock,game.map.grid);
    }

    [TearDown] public void End() => movement.Dispose();

    void Run(int ticks,bool bot=false)
    {
        for (int i=0;i<ticks;i++) { clock.Advance(.05); game.Step(bot); }
    }

    string Send(Verb verb,Kind kind=Kind.None,int actor=1,float x=-65,float z=-6,int target=0) =>
        game.Order(1,new BattleOrder {ids=new[]{actor},verb=verb,kind=kind,x=x,z=z,target=target});

    void AwaitBuilds()
    {
        int ticks=0;
        while (State.Find(1).builds.Count>0 && ticks++<1700) Run(1);
        Assert.IsEmpty(State.Find(1).builds,"Commander did not finish the construction queue");
    }

    [Test]
    public void MapsMirrorEverySiteAndReserveTheHomeVeins()
    {
        for (int seed=0;seed<32;seed++)
        {
            var map=new FrontierMap(seed);
            Assert.AreEqual(8,map.sites.FindAll(s => s.kind==Landmark.Vein).Count);
            foreach (Landmark k in Enum.GetValues(typeof(Landmark)))
                Assert.IsTrue(map.sites.Exists(s => s.kind==k));
            for (int i=0;i<map.sites.Count;i+=2)
            {
                var a=map.sites[i];
                var b=map.sites[i+1];
                Assert.AreEqual(a.kind,b.kind);
                Assert.AreEqual(new Vector3(-a.pos.X,0,a.pos.Z),b.pos);
                if (a.kind==Landmark.Vein) Assert.IsTrue(map.Clear(a.pos,3));
            }
            for (int x=0;x<50;x++)
            for (int z=0;z<100;z++)
                if (map.grid.IsWalkable(x,z)!=map.grid.IsWalkable(99-x,z)) Assert.Fail("Unmirrored obstacle");
        }
    }

    [Test]
    public void OrdersValidateOwnershipAndMovementUsesRegistry()
    {
        Assert.IsNotEmpty(Send(Verb.Move,actor:2));
        Assert.IsNotEmpty(Send(Verb.Move,x:float.NaN));
        Assert.IsEmpty(Send(Verb.Move,x:-56,z:0));
        Run(80);
        Assert.Greater(State.Find(1).x,-60);
        Assert.IsTrue(registry.TryGet(1,out var hero));
        Assert.AreEqual(hero.Position,State.Find(1).Pos);
    }

    [Test]
    public void MinesRequireAnUnoccupiedVein()
    {
        var p=game.map.sites[0].pos;
        Assert.IsNotEmpty(Send(Verb.Build,Kind.Mine));
        Assert.IsNotEmpty(Send(Verb.Build,Kind.Shrine,x:p.X,z:p.Z));
        Assert.IsEmpty(Send(Verb.Build,Kind.Mine,x:p.X,z:p.Z));
        Assert.IsNotEmpty(Send(Verb.Build,Kind.Mine,x:p.X,z:p.Z));
        Assert.AreEqual(325,State.gold[1]);
        AwaitBuilds();
        Assert.IsFalse(game.map.grid.IsWalkable(p));
        int gold=State.gold[1];
        Run(20);
        Assert.AreEqual(gold+9,State.gold[1]);
    }

    [Test]
    public void StoragesAndConversionAreIndependent()
    {
        Assert.IsEmpty(Send(Verb.Build,Kind.Treasury));
        Assert.IsEmpty(Send(Verb.Build,Kind.Reservoir,x:-79));
        Assert.IsEmpty(Send(Verb.Build,Kind.Shrine,x:-84,z:4));
        Assert.IsEmpty(Send(Verb.Build,Kind.Converter,x:-59,z:4));
        AwaitBuilds();
        Assert.AreEqual(6,State.pieces.Count);
        Assert.AreEqual(750,State.Cap(1,true));
        Assert.AreEqual(500,State.Cap(1,false));
        int gold=State.gold[1],essence=State.essence[1];
        Run(20);
        Assert.AreEqual(essence,State.essence[1]);
        Assert.AreEqual(gold+8,State.gold[1]);
        Assert.IsEmpty(Send(Verb.Toggle,actor:6));
        Run(20);
        Assert.AreEqual(essence+5,State.essence[1]);
        Assert.AreEqual(gold+8,State.gold[1]);
    }

    [TestCase(Kind.Barracks,Kind.Human)]
    [TestCase(Kind.Barracks,Kind.Orc)]
    [TestCase(Kind.Barracks,Kind.Archer)]
    [TestCase(Kind.Tower,Kind.Mage)]
    [TestCase(Kind.Tower,Kind.Reaver)]
    [TestCase(Kind.Aerie,Kind.Dragon)]
    [TestCase(Kind.Aerie,Kind.Valkyrie)]
    public void SingleTrainingStopsAndRepeatContinues(Kind building,Kind troop)
    {
        Assert.IsEmpty(Send(Verb.Build,building));
        Assert.IsNotEmpty(Send(Verb.Once,troop,3));
        AwaitBuilds();
        Assert.IsEmpty(Send(Verb.Once,troop,3));
        int duration=FrontierBattle.Duration(troop);
        Run(duration*2);
        Assert.AreEqual(4,State.pieces.Count);
        Assert.AreEqual(troop,State.Find(4).kind);
        State.gold[1]=450;
        State.essence[1]=200;
        Assert.IsEmpty(Send(Verb.Repeat,troop,3));
        Run(duration*2);
        Assert.AreEqual(6,State.pieces.Count);
        Assert.IsEmpty(Send(Verb.Stop,actor:3));
        Run(duration);
        Assert.AreEqual(6,State.pieces.Count);
    }

    [Test]
    public void RepeatWaitingForFundsCannotRefundUnpaidTraining()
    {
        Send(Verb.Build,Kind.Aerie);
        AwaitBuilds();
        Send(Verb.Repeat,Kind.Dragon,3);
        Run(260);
        int gold=State.gold[1];
        Send(Verb.Stop,actor:3);
        Assert.AreEqual(gold,State.gold[1]);
    }

    [Test]
    public void RaiseAndSalvageConsumeActualDeathsOnce()
    {
        Send(Verb.Build,Kind.Tower);
        AwaitBuilds();
        Send(Verb.Once,Kind.Reaver,3);
        Run(150);
        var corpse=new ArmyPiece {id=99,owner=1,hp=0,kind=Kind.Human,x=-60,z=-2,work=400};
        State.pieces.Add(corpse);
        Assert.IsEmpty(Send(Verb.Raise,actor:4,target:99));
        Assert.AreEqual(45,corpse.hp);
        Assert.IsTrue(registry.TryGet(corpse.registryId,out _));
        Run(45);
        Assert.IsNotEmpty(Send(Verb.Salvage,actor:4,target:99));
        corpse.hp=0;
        int old=State.gold[1];
        Assert.IsEmpty(Send(Verb.Salvage,actor:4,target:99));
        Assert.AreEqual(old+17,State.gold[1]);
        Assert.IsNull(State.Find(99));
    }

    [Test]
    public void RangedMagicHitsNearbyEnemiesButNotAllies()
    {
        Assert.IsEmpty(Send(Verb.Build,Kind.Tower));
        AwaitBuilds();
        Assert.IsEmpty(Send(Verb.Once,Kind.Mage,3));
        Run(141);
        var mage=State.Find(4);
        var first=new ArmyPiece {id=90,hp=100,owner=2,kind=Kind.Dragon,x=mage.x+10,z=mage.z};
        var second=new ArmyPiece {id=91,hp=100,owner=2,kind=Kind.Valkyrie,x=first.x+2,z=first.z};
        var friend=new ArmyPiece {id=92,hp=100,owner=1,kind=Kind.Valkyrie,x=first.x+1,z=first.z};
        // Isolate this single cast from the five-tick automatic engagement scan.
        first.cooldown=second.cooldown=friend.cooldown=2;
        State.pieces.AddRange(new[]{first,second,friend});
        Assert.IsEmpty(Send(Verb.Attack,actor:4,target:90));
        Run(1);
        Assert.AreEqual(77,first.hp);
        Assert.AreEqual(89,second.hp);
        Assert.AreEqual(100,friend.hp);
    }

    [Test]
    public void DestroyingAMineFreesItsVein()
    {
        var p=game.map.sites[0].pos;
        Assert.IsEmpty(Send(Verb.Build,Kind.Mine,x:p.X,z:p.Z));
        AwaitBuilds();
        State.pieces.Add(new ArmyPiece {id=90,hp=260,owner=2,kind=Kind.Dragon,x=p.X,z=p.Z,target=3});
        State.Find(3).hp=1;
        Run(2);
        Assert.IsTrue(game.map.grid.IsWalkable(p));
        Assert.IsEmpty(Send(Verb.Build,Kind.Mine,x:p.X,z:p.Z));
    }

    [Test]
    public void PreviewAndValidationUseTheSameSnappedPositionAndBudget()
    {
        var vein=game.map.sites[0].pos;
        var cursor=vein+Vector3.UnitX;
        string Check(ref Vector3 pos) =>
            FrontierBattle.ValidatePlacement(State,game.map,1,State.Find(1),Kind.Mine,ref pos);
        Assert.IsEmpty(Check(ref cursor));
        Assert.AreEqual(vein,cursor);
        Assert.IsEmpty(Send(Verb.Build,Kind.Mine,x:vein.X+1,z:vein.Z));
        Assert.AreEqual(vein,State.Find(1).builds[0].Pos);
        Assert.IsNotEmpty(Check(ref cursor));
        Assert.AreEqual(Check(ref cursor),Send(Verb.Build,Kind.Mine,x:vein.X,z:vein.Z));
        State.gold[1]=0;
        var next=game.map.sites[2].pos;
        Assert.AreEqual("Insufficient resources",Check(ref next));
        Assert.IsNotEmpty(Send(Verb.Build,Kind.Mine,x:next.X,z:next.Z));
        Assert.AreEqual(1,State.Find(1).builds.Count);
    }

    [Test]
    public void PreviewRejectsAValidFootprintCutOffFromTheCommander()
    {
        var target=new Vector3(-35,0,0);
        for (int z=0;z<game.map.grid.Depth;z++) game.map.grid.TrySetBlocked(22,z);
        Assert.IsTrue(game.map.Clear(target,3));
        string reason=FrontierBattle.ValidatePlacement(State,game.map,1,State.Find(1),Kind.Shrine,ref target);
        Assert.AreEqual("No route to this site",reason);
        Assert.AreEqual(reason,Send(Verb.Build,Kind.Shrine,x:target.X,z:target.Z));
        Assert.AreEqual(380,State.gold[1]);
    }

    [Test]
    public void StopBeforeNextMovementTickAlsoCancelsPendingApproach()
    {
        Assert.IsEmpty(Send(Verb.Build,Kind.Shrine,x:-35,z:0));
        Run(1);
        Assert.IsEmpty(Send(Verb.Stop));
        Run(150);
        Assert.AreEqual(-72,State.Find(1).x);
        Assert.AreEqual(380,State.gold[1]);
        Assert.IsEmpty(State.Find(1).builds);
    }

    [Test]
    public void CommanderTravelsThenBuildsInOrderAndProtectsReservedSites()
    {
        var hero=State.Find(1);
        Assert.IsEmpty(Send(Verb.Build,Kind.Barracks,x:-35,z:0));
        Assert.IsEmpty(Send(Verb.Build,Kind.Shrine,x:-49,z:0));
        Assert.IsNotEmpty(Send(Verb.Build,Kind.Shrine,x:-50,z:0));
        Assert.AreEqual(230,State.gold[1]);
        Assert.AreEqual(2,hero.builds.Count);
        Assert.AreEqual(2,State.pieces.Count);
        Run(30);
        Assert.Greater(hero.x,-70);
        Assert.IsNull(State.Find(3));
        Run(95);
        Assert.AreEqual(3,hero.builds[0].siteId);
        Assert.AreEqual(Kind.Barracks,State.Find(3).kind);
        Assert.IsTrue(State.Find(3).work>0);
        Assert.IsNull(State.Find(4));
        Assert.LessOrEqual(Vector3.Distance(hero.Pos,State.Find(3).Pos),6);
        AwaitBuilds();
        Assert.AreEqual(Kind.Shrine,State.Find(4).kind);
        Assert.AreEqual(0,State.Find(3).work);
        Assert.AreEqual(0,State.Find(4).work);
        Assert.LessOrEqual(Vector3.Distance(hero.Pos,State.Find(4).Pos),6);
        Assert.IsTrue(game.map.grid.IsWalkable(hero.Pos));
    }

    [TestCase(Verb.Stop)]
    [TestCase(Verb.Move)]
    public void CancelConstructionRefundsOnlyUnfinishedPlansAndReopensTerrain(Verb cancel)
    {
        Assert.IsEmpty(Send(Verb.Build,Kind.Tower));
        Assert.IsEmpty(Send(Verb.Build,Kind.Barracks,x:-40,z:0));
        Run(30);
        var pos=State.Find(3).Pos;
        Assert.IsFalse(game.map.grid.IsWalkable(pos));
        Assert.IsEmpty(Send(cancel,x:-60,z:0));
        Assert.IsEmpty(State.Find(1).builds);
        Assert.AreEqual(380,State.gold[1]);
        Assert.AreEqual(100,State.essence[1]);
        Assert.IsTrue(game.map.grid.IsWalkable(pos));
        Run(200);
        Assert.AreEqual(2,State.pieces.Count);
        Assert.AreEqual(380,State.gold[1]);
    }

    [Test]
    public void BuildingOnCommandersPositionMovesThemOutOfTheFootprint()
    {
        Assert.IsEmpty(Send(Verb.Build,Kind.Barracks,x:-72,z:0));
        AwaitBuilds();
        Assert.AreEqual(Kind.Barracks,State.Find(3).kind);
        Assert.IsTrue(game.map.grid.IsWalkable(State.Find(1).Pos));
    }

    [Test]
    public void MixedTroopsTrainInOrderBeforeRepeatResumes()
    {
        Assert.IsEmpty(Send(Verb.Build,Kind.Barracks));
        AwaitBuilds();
        Assert.IsEmpty(Send(Verb.Repeat,Kind.Human,3));
        Assert.IsEmpty(Send(Verb.Once,Kind.Orc,3));
        Assert.IsEmpty(Send(Verb.Once,Kind.Archer,3));
        Assert.AreEqual(150,State.gold[1]);
        CollectionAssert.AreEqual(new[]{Kind.Orc,Kind.Archer},State.Find(3).queue);
        Run(360);
        Assert.AreEqual(Kind.Human,State.Find(4).kind);
        Assert.AreEqual(Kind.Orc,State.Find(5).kind);
        Assert.AreEqual(Kind.Archer,State.Find(6).kind);
        Assert.AreEqual(Kind.Human,State.Find(7).kind);
        Assert.IsTrue(State.Find(3).repeat);
        Assert.IsEmpty(Send(Verb.Repeat,Kind.Human,3));
        Assert.IsFalse(State.Find(3).repeat);
        Run(180);
        Assert.AreEqual(8,State.pieces.Count);
    }

    [Test]
    public void CancelTrainingRefundsAllPrepaidRecruitsOnlyOnce()
    {
        Assert.IsEmpty(Send(Verb.Build,Kind.Barracks));
        AwaitBuilds();
        Assert.IsEmpty(Send(Verb.Once,Kind.Orc,3));
        Assert.IsEmpty(Send(Verb.Once,Kind.Orc,3));
        Assert.IsEmpty(Send(Verb.Once,Kind.Archer,3));
        Run(100);
        Assert.AreEqual(Kind.Orc,State.Find(4).kind);
        Assert.IsEmpty(Send(Verb.Stop,actor:3));
        Assert.IsEmpty(Send(Verb.Stop,actor:3));
        Assert.AreEqual(230,State.gold[1]);
        Assert.AreEqual(95,State.essence[1]);
        Run(300);
        Assert.AreEqual(4,State.pieces.Count);
    }

    [Test]
    public void SoloOpponentCanFinish()
    {
        Run(3200,true);
        Assert.AreEqual(2,State.winner);
    }
}
