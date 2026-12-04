using EntitySystem.Core;
using EntitySystem.TemplatesDatabase;

using Game.Network.Chunks;
using Game.Terrains.Distribution;
using Game.Terrains.Execution;
using Game.Terrains.Generation;
using Game.Terrains.Lighting;
using Game.TerrainSerializers;

namespace Game.Subsystems;

public class SubsystemTerrain : Subsystem, IUpdateable
{
    public SubsystemTerrain()
    {
        WorkExecutor = new TerrainWorkExecutor(() => Computations.Step(), Access);
    }

    public TerrainLightEnvironment CaptureLightEnvironment()
    {
        return TerrainLightEnvironment.Capture(SubsystemGameInfo.TimeOfDay);
    }

    public bool TryGetEffectiveLight(int x, int y, int z, out int light)
    {
        return Terrain.Lighting.TryGetEffectiveLight(x, y, z, CaptureLightEnvironment(), out light);
    }

    public TerrainAccessGate Access { get; } = new();

    public TerrainWorkExecutor WorkExecutor { get; }

    public UpdateExecutionSide UpdateSide => UpdateExecutionSide.Client;

    private readonly Dictionary<Point3, bool> _modifiedCells = new();

    private readonly DynamicArray<Point3> _modifiedList = [];

    private static readonly Point3[] _neighborOffsets =
    [
        new(0, 0, 0),
        new(-1, 0, 0),
        new(1, 0, 0),
        new(0, -1, 0),
        new(0, 1, 0),
        new(0, 0, -1),
        new(0, 0, 1)
    ];

    private SubsystemPickables _subsystemPickables = null!;

    private SubsystemBlockBehaviors _subsystemBlockBehaviors = null!;

    private readonly List<BlockDropValue> _dropValues = [];

    public SubsystemGameInfo SubsystemGameInfo { get; set; } = null!;

    public SubsystemFurnitureBlockBehavior SubsystemFurnitureBlockBehavior { get; set; } = null!;

    public SubsystemPalette SubsystemPalette { get; set; } = null!;

    private WorldRuntimeContext Runtime => WorldRuntimeContext.For(Project);

    public BlockContentCatalog Catalog => WorldContentBinding.For(Runtime).Catalog;

    public Terrain Terrain { get; set; } = null!;

    public TerrainComputationScheduler Computations { get; private set; } = null!;

    public TerrainEnvironmentObserver EnvironmentObserver { get; private set; } = null!;

    private TerrainChunkBehaviorNotifier _notifications = null!;

    private TerrainMainWorkRequest? _locationRequest;

    private long _terrainInteractionRevision;

    public long TerrainInteractionRevision => Volatile.Read(ref _terrainInteractionRevision);

    public event Action<TerrainChunk, bool>? MeshInvalidated;

    public event Action<Point3, int, int>? CellGeometryChanged;

    public event Action? TerrainAppearanceChanged;

    public void NotifyTerrainInteraction() => Interlocked.Increment(ref _terrainInteractionRevision);

    public void InvalidateMesh(Point2 coordinates, bool forceCache)
    {
        var chunk = Terrain.GetChunkAtCoords(coordinates.X, coordinates.Y);
        if (chunk != null) { MeshInvalidated?.Invoke(chunk, forceCache); }
    }

    public TerrainDemandManager Demands { get; private set; } = null!;

    public TerrainResidencyManager Residency { get; private set; } = null!;

    public ServerChunkDistributionScheduler? ChunkDistribution { get; private set; }

    private ServerTerrainLightingReplication? _lightDistribution;

    public ClientChunkContentCoordinator? ClientChunkContents { get; private set; }

    public IChunkContentTransport? ChunkContentTransport { get; private set; }

    public ClientTerrainDeltaCoordinator? ClientTerrainDeltas { get; private set; }

    public ClientTerrainContentPump? ClientContentPump { get; private set; }

    public TerrainReplicaLighting? ReplicaLighting { get; private set; }

    public ClientTerrainPrediction? CellPrediction { get; private set; }

    public AuthorityTerrainContent? AuthorityContents { get; private set; }

    public IChunkContentAuthority? ChunkContentAuthority { get; private set; }

    public TerrainCellAuthority CellAuthority { get; private set; } = null!;

    public Terrain AuthoritativeTerrain => CellAuthority.Terrain;

    public TerrainContentRole ContentRole => ClientChunkContents != null
        ? TerrainContentRole.Replica
        : TerrainContentRole.Authority;

    public bool UsesClientChunkContent => ChunkContentTransport is ClientChunkContentTransport;

    public bool UsesChunkContentTransport => ChunkContentTransport != null;

    public TerrainChunkSerializer? TerrainSerializer { get; set; }

