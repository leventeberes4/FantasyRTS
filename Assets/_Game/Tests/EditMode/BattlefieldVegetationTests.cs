using FantasyRTS.Simulation;
using NUnit.Framework;
using System.Linq;

public class BattlefieldVegetationTests
{
    [Test]
    public void GladesStayOpenAndShrubsFollowWoodlandMargins()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{seed=1739});
        var terrain=new BattlefieldLandscape(map,new LandscapeSettings());
        var nav=new BattlefieldNavigation(terrain);
        nav.ConnectMines();
        int gaps=0,shrubs=0;
        for(int i=0;i<map.biomes.Length;i++)
            if(map.biomes[i]==Biome.Forest && terrain.woodland[i]==0 && !terrain.water[i]) gaps++;
        foreach(var plant in BattlefieldVegetation.Generate(terrain))
        {
            int i=terrain.Sample(new System.Numerics.Vector2(plant.x,plant.z));
            if(BattlefieldVegetation.Tree(plant.kind)) Assert.Greater(terrain.woodland[i],0);
            if(plant.kind!=Flora.Shrub) continue;
            Assert.That((int)terrain.woodland[i],Is.InRange(1,239));
            Assert.AreEqual(0,terrain.RoadCoverage(i));
            Assert.IsFalse(terrain.water[i]);
            if(map.biomes[i]==Biome.Meadow) shrubs++;
        }
        Assert.Greater(gaps,300);
        Assert.Greater(shrubs,50);
    }

    [TestCase(1739)]
    [TestCase(1743)]
    [TestCase(1744)]
    public void StrategicCrownFootprintsCoverWoodlandWithoutFillingOpenGround(int seed)
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings{seed=seed});
        var land=new BattlefieldLandscape(map,new LandscapeSettings());
        new BattlefieldNavigation(land).ConnectMines();
        var cover=new bool[map.biomes.Length];
        int trees=0;
        foreach(var p in BattlefieldVegetation.Generate(land))
        {
            if(!BattlefieldVegetation.Tree(p.kind)) continue;
            trees++;
            int i=land.Sample(new System.Numerics.Vector2(p.x,p.z));
            Assert.AreEqual(BattlefieldVegetation.MagicalTree(p.kind) ? Biome.Enchanted : Biome.Forest,map.biomes[i]);
            Assert.AreEqual(0,land.RoadCoverage(i));
            // Project the outer crown radii of the strategic meshes at 1 m resolution.
            float r=p.height*BattlefieldVegetation.CrownRadius(p.kind);
            for(int z=System.Math.Max(0,(int)(p.z-r));z<map.depth && z<=p.z+r;z++)
            for(int x=System.Math.Max(0,(int)(p.x-r));x<map.width && x<=p.x+r;x++)
                if((x-p.x)*(x-p.x)+(z-p.z)*(z-p.z)<=r*r) cover[z*map.width+x]=true;
        }
        int samples=0,covered=0;
        for(int i=0;i<cover.Length;i++)
        {
            if(map.biomes[i]!=Biome.Forest || land.RoadCoverage(i)>0 || land.water[i]) continue;
            samples++;
            if(cover[i]) covered++;
        }
        Assert.Greater(samples,0);
        Assert.Greater(covered,.93*samples);
        Assert.Less(trees,7000);
    }

    [Test]
    public void CoverIsRepeatableAndLeavesRoadAndWaterSamplesFree()
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings());
        var land=new BattlefieldLandscape(map,new LandscapeSettings());
        var plants=BattlefieldVegetation.Generate(land).ToArray();
        Assert.IsTrue(plants.SequenceEqual(BattlefieldVegetation.Generate(land)));
        Assert.Greater(plants.Count(p=>p.kind==Flora.Spruce),500);
        foreach(Flora kind in System.Enum.GetValues(typeof(Flora)))
            Assert.IsTrue(plants.Any(p=>p.kind==kind),kind.ToString());
        foreach(var p in plants)
        {
            int i=land.Sample(new System.Numerics.Vector2(p.x,p.z)/map.settings.sampleMetres);
            if(land.water[i] || land.road[i]>0) Assert.Fail("Occupied road or water at "+i);
        }
    }

    [Test]
    public void NoWoodlandOrMarshLeavesOpenGround()
    {
        var settings=new BattlefieldSettings{forestPercent=0,enchantedPercent=0,marshPercent=0};
        var land=new BattlefieldLandscape(BattlefieldGenerator.Generate(settings),new LandscapeSettings());
        Assert.IsFalse(BattlefieldVegetation.Generate(land).Any());
    }
}
