using System.Reflection;

using Engine.Core.Mathematics;

using Game.Blocks;
using Game.Network.Handling;
using Game.Network.Transport;
using Game.Subsystems;
using Game.Terrains;
using Game.Terrains.Distribution;
using Game.Terrains.Lighting;
using Game.World;

using Survivalcraft.Test.Fixtures;
using Survivalcraft.Test.Modding;

using EngineRandom = Engine.Core.Mathematics.Random;

namespace Survivalcraft.Test.Subsystems;

[Collection(ConfigFileCollection.Name)]
public sealed class SubsystemPickablesPresentationTest
{
    [Fact]
    public void EffectListenersDoNotChangeTheExistingRandomPitchAndCreationVelocitySequence()
    {
        var silent = new SubsystemPickables();
        var observed = new SubsystemPickables();
        RandomOf(silent).Seed(12345);
        RandomOf(observed).Seed(12345);
        var effects = new List<PickableEffect>();
        observed.EffectRequested += effects.Add;
        var first = new Pickable { SplashGenerated = false, Position = new Vector3(1, 2, 3) };
        var second = new Pickable { SplashGenerated = false, Position = first.Position };
        using var water = new WaterBlock();
        Assert.True(FluidContact(silent, first, water));
        Assert.True(FluidContact(observed, second, water));
        var expected = new EngineRandom(12345);
        var pitch = expected.Float(-0.2f, 0.2f);
        var velocity = new Vector3(expected.Float(-0.5f, 0.5f), expected.Float(1f, 1.2f), expected.Float(-0.5f, 0.5f));
        Assert.Equal(new PickableEffect(PickableEffectKind.WaterEntry, first.Position, pitch), Assert.Single(effects));
        var unobservedItem = silent.CreatePickable(1, 1, 1, Vector3.Zero, null, null)!;
        var observedItem = observed.CreatePickable(1, 1, 1, Vector3.Zero, null, null)!;
        Assert.Equal(velocity, unobservedItem.Velocity);
        Assert.Equal(unobservedItem.Velocity, observedItem.Velocity);
        Assert.Equal(expected.State, RandomOf(silent).State);
        Assert.Equal(RandomOf(silent).State, RandomOf(observed).State);
    }

    [Fact]
    public void FluidEntryKeepsItsInitialLatchResetAndOneEntrySemantics()
    {
        var rules = new SubsystemPickables();
        var pickable = new Pickable();
        var effects = new List<PickableEffect>();
        rules.EffectRequested += effects.Add;
        using var magma = new MagmaBlock();
        Assert.False(FluidContact(rules, pickable, magma));
        Assert.False(FluidContact(rules, pickable, null));
        Assert.True(FluidContact(rules, pickable, magma));
        Assert.False(FluidContact(rules, pickable, magma));
        Assert.Equal(PickableEffectKind.MagmaEntry, Assert.Single(effects).Kind);
        Assert.True(pickable.SplashGenerated);
    }

    [Fact]
    public void RepeatedRemovalPackagesEmitTheCollectionFactOnlyOnce()
    {
        using var project = new RuntimeTestProject(RuntimeSide.Client);
        var rules = new SubsystemPickables();
        project.AddSubsystem(rules);
        var item = rules.CreatePickable(7, 1, 1, new Vector3(1, 2, 3), Vector3.Zero, null)!;
        var effects = new List<PickableEffect>();
        rules.EffectRequested += effects.Add;
        var runtime = WorldRuntimeContext.For(project);
        var context = new PackageReceiveContext(
            Game.Network.WorldNetworkBinding.For(runtime).RequireNode(),
            runtime,
            null
        );
        var removed = new PickableRemovedPackage { Id = item.Id, PlaySound = true };
        var handler = new PickablePackageHandler();
        handler.Handle(removed, context);
        handler.Handle(removed, context);
        Assert.Equal(new PickableEffect(PickableEffectKind.Collected, item.Position, -0.4f), Assert.Single(effects));
        Assert.Empty(rules.Pickables);
        Assert.Equal(0, Game.Network.WorldNetworkBinding.For(runtime).RequireNode().PendingPackageCount);
    }