    public TerrainSaveCoordinator? TerrainSaveCoordinator { get; private set; }

    private ITerrainContentsGenerator? _contentsGenerator;

    private ITerrainEnvironment? _environment;

    public ITerrainEnvironment Environment => _environment ??
                                              throw new InvalidOperationException(
                                                  "Replica terrain does not own an authoritative terrain environment."
                                              );

    public ITerrainContentsGenerator TerrainContentsGenerator => _contentsGenerator ??
                                                                 throw new InvalidOperationException(
                                                                     "Replica terrain does not own an authoritative contents generator."
                                                                 );

    public UpdateOrder UpdateOrder => UpdateOrder.Terrain;

    public void SetUpdateLocation(int index, Vector2 center, float visibility, float content)
    {
        if (UsesClientChunkContent)
        {
            var previous = Demands.GetRequestedLocation(index);
            if (previous.LastChunksUpdateCenter is { } last &&
                visibility.CloseTo(previous.VisibilityDistance) &&
                MathUtils.Max(content, visibility).CloseTo(previous.ContentDistance) &&
                Vector2.DistanceSquared(center, last) <=
                MathUtils.Sqr(NetworkTerrainPolicy.ClientTerrainPreparationMargin)) { return; }
        }

        if (!Demands.SetLocation(index, center, visibility, content)) { return; }

        if (UsesClientChunkContent)
        {
            NetworkSender.SendToServer(
                WorldRuntimeContext.For(Project),
                new CharacterUpdateLocationPackage { UpdateLocation = Demands.GetRequestedLocation(index) }
            );
        }
    }

    public void ProcessModifiedCells()
    {
        _modifiedList.Count = 0;
        foreach (var key in _modifiedCells.Keys)
        {
            _modifiedList.Add(key);
        }

        _modifiedCells.Clear();
        for (var i = 0; i < _modifiedList.Count; i++)
        {
            var point = _modifiedList.Array[i];
            foreach (var point2 in _neighborOffsets)
            {
                var neighborChangedContext = new NeighborBlockChangedContext(
                    this,
                    point.X + point2.X,
                    point.Y + point2.Y,
                    point.Z + point2.Z,
                    point.X,
                    point.Y,
                    point.Z,
                    null
                );
                WorldRuleHooks.For(Project).Invoke(neighborChangedContext);
                if (!WorldRuntimeContext.IsProjectActive(neighborChangedContext.Project)) { return; }

                if (neighborChangedContext.Cancel)
                {
                    continue;
                }

                var cellContents = Terrain.GetCellContents(point.X + point2.X, point.Y + point2.Y, point.Z + point2.Z);
                var blockBehaviors = _subsystemBlockBehaviors.GetBlockBehaviors(cellContents);
                foreach (var behavior in blockBehaviors)
                {
                    behavior.OnNeighborBlockChanged(
                        point.X + point2.X,
                        point.Y + point2.Y,
                        point.Z + point2.Z,
                        point.X,
                        point.Y,
                        point.Z
                    );
                }
            }
        }
    }

