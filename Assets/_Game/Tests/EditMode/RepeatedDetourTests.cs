using FantasyRTS.Simulation;
using NUnit.Framework;
using System.Numerics;

public class RepeatedDetourTests
{
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void RepeatedOrdersKeepMovingAroundWall(int pattern)
    {
        var grid=new NavigationGrid(40,24,2,Vector3.Zero);
        for(int z=3;z<18;z++) grid.TrySetBlocked(14,z);
        var world=new NavigationWorld(grid);
        var layout=new SectorLayout(40,24,8,8);
        var topology=new SectorTopologyBuilder(layout).Build(world.BuildProfileSnapshot(0));
        var units=new UnitRegistry();
        var clock=new SimulationClock();
        int id=units.Register(1,new Vector3(15,0,23),100,100,6);
        int[] selection=pattern==3 ? new[]{id,units.Register(1,new Vector3(15,0,29),100,100,6)} : new[]{id};
        using var planner=new NavigationPlanner(units,world,1,new[]{topology},new NavigationFieldCache());
        planner.EnableFirstStep(4096);
        var commands=new MoveCommandQueue(units,clock,false);
        commands.ConfigurePlanner(planner);
        int accepted=0;
        commands.GroupAccepted+=(owner,slots,tick)=>{accepted++; planner.AcceptGroup(owner,slots,tick);};
        using var movement=new MovementSystem(units,clock,planner,new NavigationWorkBudget(33,19,3,2),subscribeToClock:false);
        Vector3 target=default;
        int stalled=0;
        for(int tick=1;tick<=350;tick++)
        {
            units.TryGet(id,out var before);
            if(tick<=100)
            {
                float offset=pattern==0 ? 0 : pattern==2 ? 2 : .3f;
                target=new Vector3(53+tick%2*offset,0,23);
                commands.TrySubmit(new MoveCommand(1,selection,target));
            }
            commands.ProcessTick(tick);
            movement.ProcessTick(tick);
            units.TryGet(id,out var after);
            Assert.IsTrue(world.IsSegmentTraversable(0,before.Position,after.Position));
            if(tick<=100 && before.Position==after.Position) stalled++;
            if(tick==1) Assert.AreNotEqual(before.Position,after.Position);
        }
        Assert.AreEqual(0,stalled);
        if(pattern!=2) Assert.AreEqual(1,accepted);
        units.TryGet(id,out var final);
        if(pattern==3)
        {
            units.TryGet(selection[1],out var second);
            Assert.Less(Vector3.Distance(target,second.Position),4);
            Assert.Less(Vector3.Distance(target,final.Position),4);
        }
        else Assert.AreEqual(target,final.Position);
    }
}
