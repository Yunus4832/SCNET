using System.Reflection;

using Engine.Core.Mathematics;

using EntitySystem.TemplatesDatabase;

using Game.Protocol.Serialization;
using Game.Protocol.Terrain;
using Game.Subsystems;
using Game.Subsystems.Behavior;
using Game.Terrains;
using Game.Terrains.Distribution;
using Game.Terrains.Execution;
using Game.Terrains.Lighting;
using Game.World;

using Survivalcraft.Test.Modding;

namespace Survivalcraft.Test.Terrains;

[Collection(ConfigFileCollection.Name)]
public sealed class ClientTerrainConfirmationTest
{
    [Fact]
    public void MatchingPredictionConfirmationPreservesHeightAndLightRequests()
    {
        using var scope = new WorldCatalogScope(RuntimeSide.Client);
        scope.Catalog.Blocks[0].Transparent = true;
        scope.Catalog.Blocks[3].Transparent = false;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.SetCellValueFast(15, 64, 15, 3);
        var subsystem = new SubsystemTerrain { Terrain = terrain };
        scope.Project.AddSubsystem(subsystem);
        typeof(SubsystemTerrain).GetProperty(nameof(SubsystemTerrain.CellAuthority))!
            .SetValue(subsystem, new TerrainCellAuthority(terrain));
        using var scheduler = new TerrainComputationScheduler(
            subsystem,
            new TerrainLightingCalculator(terrain, scope.Catalog, true, _ => true)
        );
        typeof(SubsystemTerrain).GetProperty(nameof(SubsystemTerrain.Computations))!.SetValue(subsystem, scheduler);
        var behaviors = new SubsystemBlockBehaviors();
        scope.Project.AddSubsystem(behaviors);
        behaviors.Load(new ValuesDictionary());
        typeof(SubsystemTerrain).GetField("_subsystemBlockBehaviors", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(subsystem, behaviors);
        var prediction = new ClientTerrainPrediction(
            terrain,
            cell => scheduler.InvalidateContentNeighborhood(terrain.GetChunkAtCell(cell.X, cell.Z, false)!.Coords, 1)
        );
        typeof(SubsystemTerrain).GetProperty(nameof(SubsystemTerrain.CellPrediction))!.SetValue(subsystem, prediction);
        prediction.Begin(new Point3(15, 64, 15), 3, 0, 0);
        TerrainMeshTestData.PrepareLighting(chunk);
        var request = chunk.DerivedRevisions.Capture();
        var revision = subsystem.TerrainInteractionRevision;
        subsystem.ChangeCellNet(15, 64, 15, 0);
        Assert.Equal(0, terrain.GetCellValue(15, 64, 15));
        Assert.False(prediction.IsPending(new Point3(15, 64, 15)));
        Assert.Equal(request, chunk.DerivedRevisions.Capture());
        Assert.True(chunk.HasCurrentHeightData);
        Assert.True(chunk.HasCurrentLight);
        Assert.Equal(revision, subsystem.TerrainInteractionRevision);
    }

    [Fact]
    public void ReplicaDeltaConfirmingPredictionInvalidatesStaleVersionLightingUntilMatchingLightArrives()
    {
        using var scope = new WorldCatalogScope(RuntimeSide.Client);
        scope.Catalog.Blocks[0].Transparent = true;
        scope.Catalog.Blocks[3].Transparent = false;
        using var terrain = new Terrain();
        var chunk = terrain.AllocateChunk(0, 0);
        chunk.SetCellValueFast(8, 2, 8, 3);
        chunk.NetworkContentVersion = 10;
        var subsystem = new SubsystemTerrain { Terrain = terrain };
        scope.Project.AddSubsystem(subsystem);
        typeof(SubsystemTerrain).GetProperty(nameof(SubsystemTerrain.CellAuthority))!
            .SetValue(subsystem, new TerrainCellAuthority(terrain));
        using var scheduler = new TerrainComputationScheduler(
            subsystem,
            new TerrainLightingCalculator(terrain, scope.Catalog, true, _ => true)
        );
        typeof(SubsystemTerrain).GetProperty(nameof(SubsystemTerrain.Computations))!.SetValue(subsystem, scheduler);
        var behaviors = new SubsystemBlockBehaviors();
        scope.Project.AddSubsystem(behaviors);
        behaviors.Load(new ValuesDictionary());
        typeof(SubsystemTerrain).GetField("_subsystemBlockBehaviors", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(subsystem, behaviors);
        var replicaLighting = new TerrainReplicaLighting(terrain, _ => true);
        typeof(SubsystemTerrain).GetProperty(nameof(SubsystemTerrain.ReplicaLighting))!
            .SetValue(subsystem, replicaLighting);
        var applyDelta = (Action<TerrainCellDelta>)Delegate.CreateDelegate(
            typeof(Action<TerrainCellDelta>),
            subsystem,
            "ApplyReplicaCellDelta"
        );
        var deltas = new ClientTerrainDeltaCoordinator(terrain, applyDelta);
        typeof(SubsystemTerrain).GetProperty(nameof(SubsystemTerrain.ClientTerrainDeltas))!
            .SetValue(subsystem, deltas);
        var prediction = new ClientTerrainPrediction(
            terrain,
            cell => scheduler.InvalidateContentNeighborhood(terrain.GetChunkAtCell(cell.X, cell.Z, false)!.Coords, 1)
        );
        typeof(SubsystemTerrain).GetProperty(nameof(SubsystemTerrain.CellPrediction))!.SetValue(subsystem, prediction);
        TerrainMeshTestData.PrepareLighting(chunk);

        var allocation = new ChunkAllocationId(chunk.Coords, chunk.AllocationGeneration);
        var v10Samples = new byte[chunk.Cells.Length];
        v10Samples[TerrainChunk.CalculateCellIndex(8, 3, 8)] = new TerrainLightChannels(0, 12).Packed;
        var v10Light = TerrainLightSnapshot.Capture(v10Samples);
        var v11Samples = new byte[chunk.Cells.Length];
        v11Samples[TerrainChunk.CalculateCellIndex(8, 3, 8)] = new TerrainLightChannels(0, 12).Packed;
        v11Samples[TerrainChunk.CalculateCellIndex(8, 2, 8)] = new TerrainLightChannels(0, 11).Packed;
        var v11Light = TerrainLightSnapshot.Capture(v11Samples);

        Assert.True(replicaLighting.Receive(TerrainLightSectionsCodec.Capture(allocation, 10, 1, 0, v10Light, null)));
        Assert.Single(replicaLighting.Drain());
        Assert.True(chunk.HasCurrentLight);
        Assert.False(chunk.HasPendingLightColumn(8, 8));

        var cell = new Point3(8, 2, 8);
        Assert.NotEqual(0, prediction.Begin(cell, 3, 0, 0));
        Assert.True(chunk.HasPendingLightColumn(8, 8));
        Assert.False(chunk.HasCurrentLight);

        // Background height preparation + drain between prediction and delta re-publishes version 10 while keeping the pending column bit.
        scheduler.PrepareHeightsSynchronously([chunk], TimeSpan.FromSeconds(1));
        Assert.True(chunk.HasCurrentHeightData);
        Assert.Single(replicaLighting.Drain());
        Assert.True(chunk.HasCurrentLight);
        Assert.True(chunk.HasPendingLightColumn(8, 8));

        // Version 10 -> 11 delta arrives on Control before version 11 lighting arrives on Bulk.
        Assert.Equal(TerrainDeltaApplyResult.Applied, deltas.Receive(new TerrainCellDelta(cell, 0, 10, 11)));
        Assert.Equal(11, chunk.NetworkContentVersion);
        Assert.False(prediction.IsPending(cell));
        Assert.Equal(0, chunk.GetCellValueFast(8, 2, 8));
        Assert.True(chunk.HasCurrentHeightData);
        Assert.False(chunk.HasCurrentLight);
        Assert.True(chunk.HasPendingLightColumn(8, 8));
        Assert.False(terrain.Lighting.TryGetCurrentSnapshot(chunk, out _));
        Assert.Empty(replicaLighting.Drain());
        Assert.False(chunk.HasCurrentLight);

        Assert.True(
            replicaLighting.Receive(TerrainLightSectionsCodec.Capture(allocation, 11, 2, 1, v11Light, v10Light))
        );
        Assert.Single(replicaLighting.Drain());
        Assert.True(chunk.HasCurrentLight);
        Assert.False(chunk.HasPendingLightColumn(8, 8));
    }
}