    public TerrainRaycastResult? Raycast(
        Vector3 start,
        Vector3 end,
        bool useInteractionBoxes,
        bool skipAirBlocks,
        Func<int, float, bool>? action,
        bool includePredictedBlocks = false
    )
    {
        var rayLength = Vector3.Distance(start, end);
        if (rayLength > 1000f)
        {
            Log.Warning("Terrain raycast too long, trimming.");
            end = start + 1000f * Vector3.Normalize(end - start);
        }

        var ray = new Ray3(start, Vector3.Normalize(end - start));
        var x = start.X;
        var y = start.Y;
        var z = start.Z;
        var x2 = end.X;
        var y2 = end.Y;
        var z2 = end.Z;
        var cellX = Terrain.ToCell(x);
        var cellY = Terrain.ToCell(y);
        var cellZ = Terrain.ToCell(z);
        var endCellX = Terrain.ToCell(x2);
        var endCellY = Terrain.ToCell(y2);
        var endCellZ = Terrain.ToCell(z2);
        var stepX = x < x2 ? 1 : x > x2 ? -1 : 0;
        var stepY = y < y2 ? 1 : y > y2 ? -1 : 0;
        var stepZ = z < z2 ? 1 : z > z2 ? -1 : 0;
        var minCellX = MathUtils.Floor(x);
        var maxCellX = minCellX + 1f;
        var nextCrossingX = (x > x2 ? x - minCellX : maxCellX - x) / Math.Abs(x2 - x);
        var minCellY = MathUtils.Floor(y);
        var maxCellY = minCellY + 1f;
        var nextCrossingY = (y > y2 ? y - minCellY : maxCellY - y) / Math.Abs(y2 - y);
        var minCellZ = MathUtils.Floor(z);
        var maxCellZ = minCellZ + 1f;
        var nextCrossingZ = (z > z2 ? z - minCellZ : maxCellZ - z) / Math.Abs(z2 - z);
        var crossingStepX = 1f / Math.Abs(x2 - x);
        var crossingStepY = 1f / Math.Abs(y2 - y);
        var crossingStepZ = 1f / Math.Abs(z2 - z);
        while (true)
        {
            BoundingBox boundingBox = default;
            var collisionBoxIndex = 0;
            float? hitDistance = null;
            var cellValue = Terrain.GetCellValue(cellX, cellY, cellZ);
            if (includePredictedBlocks)
            {
                var predictedValue = Terrain.GetCellValueForGeometry(cellX, cellY, cellZ);
                if (Terrain.ExtractContents(predictedValue) != 0)
                {
                    cellValue = predictedValue;
                }
            }

            var contents = Terrain.ExtractContents(cellValue);
            if (contents != 0 || !skipAirBlocks)
            {
                var localRay = new Ray3(ray.Position - new Vector3(cellX, cellY, cellZ), ray.Direction);
                var boxHitDistance = Catalog.Blocks[contents].Raycast(
                    localRay,
                    this,
                    cellValue,
                    useInteractionBoxes,
                    out var nearestBoxIndex,
                    out var nearestBox
                );
                if (boxHitDistance.HasValue && (!hitDistance.HasValue || boxHitDistance.Value < hitDistance.Value))
                {
                    hitDistance = boxHitDistance;
                    collisionBoxIndex = nearestBoxIndex;
                    boundingBox = nearestBox;
                }
            }

            if (hitDistance.HasValue &&
                hitDistance.Value <= rayLength &&
                (action == null || action(cellValue, hitDistance.Value)))
            {
                var face = 0;
                var localHitPosition = start - new Vector3(cellX, cellY, cellZ) + hitDistance.Value * ray.Direction;
                var closestFaceDistance = float.MaxValue;
                var faceDistance = MathUtils.Abs(localHitPosition.X - boundingBox.Min.X);
                if (faceDistance < closestFaceDistance)
                {
                    closestFaceDistance = faceDistance;
                    face = 3;
                }

                faceDistance = MathUtils.Abs(localHitPosition.X - boundingBox.Max.X);
                if (faceDistance < closestFaceDistance)
                {
                    closestFaceDistance = faceDistance;
                    face = 1;
                }

                faceDistance = MathUtils.Abs(localHitPosition.Y - boundingBox.Min.Y);
                if (faceDistance < closestFaceDistance)
                {
                    closestFaceDistance = faceDistance;
                    face = 5;
                }

                faceDistance = MathUtils.Abs(localHitPosition.Y - boundingBox.Max.Y);
                if (faceDistance < closestFaceDistance)
                {
                    closestFaceDistance = faceDistance;
                    face = 4;
                }

                faceDistance = MathUtils.Abs(localHitPosition.Z - boundingBox.Min.Z);
                if (faceDistance < closestFaceDistance)
                {
                    closestFaceDistance = faceDistance;
                    face = 2;
                }

                faceDistance = MathUtils.Abs(localHitPosition.Z - boundingBox.Max.Z);
                if (faceDistance < closestFaceDistance)
                {
                    face = 0;
                }

                TerrainRaycastResult value = default;
                value.Ray = ray;
                value.Value = cellValue;
                value.CellFace = new CellFace
                {
                    X = cellX,
                    Y = cellY,
                    Z = cellZ,
                    Face = face
                };
                value.CollisionBoxIndex = collisionBoxIndex;
                value.Distance = hitDistance.Value;
                return value;
            }

            if (nextCrossingX <= nextCrossingY && nextCrossingX <= nextCrossingZ)
            {
                if (cellX == endCellX)
                {
                    break;
                }

                nextCrossingX += crossingStepX;
                cellX += stepX;
            }
            else if (nextCrossingY <= nextCrossingX && nextCrossingY <= nextCrossingZ)
            {
                if (cellY == endCellY)
                {
                    break;
                }

                nextCrossingY += crossingStepY;
                cellY += stepY;
            }
            else
            {
                if (cellZ == endCellZ)
                {
                    break;
                }

                nextCrossingZ += crossingStepZ;
                cellZ += stepZ;
            }
        }

        return null;
    }

