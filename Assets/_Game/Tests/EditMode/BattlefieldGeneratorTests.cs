using System;
using FantasyRTS.Simulation;
using NUnit.Framework;

public sealed class BattlefieldGeneratorTests
{
    [Test]
    public void DefaultSeedHasStableVersionedFingerprint()
    {
        var settings=new BattlefieldSettings();
        var a=BattlefieldGenerator.Generate(settings);
        var b=BattlefieldGenerator.Generate(settings);
        Assert.AreEqual(2,BattlefieldGenerator.Version);
        Assert.AreEqual(0xFC4D14FBu,a.Fingerprint);
        Assert.AreEqual(a.Fingerprint,b.Fingerprint);
        Assert.AreEqual(512,a.width);
        Assert.AreEqual(512,a.depth);
        settings.seed++;
        Assert.AreNotEqual(settings.seed,a.settings.seed);
        Assert.AreNotEqual(a.Fingerprint,BattlefieldGenerator.Generate(settings).Fingerprint);
    }

    [Test]
    public void RectangularMapUsesWholeCellsAndIndependentMasks()
    {
        var settings=new BattlefieldSettings {widthMetres=384,depthMetres=256,sampleMetres=2};
        var a=BattlefieldGenerator.Generate(settings);
        Assert.AreEqual(192,a.width);
        Assert.AreEqual(128,a.depth);
        foreach (byte[] values in new[]{a.moisture,a.elevation,a.canopy,a.openness})
        {
            Assert.AreEqual(a.width*a.depth,values.Length);
            Assert.Greater(Array.FindAll(values,value=>value>0).Length,0);
        }
        CollectionAssert.AreNotEqual(a.elevation,a.moisture);
    }

    [TestCase(39)]
    [TestCase(1739)]
    [TestCase(int.MinValue)]
    [TestCase(int.MaxValue)]
    public void ClearingsCoverageAndSpatialContinuity(int seed)
    {
        var map=BattlefieldGenerator.Generate(new BattlefieldSettings {seed=seed});
        int[] goals={30,25,13,12,8,7,5};
        for (int i=0;i<goals.Length;i++)
            Assert.AreEqual(goals[i],map.counts[i]*100.0/map.biomes.Length,1.1,((Biome)i).ToString());
        int matches=0,asymmetry=0;
        for (int z=0;z<map.depth;z++)
        for (int x=0;x<map.width;x++)
        {
            int k=z*map.width+x;
            if (x>0 && map.biomes[k]==map.biomes[k-1]) matches++;
            if (map.biomes[k]!=map.biomes[z*map.width+map.width-x-1]) asymmetry++;
            int dx=Math.Min(x,map.width-x)-64,dz=z-256;
            if (dx*dx+dz*dz<=32*32 && map.biomes[k]!=Biome.Meadow) Assert.Fail("Obstructed clearing");
        }
        Assert.Greater(matches,map.biomes.Length*.9);
        Assert.Greater(asymmetry,map.biomes.Length*.2);
    }

    [Test]
    public void CoverageCanBeDisabledAndInvalidInputsAreRejected()
    {
        var settings=new BattlefieldSettings {widthMetres=128,depthMetres=128,enchantedPercent=0,waterPercent=0};
        var map=BattlefieldGenerator.Generate(settings);
        Assert.AreEqual(0,map.counts[(int)Biome.Enchanted]);
        Assert.AreEqual(0,map.counts[(int)Biome.Water]);
        settings.forestPercent=90;
        Assert.Throws<ArgumentException>(()=>BattlefieldGenerator.Generate(settings));
        settings.forestPercent=25;
        settings.navigationMetres=3;
        Assert.Throws<ArgumentException>(()=>BattlefieldGenerator.Generate(settings));
        settings.sampleMetres=0;
        Assert.Throws<ArgumentException>(()=>BattlefieldGenerator.Generate(settings));
    }
}
