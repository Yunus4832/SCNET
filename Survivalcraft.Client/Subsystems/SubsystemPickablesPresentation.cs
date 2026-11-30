using Engine.Graphics;

using EntitySystem.Core;
using EntitySystem.TemplatesDatabase;

using Game.Modding.Blocks;
using Game.Terrains.Lighting;

namespace Game.Subsystems;

public sealed class SubsystemPickablesPresentation : Subsystem, IDrawable
{
    private SubsystemPickables _pickables = null!;

    private SubsystemTerrain _subsystemTerrain = null!;

    private SubsystemTerrainPresentation _terrainPresentation = null!;

    private SubsystemGameInfo _subsystemGameInfo = null!;

    private SubsystemAudio _subsystemAudio = null!;

    private SubsystemParticles _subsystemParticles = null!;

    private BlockPresentationCatalog _blockPresentations = null!;

    private readonly Dictionary<Pickable, float> _lightSamples = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<TerrainChunk, TerrainLightSnapshot?> _drawLights = [];

    private bool _subscribed;

    private bool _disposed;

    private static readonly int[] _drawOrders = [10];


    private readonly DrawBlockEnvironmentData _drawBlockEnvironmentData = new();


    private PrimitivesRenderer3D PrimitivesRenderer3D => field ??= new();


    private SubsystemSkyPresentation _subsystemSky = null!;


    public int[] DrawOrders => _drawOrders;


    public void Draw(Camera camera, int drawOrder)
    {
        if (_disposed || !WorldRuntimeContext.IsProjectActive(Project)) { return; }

        var totalElapsedGameTime = _subsystemGameInfo.TotalElapsedGameTime;
        _drawBlockEnvironmentData.SubsystemTerrain = _subsystemTerrain;
        var matrix = Matrix.CreateRotationY((float)MathUtils.Remainder(totalElapsedGameTime, 6.2831854820251465));
        var daylight = LightingManager.CaptureSkyLightValue(_subsystemTerrain);
        var drawDistance = MathUtils.Min(_subsystemSky.VisibilityRange, 30f);
        _drawLights.Clear();
        foreach (var pickable in _pickables.Pickables)
        {
            var position = pickable.Position;
            var viewDepth = Vector3.Dot(camera.ViewDirection, position - camera.ViewPosition);
            if (!(viewDepth > -0.5f) || !(viewDepth < drawDistance))
            {
                continue;
            }

            var contents = Terrain.ExtractContents(pickable.Value);
            var itemAge = (float)(totalElapsedGameTime - pickable.CreationTime);
            if (!pickable.StuckMatrix.HasValue)
            {
                position.Y += 0.25f * MathUtils.Saturate(3f * itemAge);
            }

            var x = Terrain.ToCell(position.X);
            var cellY = Terrain.ToCell(position.Y);
            var z = Terrain.ToCell(position.Z);
            var chunkAtCell = _subsystemTerrain.Terrain.GetChunkAtCell(x, z, false);
            if (chunkAtCell is { HasContents: true } && cellY is >= 0 and < 255)
            {
                _drawBlockEnvironmentData.Humidity = _subsystemTerrain.Terrain.GetSeasonalHumidity(x, z);
                _drawBlockEnvironmentData.Temperature = _subsystemTerrain.Terrain.GetSeasonalTemperature(x, z) +
                                                        SubsystemWeather.GetTemperatureAdjustmentAtHeight(cellY);
                if (GetDrawLight(chunkAtCell) is { } light &&
                    !IsInsidePredictedOpaqueBlock(
                        _subsystemTerrain.Terrain,
                        new Point3(x, cellY, z),
                        _subsystemTerrain.Catalog
                    ))
                {
                    var f = MathUtils.Max(position.Y - cellY - 0.75f, 0f) / 0.25f;
                    _lightSamples[pickable] = MathUtils.Lerp(
                        LightingManager.GetEffectiveLight(light.Get(x & 15, cellY, z & 15), daylight),
                        LightingManager.GetEffectiveLight(light.Get(x & 15, cellY + 1, z & 15), daylight),
                        f
                    );
                }
            }

            if (!_lightSamples.TryGetValue(pickable, out var sampledLight))
            {
                continue;
            }

            _drawBlockEnvironmentData.Light = sampledLight;
            _drawBlockEnvironmentData.BillboardDirection = pickable.Position - camera.ViewPosition;
            _drawBlockEnvironmentData.InWorldMatrix.Translation = position;
            if (pickable.StuckMatrix.HasValue)
            {
                var matrix2 = pickable.StuckMatrix.Value;
                _blockPresentations.Get(contents).DrawBlock(
                    PrimitivesRenderer3D,
                    pickable.Value,
                    Color.White,
                    0.3f,
                    ref matrix2,
                    _drawBlockEnvironmentData
                );
            }
            else
            {
                matrix.Translation = position + new Vector3(0f, 0.04f * MathUtils.Sin(3f * itemAge), 0f);
                _blockPresentations.Get(contents).DrawBlock(
                    PrimitivesRenderer3D,
                    pickable.Value,
                    Color.White,
                    0.3f,
                    ref matrix,
                    _drawBlockEnvironmentData
                );
            }
        }

        _drawLights.Clear();
        PrimitivesRenderer3D.Flush(camera.ViewProjectionMatrix);
    }