    public List<TerrainChunk> GetVisibleChunks(Vector3 viewPosition, Vector3 viewDirection)
    {
        var vector = Vector3.Normalize(Vector3.Cross(viewDirection, Vector3.UnitY));
        var v = Vector3.Normalize(Vector3.Cross(viewDirection, vector));
        var obj = new[]
        {
            viewPosition,
            viewPosition + 6f * viewDirection,
            viewPosition + 6f * viewDirection - 6f * vector,
            viewPosition + 6f * viewDirection + 6f * vector,
            viewPosition + 6f * viewDirection - 2f * v,
            viewPosition + 6f * viewDirection + 2f * v
        };
        var list = new List<TerrainChunk>();
        foreach (var samplePosition in obj)
        {
            var chunkAtCell = Terrain.GetChunkAtCell(
                Terrain.ToCell(samplePosition.X),
                Terrain.ToCell(samplePosition.Z),
                false
            );
            if (chunkAtCell is { HasCurrentLight: true } && !list.Contains(chunkAtCell))
            {
                list.Add(chunkAtCell);
            }
        }

        return list;
    }

    public void ChangeCellNet(
        int x,
        int y,
        int z,
        int value,
        bool updateModificationCounter = true,
        ComponentMiner? miner = null
    )
    {
        int cellValueFast;
        WorkExecutor.EnterMain();
        try
        {
            var geometryBefore = Runtime.IsAuthority
                ? 0
                : Terrain.NormalizeCellValue(Terrain.GetCellValueForGeometry(x, y, z));
            CellPrediction?.OnCellChanged(new Point3(x, y, z), value);
            var authorityChunk = Runtime.IsAuthority
                ? CellAuthority.Terrain.GetChunkAtCell(x, z, false)
                : null;
            var baseContentVersion = authorityChunk?.NetworkContentRevision + 1 ?? 0;
            if (!ReferenceEquals(CellAuthority.Terrain, Terrain))
            {
                CellAuthority.ChangeCell(x, y, z, value, updateModificationCounter);
            }

            cellValueFast = Terrain.GetCellValueFast(x, y, z);
            value = Terrain.NormalizeCellValue(value);
            cellValueFast = Terrain.NormalizeCellValue(cellValueFast);
            if (value == cellValueFast)
            {
                PublishAuthoritativeCellDelta(
                    authorityChunk,
                    baseContentVersion,
                    x,
                    y,
                    z,
                    value
                );
                return;
            }

            var cell = new Point3(x, y, z);
            var emissionApplied = Computations.TryApplyEmissionEdit(cell, cellValueFast, value);
            var lightAppearance = !emissionApplied &&
                                  Runtime.IsAuthority &&
                                  Catalog.Blocks[Terrain.ExtractContents(cellValueFast)]
                                      .IsLightAppearanceEdit(cellValueFast, value);
            var emissionSeed = lightAppearance ? Computations.CaptureEmissionSeed(cell, value) : null;
            if (!emissionApplied) { Terrain.SetCellValueFast(x, y, z, value); }

            if (!Runtime.IsAuthority && geometryBefore != value)
            {
                CellGeometryChanged?.Invoke(new Point3(x, y, z), geometryBefore, value);
            }

            PublishAuthoritativeCellDelta(
                authorityChunk,
                baseContentVersion,
                x,
                y,
                z,
                value
            );
            var chunkAtCell = Terrain.GetChunkAtCell(x, z, false);
            if (chunkAtCell != null)
            {
                if (updateModificationCounter)
                {
                    chunkAtCell.ModificationCounter++;
                }

                if (!emissionApplied && (Runtime.IsAuthority || geometryBefore != value))
                {
                    var affectedRadius = Runtime.IsAuthority ||
                                         chunkAtCell.ContentOrigin != TerrainContentOrigin.Replica ||
                                         TerrainChunk.IsInsideGeometryHalo(x, z)
                        ? 1
                        : 0;
                    if (lightAppearance) { Computations.RepairEmission(cell, emissionSeed); }
                    else
                    {
                        Computations.InvalidateContentNeighborhood(
                            chunkAtCell.Coords,
                            affectedRadius,
                            Runtime.IsAuthority ||
                            Terrain.ExtractContents(geometryBefore) != Terrain.ExtractContents(value)
                        );
                    }

                    if (!Runtime.IsAuthority &&
                        !Catalog.Blocks[Terrain.ExtractContents(cellValueFast)]
                            .IsLightAppearanceEdit(cellValueFast, value))
                    {
                        NotifyTerrainInteraction();
                    }
                }
            }

            _modifiedCells[new Point3(x, y, z)] = true;
        }
        finally { WorkExecutor.LeaveMain(); }

        var oldContents = Terrain.ExtractContents(cellValueFast);
        var newContents = Terrain.ExtractContents(value);
        if (newContents != oldContents)
        {
            var removedContext = new BlockRemovedContext(this, x, y, z, cellValueFast, value, miner);
            WorldRuleHooks.For(Project).Invoke(removedContext);
            if (!WorldRuntimeContext.IsProjectActive(removedContext.Project)) { return; }

            if (!removedContext.Cancel)
            {
                var blockBehaviors = _subsystemBlockBehaviors.GetBlockBehaviors(oldContents);
                foreach (var behavior in blockBehaviors)
                {
                    behavior.OnBlockRemoved(cellValueFast, value, x, y, z);
                }
            }

            var addedContext = new BlockAddedContext(this, x, y, z, value, cellValueFast, miner);
            WorldRuleHooks.For(Project).Invoke(addedContext);
            if (!WorldRuntimeContext.IsProjectActive(addedContext.Project)) { return; }

            if (addedContext.Cancel)
            {
                return;
            }

            {
                var blockBehaviors2 = _subsystemBlockBehaviors.GetBlockBehaviors(newContents);
                foreach (var behavior in blockBehaviors2)
                {
                    behavior.OnBlockAdded(value, cellValueFast, x, y, z);
                    if (miner != null)
                    {
                        behavior.OnBlockAdded(value, cellValueFast, x, y, z, miner);
                    }
                }
            }
        }
        else
        {
            var modifiedContext = new BlockModifiedContext(this, x, y, z, value, cellValueFast, miner);
            WorldRuleHooks.For(Project).Invoke(modifiedContext);
            if (!WorldRuntimeContext.IsProjectActive(modifiedContext.Project)) { return; }

            if (modifiedContext.Cancel)
            {
                return;
            }

            var blockBehaviors3 = _subsystemBlockBehaviors.GetBlockBehaviors(newContents);
            foreach (var behavior in blockBehaviors3)
            {
                behavior.OnBlockModified(value, cellValueFast, x, y, z);
            }
        }
    }

