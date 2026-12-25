using FantasyRTS.Simulation;
using NUnit.Framework;
using System;
using System.Linq;

public class BattlefieldFireTests
{
    static BattlefieldLandscape Woodland()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{widthMetres=128,depthMetres=128,waterPercent=0});
        var terrain=new BattlefieldLandscape(map,new LandscapeSettings());
        Array.Fill(map.biomes,Biome.Forest);
        Array.Clear(terrain.road,0,terrain.road.Length);
        Array.Fill(terrain.height,(short)100);
        return terrain;
    }

    [Test]
    public void SpreadIsRepeatableAndStopsAtRoadsAndWater()
    {
        var terrain=Woodland();
        for(int z=0;z<128;z++)
        {
            terrain.road[z*128+60]=255;
            terrain.water[z*128+76]=true;
        }
        var a=new BattlefieldFire(terrain);
        var b=new BattlefieldFire(terrain);
        Assert.IsFalse(a.Ignite(60,64));
        Assert.IsFalse(a.Ignite(76,64));
        Assert.IsFalse(a.Ignite(float.NaN,64));
        foreach(var f in new[]{a,b})
        {
            Assert.IsTrue(f.Ignite(68,64));
            Assert.IsFalse(f.Ignite(68,64));
            for(int i=0;i<80;i++) f.Step();
            Assert.Greater(f.Burned,10);
            Assert.AreEqual(0,f.Active.Count);
            Assert.IsFalse(f.Ignite(68,64));
            Assert.IsFalse(f.age.Where((age,i)=>age!=0 && (i%64<=30 || i%64>=38)).Any());
        }
        Assert.IsTrue(a.age.SequenceEqual(b.age));
    }

    [Test]
    public void FireChangesCostsWithoutOpeningObstaclesAndResetRestoresForest()
    {
        var terrain=Woodland();
        var nav=new BattlefieldNavigation(terrain);
        var fire=new BattlefieldFire(terrain);
        uint Cost()
        {
            for(int d=0;d<8;d++)
            {
                NavigationDirections.TryOffset((NavigationDirection)d,out int dx,out int dz);
                if(dx==1 && dz==0 && nav.land.TryGetTransitionCost(31,32,(NavigationDirection)d,out uint c)) return c;
            }
            throw new InvalidOperationException();
        }
        Assert.AreEqual(30,Cost());
        Assert.IsTrue(fire.Ignite(64,64,0));
        nav.ApplyFire(fire);
        Assert.AreEqual(90,Cost());
        for(int i=0;i<BattlefieldFire.BurnSteps;i++) { fire.Step(); nav.ApplyFire(fire); }
        Assert.AreEqual(20,Cost());
        Assert.AreEqual(1,fire.Burned);
        fire.Reset();
        nav.ApplyFire(fire,true);
        Assert.AreEqual(30,Cost());
        Assert.IsTrue(nav.grid.IsWalkable(32,32));
    }
}