    private TerrainLightSnapshot? GetDrawLight(TerrainChunk chunk)
    {
        if (_drawLights.TryGetValue(chunk, out var light)) { return light; }

        if (_terrainPresentation.ChunkPresentations.TryGet(chunk, out var mesh) && mesh.GeometryUploaded)
        {
            light = mesh.GetDisplayedLight();
            if (light == null) { _subsystemTerrain.Terrain.Lighting.TryGetPublishedSnapshot(chunk, out light); }
        }

        _drawLights.Add(chunk, light);
        return light;
    }

    internal static bool IsInsidePredictedOpaqueBlock(Terrain terrain, Point3 cell, BlockContentCatalog catalog)
    {
        var actual = terrain.GetCellValue(cell.X, cell.Y, cell.Z);
        var visual = terrain.GetCellValueForGeometry(cell.X, cell.Y, cell.Z);
        return Terrain.NormalizeCellValue(actual) != Terrain.NormalizeCellValue(visual) &&
               !catalog.Blocks[Terrain.ExtractContents(visual)].Transparent;
    }

    public override void Load(ValuesDictionary valuesDictionary)
    {
        if (!WorldRuntimeContext.For(Project).HasPresentation)
        {
            throw new InvalidOperationException("Pickable presentation requires a client presentation world.");
        }

        _pickables = Project.FindSubsystem<SubsystemPickables>(true)!;
        _subsystemTerrain = Project.FindSubsystem<SubsystemTerrain>(true)!;
        _terrainPresentation = Project.FindSubsystem<SubsystemTerrainPresentation>(true)!;
        _subsystemGameInfo = Project.FindSubsystem<SubsystemGameInfo>(true)!;
        _subsystemSky = Project.FindSubsystem<SubsystemSkyPresentation>(true)!;
        _subsystemAudio = Project.FindSubsystem<SubsystemAudio>(true)!;
        _subsystemParticles = Project.FindSubsystem<SubsystemParticles>(true)!;
        _blockPresentations = Project.FindSubsystem<SubsystemBlockPresentation>(true)!.Catalog;
        Subscribe();
    }

    private void Subscribe()
    {
        if (_subscribed) { return; }

        _pickables.PickableRemoved += OnPickableRemoved;
        _pickables.EffectRequested += OnEffectRequested;
        _subscribed = true;
    }

    private void OnPickableRemoved(Pickable pickable) => _lightSamples.Remove(pickable);

    private void OnEffectRequested(PickableEffect effect)
    {
        if (_disposed || !WorldRuntimeContext.IsProjectActive(Project)) { return; }

        switch (effect.Kind)
        {
            case PickableEffectKind.WaterEntry:
                _subsystemParticles.TryAddBurst(
                    WaterSplashParticleSystem.ParticleCount,
                    () => new WaterSplashParticleSystem(_subsystemTerrain, effect.Position, false)
                );
                _subsystemAudio.PlayRandomSound("Audio/Splashes", 1f, effect.Pitch, effect.Position, 6f, true);
                break;
            case PickableEffectKind.MagmaEntry:
                _subsystemParticles.TryAddBurst(
                    MagmaSplashParticleSystem.ParticleCount,
                    () => new MagmaSplashParticleSystem(_subsystemTerrain, effect.Position, false)
                );
                _subsystemAudio.PlayRandomSound("Audio/Sizzles", 1f, effect.Pitch, effect.Position, 3f, true);
                break;
            case PickableEffectKind.Burn:
                _subsystemAudio.PlayRandomSound("Audio/Sizzles", 1f, effect.Pitch, effect.Position, 3f, true);
                break;
            case PickableEffectKind.Collected:
                _subsystemAudio.PlaySound("Audio/PickableCollected", 0.7f, effect.Pitch, effect.Position, 2f, false);
                break;
            default:
                throw new InvalidOperationException("Unknown pickable effect.");
        }
    }

    public override void Dispose()
    {
        if (_disposed) { return; }

        _disposed = true;
        if (_subscribed)
        {
            _pickables.PickableRemoved -= OnPickableRemoved;
            _pickables.EffectRequested -= OnEffectRequested;
            _subscribed = false;
        }

        _lightSamples.Clear();
    }
}