    private void PublishAuthoritativeCellDelta(
        TerrainChunk? authorityChunk,
        long baseContentVersion,
        int x,
        int y,
        int z,
        int value
    )
    {
        if (authorityChunk is not { HasContents: true, IsContentInitialized: true })
        {
            // Initial generation and block normalization customize the first baseline, not live deltas.
            return;
        }

        var resultContentVersion = authorityChunk.NetworkContentRevision + 1;
        if (resultContentVersion <= baseContentVersion)
        {
            return;
        }

        var delta = new TerrainCellDelta(
            new Point3(x, y, z),
            value,
            baseContentVersion,
            resultContentVersion
        );
        ClientTerrainDeltas?.Receive(delta);
        if (Runtime.IsAuthority)
        {
            NetworkSender.SendToChunkObservers(
                Project,
                authorityChunk.Coords,
                new TerrainCellDeltaPackage { CellDeltas = [delta] }
            );
        }
    }

    private void ApplyReplicaCellDelta(TerrainCellDelta delta)
    {
        ChangeCellNet(delta.Cell.X, delta.Cell.Y, delta.Cell.Z, delta.Value);
        WorkExecutor.EnterMain();
        try
        {
            var chunk = Terrain.GetChunkAtCell(delta.Cell.X, delta.Cell.Z, false);
            if (chunk is not { HasContents: true }) { return; }

            Volatile.Write(ref chunk.NetworkContentVersion, delta.ResultContentVersion);
            if (!Terrain.Lighting.TryGetCurrentSnapshot(chunk, out _))
            {
                if (chunk.HasCurrentLight) { chunk.DerivedRevisions.InvalidateLight(); }

                ReplicaLighting?.Requeue(chunk);
                Computations.Request(chunk);
            }
        }
        finally { WorkExecutor.LeaveMain(); }
    }

    public void ChangeCell(
        int x,
        int y,
        int z,
        int value,
        bool updateModificationCounter = true,
        ComponentMiner? miner = null
    )
    {
        if (!Runtime.IsAuthority)
        {
            return;
        }

        if (TryPrepareCellChange(x, y, z, ref value, miner))
        {
            ChangeCellNet(x, y, z, value, updateModificationCounter, miner);
        }
    }

    private bool TryPrepareCellChange(int x, int y, int z, ref int value, ComponentMiner? miner)
    {
        var changingContext = new TerrainCellChangingContext(
            this,
            x,
            y,
            z,
            CellAuthority.GetCellValue(x, y, z),
            value,
            miner
        );
        WorldRuleHooks.For(Project).Invoke(changingContext);
        if (!WorldRuntimeContext.IsProjectActive(changingContext.Project)) { return false; }

        if (changingContext.Cancel)
        {
            return false;
        }

        value = changingContext.NewValue;
        return true;
    }