    [Fact]
    public void LightingCacheTracksRealObjectLifetimeAndDisposeUnsubscribesOnce()
    {
        var rules = new SubsystemPickables();
        var item = rules.CreatePickable(7, 1, 1, Vector3.Zero, Vector3.Zero, null)!;
        var presentation = new SubsystemPickablesPresentation();
        typeof(SubsystemPickablesPresentation).GetField("_pickables", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(presentation, rules);
        var subscribe = typeof(SubsystemPickablesPresentation).GetMethod(
            "Subscribe",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;
        subscribe.Invoke(presentation, null);
        subscribe.Invoke(presentation, null);
        Assert.Single(Event(rules, "PickableRemoved")!.GetInvocationList());
        Assert.Single(Event(rules, "EffectRequested")!.GetInvocationList());
        var cache = (Dictionary<Pickable, float>)typeof(SubsystemPickablesPresentation)
            .GetField("_lightSamples", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(presentation)!;
        cache.Add(item, 12);
        item.Light = 3;
        Assert.True(rules.RemovePickable(item));
        Assert.Empty(cache);
        var replacement = rules.CreatePickable(7, 1, 1, Vector3.Zero, Vector3.Zero, null)!;
        Assert.NotSame(item, replacement);
        Assert.False(cache.ContainsKey(replacement));
        Assert.Equal(3, item.Light);
        presentation.Dispose();
        presentation.Dispose();
        presentation.Draw(null!, 10);
        Assert.Null(Event(rules, "PickableRemoved"));
        Assert.Null(Event(rules, "EffectRequested"));
        rules.NotifyPickableCollected(replacement);
        Assert.True(rules.RemovePickable(replacement));
    }

    [Fact]
    public void DugOpaqueCellUnderOpenSkySamplesNeighborSkyLightBeforeLightUpload()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        world.Catalog.Blocks[0].LightAttenuation = 0;
        world.Catalog.Blocks[3].Transparent = false;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.HasContents = true;
        var stale = CreateSnapshot((5, 65, 5, new TerrainLightChannels(15, 0)));

        // Confirmed dig: cell is air while displayed light still holds pre-dig zero.
        chunk.SetCellValueFast(5, 64, 5, 0);
        var confirmed = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            chunk,
            stale,
            _ => stale,
            5,
            64,
            5
        );
        Assert.Equal(new TerrainLightChannels(15, 0), confirmed);

        // Local predicted dig: authoritative cell is still opaque while visual cell is predicted air.
        chunk.SetCellValueFast(5, 64, 5, 3);
        var prediction = new ClientTerrainPrediction(terrain, _ => { });
        Assert.NotEqual(0, prediction.Begin(new Point3(5, 64, 5), 3, 0, 0));
        var predicted = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            chunk,
            stale,
            _ => stale,
            5,
            64,
            5
        );
        Assert.Equal(new TerrainLightChannels(15, 0), predicted);
    }

    [Fact]
    public void DugOpaqueCellAtChunkBorderSamplesAdjacentChunkDisplayedLight()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        world.Catalog.Blocks[0].LightAttenuation = 0;
        world.Catalog.Blocks[3].Transparent = false;
        using var terrain = new Terrain();
        var left = terrain.AllocateChunk(0, 0);
        var right = terrain.AllocateChunk(1, 0);
        left.HasContents = true;
        right.HasContents = true;
        left.SetCellValueFast(15, 65, 4, 3);
        left.SetCellValueFast(15, 64, 4, 0);
        var leftLight = new TerrainLightSnapshot(default);
        var rightLight = CreateSnapshot((0, 64, 4, new TerrainLightChannels(10, 12)));

