using FantasyRTS.Simulation;
using NUnit.Framework;
using System.Linq;

public class BattlefieldNavigationTests
{
    [Test]
    public void HighReliefRoadsAreGradedAndTracksPreserveMineBalance()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{seed=1739});
        var terrain=new BattlefieldLandscape(map,new LandscapeSettings{reliefMetres=48});
        for(int i=0;i<terrain.road.Length;i++)
        {
            if(terrain.road[i]<48 || terrain.water[i]) continue;
            void Check(int j)
            {
                if(terrain.road[j]>=48 && !terrain.water[j])
                    Assert.LessOrEqual(System.Math.Abs(terrain.height[i]-terrain.height[j]),22);
            }
            if(i%map.width>0) Check(i-1);
            if(i>=map.width) Check(i-map.width);
        }
        var nav=new BattlefieldNavigation(terrain);
        Assert.IsTrue(nav.Balanced);
        var costs=nav.costs.ToArray();
        nav.ConnectMines();
        foreach(var vein in nav.veins)
            Assert.Greater(terrain.trail[(int)vein.pos.Z*map.width+(int)vein.pos.X],0);
        var first=terrain.trail.ToArray();
        nav.ConnectMines();
        Assert.IsTrue(first.SequenceEqual(terrain.trail));
        Assert.IsTrue(costs.SequenceEqual(new BattlefieldNavigation(terrain).costs));
        Assert.IsFalse(terrain.water.Where((wet,i)=>wet && terrain.trail[i]>0).Any());
    }

    [TestCase(1739)]
    [TestCase(1743)]
    [TestCase(1746)]
    public void StartsAndFourVeinPairsReachableWithBothNavigationSystems(int seed)
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{seed=seed});
        var terrain=new BattlefieldLandscape(map,new LandscapeSettings());
        var nav=new BattlefieldNavigation(terrain);
        Assert.IsTrue(nav.Balanced);
        var finder=new GridPathfinder(nav.grid);
        Assert.IsTrue(finder.TryFindPath(nav.starts[0],nav.starts[1],out _));
        foreach(var vein in nav.veins)
        {
            Assert.AreEqual(Landmark.Vein,vein.kind);
            foreach(var start in nav.starts)
                Assert.IsTrue(finder.TryFindPath(start,vein.pos,out _));
        }
        foreach(var span in terrain.crossings)
        {
            var p=(span.start+span.end)*(.5f*map.settings.sampleMetres);
            Assert.IsTrue(nav.land.IsWalkable((int)(p.X/nav.grid.CellSize),(int)(p.Y/nav.grid.CellSize)));
        }
        Assert.IsTrue(nav.costs.Contains((byte)0));
        Assert.IsTrue(nav.costs.Contains((byte)4));
    }

    [Test]
    public void OpenRectangleHasNoDecorativeBlockers()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{
            widthMetres=384,waterPercent=0,ridgePercent=0,marshPercent=0});
        var terrain=new BattlefieldLandscape(map,new LandscapeSettings());
        var nav=new BattlefieldNavigation(terrain);
        Assert.AreEqual(192,nav.grid.Width);
        Assert.AreEqual(256,nav.grid.Depth);
        Assert.IsTrue(nav.connected);
        Assert.AreEqual(0,nav.unreachableCells);
        Assert.IsTrue(nav.costs.Contains((byte)3));
        Assert.IsFalse(nav.costs.Contains((byte)0));
    }
}