    public void DestroyCell(
        int toolLevel,
        int x,
        int y,
        int z,
        int newValue,
        bool noDrop,
        bool noParticleSystem,
        ComponentMiner? miner = null
    )
    {
        if (!Runtime.IsAuthority)
        {
            return;
        }

        // Authorize before drops, particles and harvest callbacks, not after their side effects.
        if (!TryPrepareCellChange(x, y, z, ref newValue, miner))
        {
            return;
        }

        var cellValue = Terrain.GetCellValue(x, y, z);
        var contents = Terrain.ExtractContents(cellValue);
        var block = Catalog.Blocks[contents];
        if (contents != 0)
        {
            var showDebris = true;
            if (!noDrop)
            {
                _dropValues.Clear();
                block.GetDropValues(this, cellValue, newValue, toolLevel, _dropValues, out showDebris);
                foreach (var item in _dropValues)
                {
                    var dropValue = item;
                    if (dropValue.Count <= 0)
                    {
                        continue;
                    }

                    var harvestedContext = new ItemHarvestedContext(this, x, y, z, cellValue, dropValue, newValue);
                    WorldRuleHooks.For(Project).Invoke(harvestedContext);
                    if (!WorldRuntimeContext.IsProjectActive(harvestedContext.Project)) { return; }

                    if (harvestedContext.Cancel)
                    {
                        continue;
                    }

                    dropValue = harvestedContext.DropValue;
                    newValue = harvestedContext.NewBlockValue;

                    var blockBehaviors =
                        _subsystemBlockBehaviors.GetBlockBehaviors(Terrain.ExtractContents(dropValue.Value));
                    foreach (var behavior in blockBehaviors)
                    {
                        behavior.OnItemHarvested(x, y, z, cellValue, ref dropValue, ref newValue);
                    }

                    if (dropValue.Count <= 0 || Terrain.ExtractContents(dropValue.Value) == 0)
                    {
                        continue;
                    }

                    var position = new Vector3(x, y, z) + new Vector3(0.5f);
                    _subsystemPickables.AddPickable(dropValue.Value, dropValue.Count, position, null, null);
                }
            }

            if (showDebris && !noParticleSystem)
            {
                RequestDestructionDebris(cellValue, new Vector3(x + 0.5f, y + 0.5f, z + 0.5f), 1f);
            }
        }

        ChangeCellNet(x, y, z, newValue, true, miner);
    }

    public event Action<int, Vector3, float>? DestructionDebrisRequested;

    public void RequestDestructionDebris(int value, Vector3 position, float strength)
    {
        if (WorldRuntimeContext.IsProjectActive(Project))
        {
            DestructionDebrisRequested?.Invoke(value, position, strength);
        }
    }

    public void Update(float dt)
    {
        CellPrediction?.Update(Time.RealTime);
        if (!IsTerrainActive) { return; }

        ClientContentPump?.TryDrainReceivedContents();
        if (!IsTerrainActive) { return; }

        if (AuthorityContents?.PublishGeneratedContents() > 0) { WorkExecutor.Wake(); }

        if (!IsTerrainActive) { return; }

        ChunkDistribution?.Update();
        _lightDistribution?.Update();
        if (!IsTerrainActive) { return; }

        var appearanceChanged = EnvironmentObserver.Update();

        if (!IsTerrainActive) { return; }

        if (appearanceChanged) { TerrainAppearanceChanged?.Invoke(); }

        if (!IsTerrainActive) { return; }

        ApplyTerrainDemand();
        if (!IsTerrainActive) { return; }

        var started = Stopwatch.GetTimestamp();
        var initializationBudget = TimeSpan.FromMilliseconds(4);
        while (Stopwatch.GetElapsedTime(started) < initializationBudget)
        {
            var initialized = _notifications.PendingChunk;
            if (initialized == null && !Computations.TryTakeInitialization(out initialized)) { break; }

            var remaining = initializationBudget - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                if (_notifications.PendingChunk == null) { Computations.Request(initialized!); }

                break;
            }

            var complete = _notifications.TryInitialize(initialized!, remaining);
            if (!IsTerrainActive) { return; }

            if (!complete)
            {
                if (_notifications.PendingChunk == null &&
                    !initialized!.AreBehaviorsNotified &&
                    !initialized.IsDisposed)
                {
                    Computations.Request(initialized);
                }

                break;
            }
        }

        ClientContentPump?.UpdateRequests();
        if (!IsTerrainActive) { return; }

