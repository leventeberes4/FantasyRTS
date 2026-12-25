using FantasyRTS.Simulation;
using NUnit.Framework;
using System.Linq;

public class BattlefieldLandscapeTests
{
    [Test]
    public void RidgeReliefCreatesSteepFacesAndPreservesDryCrossingEnds()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{seed=1739});
        var low=new BattlefieldLandscape(map,new LandscapeSettings{reliefMetres=12});
        var high=new BattlefieldLandscape(map,new LandscapeSettings{reliefMetres=48});
        int faces=0;
        for(int i=map.width;i<map.biomes.Length;i++)
        {
            if(high.ridge[i]==0 || high.water[i] || high.road[i]>0) continue;
            if(high.height[i]>low.height[i] && System.Math.Abs(high.height[i]-high.height[i-map.width])>200)
                faces++;
        }
        Assert.Greater(faces,100);
        foreach(var land in new[]{low,high})
        {
            Assert.IsNotEmpty(land.crossings);
            foreach(var crossing in land.crossings)
            {
                Assert.IsFalse(land.water[land.Sample(crossing.start)]);
                Assert.IsFalse(land.water[land.Sample(crossing.end)]);
            }
        }
    }

    [TestCase(1743,BattlefieldLayout.Plains,WaterMode.Ponds,1)]
    [TestCase(1744,BattlefieldLayout.Woodland,WaterMode.River,4)]
    [TestCase(1739,BattlefieldLayout.BrokenRidges,WaterMode.River,7)]
    public void SeedChangesGeographyAndRoadNetwork(int seed,BattlefieldLayout layout,WaterMode water,int roads)
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{seed=seed});
        Assert.AreEqual(layout,map.layout);
        Assert.AreEqual(water,map.waterMode);
        var land=new BattlefieldLandscape(map,new LandscapeSettings());
        Assert.AreEqual(roads,land.roads.Count);
        if(layout==BattlefieldLayout.Plains)
        {
            Assert.IsEmpty(land.crossings);
            Assert.IsTrue(land.water.Any(x=>x));
            // Largest axis-aligned square of contiguous meadow or farmland.
            var row=new int[map.width+1];
            int largest=0;
            for(int z=0;z<map.depth;z++)
            {
                int diagonal=0;
                for(int x=1;x<=map.width;x++)
                {
                    int above=row[x];
                    var biome=map.biomes[z*map.width+x-1];
                    row[x]=biome==Biome.Meadow || biome==Biome.Farmland
                        ? 1+System.Math.Min(diagonal,System.Math.Min(above,row[x-1])) : 0;
                    diagonal=above;
                    largest=System.Math.Max(largest,row[x]);
                }
            }
            Assert.GreaterOrEqual(largest,96);
        }
    }

    [Test]
    public void ExplicitDryWoodlandOverridesAutomaticLayoutAndWater()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{
            seed=1743,layout=BattlefieldLayout.Woodland,waterMode=WaterMode.Dry});
        var land=new BattlefieldLandscape(map,new LandscapeSettings());
        Assert.AreEqual(4,land.roads.Count);
        Assert.IsFalse(land.water.Any(x=>x));
        Assert.IsEmpty(land.crossings);
    }

    [Test]
    public void SameSeedReproducesSurfaceAndLeavesMasksIntact()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings());
        var before=map.Fingerprint;
        var a=new BattlefieldLandscape(map,new LandscapeSettings());
        var b=new BattlefieldLandscape(map,new LandscapeSettings());
        Assert.AreEqual(before,map.Fingerprint);
        Assert.IsTrue(a.height.SequenceEqual(b.height));
        Assert.IsTrue(a.road.SequenceEqual(b.road));
        Assert.IsTrue(a.parcels.SequenceEqual(b.parcels));
        Assert.IsTrue(a.parcels.Distinct().Count()>5);
        Assert.IsTrue(a.height.Max()>1000);
        Assert.IsFalse(a.height.Where((y,i)=>(y<=0)!=a.water[i]).Any());
    }

    [Test]
    public void CrossingsJoinDryApproaches()
    {
        var data=new BattlefieldLandscape(BattlefieldGenerator.Generate(new BattlefieldSettings()),new LandscapeSettings());
        Assert.AreEqual(7,data.roads.Count);
        Assert.IsTrue(data.crossings.Exists(c=>c.ford));
        Assert.IsTrue(data.crossings.Exists(c=>!c.ford));
        foreach(var c in data.crossings)
        foreach(var p in new[]{c.start,c.end})
        {
            Assert.IsFalse(data.water[data.Sample(p)]);
            Assert.Greater(data.road[data.Sample(p)],0);
        }
    }

    [Test]
    public void DryRectangleHasNoStreamOrBridge()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{waterPercent=0,widthMetres=384});
        var data=new BattlefieldLandscape(map,new LandscapeSettings());
        Assert.IsFalse(data.water.Any(x=>x));
        Assert.IsEmpty(data.crossings);
        Assert.Throws<System.ArgumentOutOfRangeException>(()=>new BattlefieldLandscape(map,new LandscapeSettings{plotMetres=0}));
    }
}
