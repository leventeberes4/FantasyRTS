using System.Numerics;
using FantasyRTS.Simulation;
using NUnit.Framework;

public class WildfireTests
{
    [TestCase(Landmark.Field)]
    [TestCase(Landmark.Forest)]
    public void CastingBurnsOnlyTheSelectedSideAndConsumesEssenceOnce(Landmark type)
    {
        var map=new FrontierMap(23);
        var state=new BattleState();
        int i=map.sites.FindIndex(s=>s.kind==type);
        var site=map.sites[i];
        var mage=new ArmyPiece {kind=Kind.Mage,owner=1,x=site.pos.X,z=site.pos.Z,hp=55};
        Assert.IsEmpty(Wildfire.Cast(state,map,mage,site.pos));
        Assert.IsFalse(Wildfire.Ignite(state,map,site.pos));
        Assert.AreEqual(88,state.essence[1]);
        Assert.AreEqual(1,state.fires.Count);
        state.tick=Wildfire.Duration-1;
        Assert.IsFalse(Wildfire.Advance(state,map));
        if (type==Landmark.Forest) Assert.IsFalse(map.grid.IsWalkable(site.pos));
        state.tick++;
        Assert.AreEqual(type==Landmark.Forest,Wildfire.Advance(state,map));
        Assert.IsTrue(map.grid.IsWalkable(site.pos));
        if (type==Landmark.Forest) Assert.IsFalse(map.grid.IsWalkable(map.sites[i+1].pos));
    }

    [Test]
    public void BurningRightForestLeavesItsMirrorIntact()
    {
        var map=new FrontierMap(17);
        var state=new BattleState();
        int right=map.sites.FindIndex(s=>s.kind==Landmark.Forest && s.pos.X>0);
        Assert.IsTrue(Wildfire.Ignite(state,map,map.sites[right].pos));
        Assert.AreEqual(right,state.fires[0].site);
        state.tick=Wildfire.Duration;
        Assert.IsTrue(Wildfire.Advance(state,map));
        Assert.IsTrue(map.grid.IsWalkable(map.sites[right].pos));
        Assert.IsFalse(map.grid.IsWalkable(map.sites[right-1].pos));
    }

    [Test]
    public void InvalidTargetsAndRangeDoNotSpendEssence()
    {
        var map=new FrontierMap(66);
        var state=new BattleState();
        var dragon=new ArmyPiece {kind=Kind.Dragon,owner=1,x=72,hp=120};
        Assert.IsNotEmpty(Wildfire.Cast(state,map,dragon,map.sites[1].pos));
        Assert.IsNotEmpty(Wildfire.Cast(state,map,dragon,new Vector3(-75,0,20)));
        Assert.IsEmpty(state.fires);
        Assert.AreEqual(100,state.essence[1]);
    }
}