        var sampled = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            left,
            leftLight,
            target => ReferenceEquals(target, right) ? rightLight : leftLight,
            15,
            64,
            4
        );
        Assert.Equal(new TerrainLightChannels(9, 11), sampled);
    }

    [Fact]
    public void RapidVerticalDigFindsSkyLightThroughStaleTransparentCellsAbove()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        world.Catalog.Blocks[0].LightAttenuation = 0;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.HasContents = true;
        chunk.SetCellValueFast(4, 64, 4, 0);
        chunk.SetCellValueFast(4, 65, 4, 0);
        var stale = CreateSnapshot((4, 66, 4, new TerrainLightChannels(15, 0)));

        var sampled = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            chunk,
            stale,
            _ => stale,
            4,
            64,
            4
        );
        Assert.Equal(new TerrainLightChannels(15, 0), sampled);
    }

    [Fact]
    public void SealedDarkCaveDoesNotLeakSkyLightThroughOpaqueCeiling()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        world.Catalog.Blocks[0].LightAttenuation = 0;
        world.Catalog.Blocks[3].Transparent = false;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.HasContents = true;
        chunk.SetCellValueFast(4, 64, 4, 0);
        chunk.SetCellValueFast(4, 65, 4, 3);
        var light = CreateSnapshot((4, 66, 4, new TerrainLightChannels(15, 0)));

        var sampled = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            chunk,
            light,
            _ => light,
            4,
            64,
            4
        );
        Assert.Equal(default, sampled);
    }

    [Fact]
    public void OpaqueCellDoesNotLeakNeighborLightIntoSolidBlock()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        world.Catalog.Blocks[3].Transparent = false;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.HasContents = true;
        chunk.SetCellValueFast(4, 64, 4, 3);
        var light = CreateSnapshot(
            (4, 65, 4, new TerrainLightChannels(15, 15)),
            (5, 64, 4, new TerrainLightChannels(15, 15))
        );

        var sampled = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            chunk,
            light,
            _ => light,
            4,
            64,
            4
        );
        Assert.Equal(default, sampled);
    }

    [Fact]
    public void NonZeroDisplayedLightIsReturnedWithoutPerturbation()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.HasContents = true;
        var expected = new TerrainLightChannels(0, 15);
        var light = CreateSnapshot(
            (4, 64, 4, expected),
            (4, 65, 4, new TerrainLightChannels(15, 15))
        );

        var sampled = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            chunk,
            light,
            _ => light,
            4,
            64,
            4
        );
        Assert.Equal(expected, sampled);
    }

    [Fact]
    public void AttenuatingTransparentBlockRespectsVerticalAndSideAttenuation()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        world.Catalog.Blocks[3].Transparent = false;
        world.Catalog.Blocks[18].Transparent = true;
        world.Catalog.Blocks[18].LightAttenuation = 2;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.HasContents = true;
        chunk.SetCellValueFast(4, 64, 4, 18);

        var skyLight = CreateSnapshot((4, 65, 4, new TerrainLightChannels(15, 0)));
        var underSky = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            chunk,
            skyLight,
            _ => skyLight,
            4,
            64,
            4
        );
        Assert.Equal(new TerrainLightChannels(13, 0), underSky);

        chunk.SetCellValueFast(4, 65, 4, 3);
        var sideLight = CreateSnapshot((5, 64, 4, new TerrainLightChannels(10, 12)));
        var fromSide = SubsystemPickablesPresentation.SampleDisplayedCellLight(
            terrain,
            world.Catalog,
            chunk,
            sideLight,
            _ => sideLight,
            4,
            64,
            4
        );
        Assert.Equal(new TerrainLightChannels(7, 9), fromSide);
    }

    [Fact]
    public void PickableInsideOpaqueBlockSamplesAdjacentTransparentDisplayedLight()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        world.Catalog.Blocks[3].Transparent = false;
        using var terrain = new Terrain();
        var left = terrain.AllocateChunk(0, 0);
        var right = terrain.AllocateChunk(1, 0);
        left.HasContents = true;
        right.HasContents = true;
        left.SetCellValueFast(14, 64, 4, 3);
        left.SetCellValueFast(15, 64, 4, 3);
        right.SetCellValueFast(0, 64, 4, 0);
        var leftLight = new TerrainLightSnapshot(default);
        var rightLight = CreateSnapshot((0, 64, 4, new TerrainLightChannels(14, 10)));

        Assert.Equal(
            default,
            SubsystemPickablesPresentation.SampleDisplayedCellLight(
                terrain,
                world.Catalog,
                left,
                leftLight,
                target => ReferenceEquals(target, right) ? rightLight : leftLight,
                15,
                64,
                4
            )
        );
        var sampled = SubsystemPickablesPresentation.SamplePickableCellLight(
            terrain,
            world.Catalog,
            left,
            leftLight,
            target => ReferenceEquals(target, right) ? rightLight : leftLight,
            15,
            64,
            4
        );
        Assert.Equal(new TerrainLightChannels(14, 10), sampled);
    }

    [Fact]
    public void PickableBuriedInDarkOpaqueNeighborhoodRemainsDark()
    {
        using var world = new WorldCatalogScope();
        world.Catalog.Blocks[0].Transparent = true;
        world.Catalog.Blocks[3].Transparent = false;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.HasContents = true;
        chunk.SetCellValueFast(4, 64, 4, 3);
        chunk.SetCellValueFast(4, 65, 4, 3);
        chunk.SetCellValueFast(4, 63, 4, 3);
        chunk.SetCellValueFast(3, 64, 4, 3);
        chunk.SetCellValueFast(5, 64, 4, 0);
        chunk.SetCellValueFast(4, 64, 3, 3);
        chunk.SetCellValueFast(4, 64, 5, 3);
        var light = CreateSnapshot((6, 64, 4, new TerrainLightChannels(15, 12)));

        var sampled = SubsystemPickablesPresentation.SamplePickableCellLight(
            terrain,
            world.Catalog,
            chunk,
            light,
            _ => light,
            4,
            64,
            4
        );
        Assert.Equal(default, sampled);
    }

    private static TerrainLightSnapshot CreateSnapshot(params (int X, int Y, int Z, TerrainLightChannels Light)[] cells)
    {
        var values = new byte[65536];
        foreach (var (x, y, z, light) in cells)
        {
            values[TerrainChunk.CalculateCellIndex(x & 15, y, z & 15)] = light.Packed;
        }

        return TerrainLightSnapshot.Capture(values);
    }

    private static Delegate? Event(SubsystemPickables rules, string name)
    {
        return (Delegate?)typeof(SubsystemPickables).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(rules);
    }

    private static EngineRandom RandomOf(SubsystemPickables rules)
    {
        return (EngineRandom)typeof(SubsystemPickables).GetField(
                "_random",
                BindingFlags.Instance | BindingFlags.NonPublic
            )!
            .GetValue(rules)!;
    }

    private static bool FluidContact(SubsystemPickables rules, Pickable item, FluidBlock? fluid)
    {
        return (bool)typeof(SubsystemPickables).GetMethod(
                "UpdateFluidContact",
                BindingFlags.Instance | BindingFlags.NonPublic
            )!
            .Invoke(rules, [item, fluid])!;
    }
}