        ProcessModifiedCells();
    }

    internal bool IsTerrainActive => !_closed && WorldRuntimeContext.IsProjectActive(Project);

    private void ApplyTerrainDemand()
    {
        if (Residency.IsUpdating || !Demands.HasChanges) { return; }

        if (!_locationRequest!.TryEnter(1)) { return; }

        try
        {
            var demand = Demands.CapturePending();
            Demands.Apply(demand);
            var allocation = Residency.Update(demand.EffectiveLocations, _locationRequest);
            if (!IsTerrainActive) { return; }

            Computations.UpdateDemand(demand.EffectiveLocations);
            if (!allocation.RetryRequired) { Demands.Reconciled(demand); }
        }
        finally
        {
            if (_locationRequest.HasAccess) { _locationRequest.Leave(); }
        }
    }

    private long? LimitLightAppearance(TerrainChunk chunk, IEnumerable<TerrainCellDelta> deltas)
    {
        if (ReplicaLighting is not { } replica) { return null; }

        foreach (var delta in deltas)
        {
            var cell = delta.Cell;
            var previous = chunk.GetCellValueFast(cell.X & 15, cell.Y, cell.Z & 15);
            if (Catalog.Blocks[Terrain.ExtractContents(previous)].IsLightAppearanceEdit(previous, delta.Value))
            {
                continue;
            }

            replica.CancelHeldAppearance(chunk);
            return null;
        }

        return replica.GetAppearanceLimit(chunk);
    }

    private void OnChunkAllocated(Point2 coordinates)
    {
        var chunk = Terrain.GetChunkAtCoords(coordinates.X, coordinates.Y)!;
        Computations.Request(chunk);
    }

    public override void Load(ValuesDictionary valuesDictionary)
    {
        SubsystemGameInfo = Project.FindSubsystem<SubsystemGameInfo>(true)!;
        _subsystemPickables = Project.FindSubsystem<SubsystemPickables>(true)!;
        _subsystemBlockBehaviors = Project.FindSubsystem<SubsystemBlockBehaviors>(true)!;
        SubsystemFurnitureBlockBehavior = Project.FindSubsystem<SubsystemFurnitureBlockBehavior>(true)!;
        SubsystemPalette = Project.FindSubsystem<SubsystemPalette>(true)!;
        Terrain = new Terrain();
        CellAuthority = new TerrainCellAuthority(Terrain);
        if (!Runtime.IsAuthority)
        {
            ClientChunkContents = new ClientChunkContentCoordinator(Terrain);
            ChunkContentTransport = new ClientChunkContentTransport(Runtime);
        }

        if (Runtime.IsAuthority)
        {
            var serializer = new TerrainChunkSerializer(SubsystemGameInfo.DirectoryName);
            TerrainSerializer = serializer;
            TerrainSaveCoordinator = new TerrainSaveCoordinator(serializer.SaveSnapshot);
            _environment = TerrainEnvironment.Create(SubsystemGameInfo.WorldSettings, SubsystemGameInfo.WorldSeed);
            _contentsGenerator = CreateTerrainContentsGenerator(Terrain);
            var generation = new AuthoritativeChunkGenerationPipeline(
                TerrainContentsGenerator,
                chunk => TerrainSaveCoordinator?.TryRestorePendingSnapshot(chunk) == true,
                (TerrainSerializer ??
                 throw new InvalidOperationException("Authority terrain requires a disk serializer.")).LoadChunk
            );
            AuthorityContents = new AuthorityTerrainContent(this, generation);
            ChunkContentAuthority = new TerrainChunkContentAuthority(Terrain);
        }

        Demands = new TerrainDemandManager(Terrain, ContentRole);
        if (Runtime.IsAuthority)
        {
            ChunkDistribution = new ServerChunkDistributionScheduler(Project, ChunkContentAuthority!);
            _lightDistribution = new ServerTerrainLightingReplication(
                Terrain,
                ChunkContentAuthority!,
                ChunkDistribution,
                WorldMessageEndpoint.For(Runtime)
            );
        }

        // Compose every service and callback before the worker is started below.
        _notifications = new TerrainChunkBehaviorNotifier(this, _subsystemBlockBehaviors);
        _locationRequest = WorkExecutor.CreateMainRequest();
        EnvironmentObserver = new TerrainEnvironmentObserver(
            Terrain,
            SubsystemGameInfo,
            Runtime.Clock
        );
        Computations = new TerrainComputationScheduler(
            this,
            new TerrainLightingCalculator(
                Terrain,
                Catalog,
                ContentRole == TerrainContentRole.Replica,
                static chunk => chunk.HasContents && !chunk.NeedsContentValidation
            ),
            Math.Clamp(System.Environment.ProcessorCount / 4, 1, 2)
        );
        if (AuthorityContents != null) { AuthorityContents.ContentPublished += Computations.ContentAvailable; }

        if (!Runtime.IsAuthority)
        {
            var lightTransport = (ClientChunkContentTransport)ChunkContentTransport!;
            ReplicaLighting = new TerrainReplicaLighting(Terrain, lightTransport.IsCurrentAllocation);
            lightTransport.AllocationDiscarded += ReplicaLighting.Discard;
            ClientChunkContents!.ContentInstalled += ReplicaLighting.CancelHeldAppearance;
            CellPrediction = new ClientTerrainPrediction(
                Terrain,
                cell =>
                {
                    var chunk = Terrain.GetChunkAtCell(cell.X, cell.Z, false)!;
                    var radius = chunk.ContentOrigin == TerrainContentOrigin.Replica &&
                                 !TerrainChunk.IsInsideGeometryHalo(cell.X, cell.Z)
                        ? 0
                        : 1;
                    Computations.InvalidateContentNeighborhood(chunk.Coords, radius);
                    NotifyTerrainInteraction();
                }
            );
            ClientChunkContents!.ContentInstalled += CellPrediction.OnContentInstalled;
        }

        if (ClientChunkContents != null)
        {
            ClientTerrainDeltas = new ClientTerrainDeltaCoordinator(
                Terrain,
                ApplyReplicaCellDelta,
                LimitLightAppearance
            );
            ClientContentPump = new ClientTerrainContentPump(
                this,
                ChunkContentTransport ?? throw new InvalidOperationException("Client content requires a transport."),
                ClientChunkContents,
                ClientTerrainDeltas
            );
            ClientChunkContents.ContentInstalled += Computations.ContentAvailable;
            ClientChunkContents.ContentInstalled += ClientContentPump.OnContentInstalled;
            // Replay after derivation invalidation and delivery metadata reset.
            ClientChunkContents.ContentInstalled += chunk => ClientTerrainDeltas.OnContentInstalled(chunk);
        }

        Residency = new TerrainResidencyManager(this, _notifications);
        Residency.ChunkAllocated += OnChunkAllocated;
        Residency.ChunkReleasing += Computations.Retired;
        Residency.ChunkAllocationRenewed += Computations.Renewed;
        WorkExecutor.Wake();
        WorkExecutor.Start(Runtime.Lifetime);
    }

    internal ITerrainContentsGenerator CreateTerrainContentsGenerator(Terrain terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        return SubsystemGameInfo.WorldSettings.Generator.Definition.CreateGenerator(this, terrain);
    }

    public TerrainChunk? PendingChunkInitialization => _notifications?.PendingChunk;

    public void CompletePendingChunkInitialization() => _notifications?.CompletePendingInitialization();

    public Task PendingTerrainSave { get; private set; } = Task.CompletedTask;

    private void CaptureTerrainSave()
    {
        if (!Runtime.IsAuthority || Project.SendToClientMode) { return; }

        var saves = TerrainSaveCoordinator ??
                    throw new InvalidOperationException("Authority terrain requires a save coordinator.");
        WorkExecutor.EnterMain();
        try
        {
            PendingTerrainSave = saves.CaptureAndQueueSave(AuthoritativeTerrain.AllocatedChunks);
        }
        finally
        {
            WorkExecutor.LeaveMain();
        }
    }

    public override void Save(ValuesDictionary valuesDictionary)
    {
        CaptureTerrainSave();
    }

    public event Action<SubsystemTerrain>? Closing;

    private bool _closed;

    public async Task QuiesceBackgroundAsync()
    {
        await WorkExecutor.QuiesceAsync().ConfigureAwait(false);
        if (Computations != null) { await Computations.QuiesceAsync().ConfigureAwait(false); }
    }

    public override void Dispose()
    {
        if (_closed) { return; }

        _closed = true;
        var errors = new List<Exception>();
        foreach (var handler in Closing?.GetInvocationList() ?? [])
        {
            TryCleanup(() => ((Action<SubsystemTerrain>)handler)(this));
        }

        Closing = null;
        TryCleanup(() => WorkExecutor.Dispose());
        TryCleanup(() => ClientContentPump?.Dispose());
        TryCleanup(() => _locationRequest?.Dispose());
        TryCleanup(() => Computations?.Dispose());
        TryCleanup(() => AuthorityContents?.Dispose());
        TryCleanup(() => _lightDistribution?.Dispose());
        TryCleanup(() => ChunkDistribution?.Dispose());
        TryCleanup(() => Demands?.Dispose());
        TryCleanup(() => TerrainSaveCoordinator?.Dispose());
        TerrainSaveCoordinator = null;
        TryCleanup(() => TerrainSerializer?.Dispose());
        TerrainSerializer = null;
        TryCleanup(() => Terrain?.Dispose());
        TryCleanup(() => Access.Dispose());
        Terrain = null!;
        if (errors.Count > 0) { throw new AggregateException("Could not dispose all terrain resources.", errors); }

        void TryCleanup(Action cleanup)
        {
            try { cleanup(); }
            catch (Exception exception) { errors.Add(exception); }
        }
    }
}
