using System.Buffers;

using Engine.Graphics;

using Game.Network.Chunks;
using Game.Terrains.Distribution;
using Game.Terrains.Execution;
using Game.Terrains.Lighting;
using Game.Terrains.Rendering;

namespace Game.Terrains;

public class TerrainRenderer : IDisposable
{
    private Shader _opaqueShader;

    private Shader _alphaTestedShader;

    private Shader _transparentShader;

    private Shader _waterDepthShader;

    private readonly bool _depthFramebufferFetch;

    private readonly IComparer<TerrainChunk> _waterComparer;

    private Vector2 _waterSortCenter;

    private static readonly DynamicArray<int> _tmpIndices = [];

    public static bool DrawChunksMap;

    public static int ChunksDrawn;

    public static int ChunkDrawCalls;

    public static int ChunkTrianglesDrawn;

    private readonly DynamicArray<TerrainChunk> _chunksToDraw = [];

    private readonly Dictionary<int, DepthBufferSnapshot> _depthSnapshots = [];

    private readonly HashSet<Point2> _drawableChunks = [];

    private readonly Dictionary<Camera, TerrainVisibilityBoundary> _visibilityBoundaries = [];

    private readonly Func<Point2, bool> _isDrawable;

    private Vector2 _visibilityStartEnd;

    private readonly TerrainUploadScheduler _uploads = new();

    private readonly List<TerrainUploadScheduler.Candidate> _uploadCandidates = [];

    private readonly Dictionary<int, (Vector2 Center, float Visibility, BoundingFrustum Frustum, long Frame)>
        _uploadViews = [];

    private readonly SamplerState _samplerState = new()
    {
        AddressModeU = TextureAddressMode.Clamp,
        AddressModeV = TextureAddressMode.Clamp,
        FilterMode = TextureFilterMode.Point,
        MaxLod = 0f
    };

    private readonly SamplerState _samplerStateMips = new()
    {
        AddressModeU = TextureAddressMode.Clamp,
        AddressModeV = TextureAddressMode.Clamp,
        FilterMode = TextureFilterMode.PointMipLinear,
        MaxLod = 4f
    };

    private readonly SubsystemAnimatedTextures _subsystemAnimatedTextures;

    private readonly SubsystemSkyPresentation _subsystemSky;

    private readonly SubsystemTerrain _subsystemTerrain;

    private readonly SubsystemTerrainPresentation _presentation;

    private sealed class StagedUpload(object token) : IDisposable
    {
        internal object Token { get; } = token;

        internal DynamicArray<TerrainChunkGeometry.Buffer>? buffers;

        internal VertexBuffer?[]? lighting;

        internal VertexBuffer?[]? geometry;

        internal void Publish(TerrainChunkPresentation presentation)
        {
            if (buffers != null) { buffers = presentation.ExchangeBuffers(buffers); }

            if (lighting == null) { return; }

            for (var i = 0; i < lighting.Length; i++)
            {
                var buffer = presentation.Buffers[i];
                if (geometry?[i] is { } replacement)
                {
                    geometry[i] = buffer.VertexBuffer;
                    buffer.VertexBuffer = replacement;
                }

                (buffer.LightingBuffer, lighting[i]) = (lighting[i], buffer.LightingBuffer);
            }
        }

        public void Dispose()
        {
            if (buffers != null)
            {
                foreach (var buffer in buffers) { buffer.Dispose(); }
            }

            if (lighting != null)
            {
                foreach (var buffer in lighting) { buffer?.Dispose(); }
            }

            if (geometry != null)
            {
                foreach (var buffer in geometry) { buffer?.Dispose(); }
            }
        }
    }

    private readonly Dictionary<TerrainChunk, StagedUpload> _staged = [];

    private HashSet<TerrainChunk>? _activeCohort;

    private TerrainLightUploadGroup? _activeLightGroup;

    private readonly Dictionary<TerrainChunk, TerrainLightUploadGroup> _lightGroupsByChunk = [];

    private readonly List<TerrainLightUploadGroup> _lightGroups = [];

    private TerrainMainWorkRequest? _commitRequest;

    internal void InvalidateStagedGeometry(TerrainChunk? chunk = null)
    {
        if (chunk != null && _activeCohort?.Contains(chunk) != true && !_staged.ContainsKey(chunk)) { return; }

        _commitRequest?.Dispose();
        _commitRequest = null;
        foreach (var upload in _staged.Values) { upload.Dispose(); }

        _staged.Clear();
        _activeCohort = null;
        _activeLightGroup = null;
    }

    public TerrainRenderer(SubsystemTerrainPresentation presentation)
    {
        _presentation = presentation;
        _isDrawable = _drawableChunks.Contains;
        _depthFramebufferFetch = Display.SupportsDepthFramebufferFetch;
        _waterComparer = Comparer<TerrainChunk>.Create(CompareWaterChunks);
        _subsystemTerrain = presentation.TerrainSubsystem;
        _subsystemSky = _subsystemTerrain.Project.FindSubsystem<SubsystemSkyPresentation>(true)!;
        _subsystemAnimatedTextures = presentation.SubsystemAnimatedTextures;
        try
        {
            _opaqueShader = new Shader(
                ShaderCodeManager.GetFast("Shaders/Opaque.vsh"),
                ShaderCodeManager.GetFast("Shaders/Opaque.psh"),
                new ShaderMacro("TERRAIN_LIGHT_RESPONSE")
            );
            _alphaTestedShader = new Shader(
                ShaderCodeManager.GetFast("Shaders/AlphaTested.vsh"),
                ShaderCodeManager.GetFast("Shaders/AlphaTested.psh"),
                new ShaderMacro("ALPHATESTED"),
                new ShaderMacro("OPAQUE_CUTOUT"),
                new ShaderMacro("TERRAIN_LIGHT_RESPONSE")
            );
            var waterMacros = new List<ShaderMacro> { new("TERRAIN_LIGHT_RESPONSE") };
            if (_depthFramebufferFetch) { waterMacros.Add(new ShaderMacro("FRAMEBUFFER_DEPTH_FETCH")); }

            _transparentShader = new Shader(
                ShaderCodeManager.GetFast("Shaders/Transparent.vsh"),
                ShaderCodeManager.GetFast("Shaders/Transparent.psh"),
                waterMacros.ToArray()
            );
            _waterDepthShader = new Shader(
                ShaderCodeManager.GetFast("Shaders/Transparent.vsh"),
                ShaderCodeManager.GetFast("Shaders/DepthOnly.psh")
            );
            Display.DeviceReset += DisplayDeviceReset;
        }
        catch (Exception constructionError)
        {
            try { Dispose(); }
            catch (Exception cleanupError) { throw new AggregateException(constructionError, cleanupError); }

            throw;
        }
    }

    public string ChunksGpuMemoryUsage
    {
        get
        {
            var gpuBytes = 0L;
            var allocatedChunks = _subsystemTerrain.Terrain.AllocatedChunks;
            foreach (var terrainChunk in allocatedChunks)
            {
                foreach (var buffer in _presentation.ChunkPresentations.Get(terrainChunk).Buffers)
                {
                    gpuBytes += buffer.VertexBuffer.GetGpuMemoryUsage();
                    gpuBytes += buffer.LightingBuffer?.GetGpuMemoryUsage() ?? 0;
                    gpuBytes += buffer.IndexBuffer.GetGpuMemoryUsage();
                }
            }

            return $"{gpuBytes / 1024 / 1024:0.0}MB";
        }
    }

    public void Dispose()
    {
        InvalidateStagedGeometry();
        Display.DeviceReset -= DisplayDeviceReset;
        _uploads.Clear();
        _uploadCandidates.Clear();
        _drawableChunks.Clear();
        _visibilityBoundaries.Clear();
        foreach (var depth in _depthSnapshots.Values) { depth.Dispose(); }

        _depthSnapshots.Clear();
        _uploadViews.Clear();
        var errors = new List<Exception>();
        foreach (var shader in new[] { _opaqueShader, _alphaTestedShader, _transparentShader, _waterDepthShader })
        {
            try { shader?.Dispose(); }
            catch (Exception error) { errors.Add(error); }
        }

        _opaqueShader = null!;
        _alphaTestedShader = null!;
        _transparentShader = null!;
        _waterDepthShader = null!;
        if (errors.Count > 0) { throw new AggregateException("Could not dispose terrain shaders.", errors); }
    }

    private void UploadReadyGeometry(Camera camera, TerrainChunk[] chunks)
    {
        var center = camera.ViewPosition.XZ;
        var visibilityRange = _subsystemSky.VisibilityRange;
        var locations = _subsystemTerrain.Demands.Locations.Values.ToArray();
        var frame = Time.FrameIndex;
        foreach (var stale in _uploadViews.Where(pair => pair.Value.Frame < frame - 1).Select(pair => pair.Key)
                     .ToArray())
        {
            _uploadViews.Remove(stale);
        }

        _uploadViews[camera.GameWidget.GameWidgetIndex] = (center, visibilityRange, camera.ViewFrustum, frame);
        PrepareCohortUploads(center, chunks);
        _uploadCandidates.Clear();
        foreach (var chunk in chunks)
        {
            var presentation = _presentation.ChunkPresentations.Get(chunk);
            if (!CanScheduleUpload(chunk, presentation)) { continue; }

            if (!presentation.CanUploadGeometry(chunk))
            {
                continue;
            }

            var nearest = Vector2.DistanceSquared(center, chunk.Center);
            var visible = NetworkTerrainPolicy.IsTerrainChunkRelevant(chunk.Center, center, visibilityRange);
            foreach (var location in locations)
            {
                var distance = Vector2.DistanceSquared(location.Center, chunk.Center);
                nearest = Math.Min(nearest, distance);
                visible |= NetworkTerrainPolicy.IsTerrainChunkRelevant(
                    chunk.Center,
                    location.Center,
                    location.VisibilityDistance
                );
            }

            foreach (var view in _uploadViews.Values)
            {
                var distance = Vector2.DistanceSquared(view.Center, chunk.Center);
                nearest = Math.Min(nearest, distance);
                visible |= NetworkTerrainPolicy.IsTerrainChunkRelevant(chunk.Center, view.Center, view.Visibility);
            }

            if (visible ||
                _activeCohort?.Contains(chunk) == true)
            {
                _uploadCandidates.Add(
                    new TerrainUploadScheduler.Candidate(
                        chunk,
                        !presentation.GeometryUploaded,
                        nearest,
                        _subsystemTerrain.Computations.IsInteractive(chunk) || _lightGroupsByChunk.ContainsKey(chunk)
                    )
                );
            }
        }

        _uploads.Upload(Time.FrameIndex, _uploadCandidates, TryUploadGeometry);
        CommitCohortUploads();
    }

    private bool CanScheduleUpload(TerrainChunk chunk, TerrainChunkPresentation mesh)
    {
        var edit = _presentation.EditCohorts.Find(chunk);
        var light = _lightGroupsByChunk.GetValueOrDefault(chunk);
        if (mesh.HasDisplayedLightPreview && edit == null) { return true; }

        if (_activeCohort?.Contains(chunk) == true)
        {
            return !_staged.ContainsKey(chunk) &&
                   (_activeLightGroup != null
                       ? ReferenceEquals(light, _activeLightGroup)
                       : (light == null || mesh.HasDisplayedLightPreview) && ReferenceEquals(edit, _activeCohort));
        }

        return edit == null && light == null && (!mesh.GeometryUploaded || !chunk.HasPendingLightingPresentation);
    }

    private bool MeshReady(TerrainChunk chunk)
    {
        return !chunk.IsDisposed &&
               _presentation.ChunkPresentations.TryGet(chunk, out var mesh) &&
               (mesh.HasCurrentUploadedGeometry(chunk) || mesh.CanUploadGeometry(chunk));
    }

    private bool EditGroupCurrent(HashSet<TerrainChunk> group)
    {
        return group.Count != 0 &&
               group.All(chunk =>
                   (!_lightGroupsByChunk.ContainsKey(chunk) ||
                    _presentation.ChunkPresentations.Get(chunk).HasDisplayedLightPreview) &&
                   ReferenceEquals(_presentation.EditCohorts.Find(chunk), group)
               );
    }

    private bool EditGroupReady(HashSet<TerrainChunk> group) => EditGroupCurrent(group) && group.All(MeshReady);

    private bool LightGroupReady(TerrainLightUploadGroup group)
    {
        return group.Members.Count != 0 &&
               group.Members.All(chunk => MeshReady(chunk) &&
                                          !(_presentation.ChunkPresentations.Get(chunk).HasDisplayedLightPreview &&
                                            _presentation.ChunkPresentations.Get(chunk).CanUploadGeometry(chunk))
               ) &&
               group.Edits.All(edit => edit.All(chunk => ReferenceEquals(_presentation.EditCohorts.Find(chunk), edit))
               ) &&
               LightSourcesReady(group);
    }

    private bool LightSourcesReady(TerrainLightUploadGroup group) =>
        _subsystemTerrain.ReplicaLighting is { } replica &&
        group.Sources.All(pair => replica.CanPresent(pair.Key, pair.Value));

    private bool CohortReady(HashSet<TerrainChunk> group)
    {
        return _activeLightGroup is { } light ? LightGroupReady(light) : EditGroupReady(group);
    }

    private void BuildLightGroups(Vector2 center, TerrainChunk[] chunks)
    {
        var previousMembers = _lightGroupsByChunk.Keys.ToArray();
        _lightGroups.Clear();
        _lightGroupsByChunk.Clear();
        if (_subsystemTerrain.ReplicaLighting is not { } replica) { return; }

        var batches = new HashSet<TerrainLightPresentationBatch>();
        foreach (var chunk in chunks)
        {
            if (chunk.LightingPresentationBatch is { IsPending: true } batch) { batches.Add(batch); }
        }

        replica.SelectPresentationBatches(batches);
        if (batches.Count == 0)
        {
            UpdateLightReservations(previousMembers, null);
            return;
        }

        var visible = new List<(TerrainChunk Chunk, TerrainChunkPresentation Mesh)>();
        foreach (var chunk in chunks)
        {
            if (_presentation.ChunkPresentations.TryGet(chunk, out var mesh) &&
                (mesh.GeometryUploaded || mesh.CanUploadGeometry(chunk)) &&
                _uploadViews.Values.Any(view =>
                    NetworkTerrainPolicy.GetChunkDistanceSquared(chunk.Center, view.Center) <=
                    view.Visibility * view.Visibility &&
                    (view.Frustum.Intersection(chunk.BoundingBox) ||
                     _activeLightGroup?.Members.Contains(chunk) == true)
                ))
            {
                visible.Add((chunk, mesh));
            }
        }

        foreach (var batch in batches)
        {
            var sources = replica.CapturePresentationSources(batch);
            var group = new TerrainLightUploadGroup();
            var required = new List<TerrainLightPresentationBatch.Source>();
            var hasDisplayedMember = false;
            foreach (var source in sources)
            {
                var affectsVisibleMesh = false;
                foreach (var (chunk, mesh) in visible)
                {
                    if (!TerrainLightUploadGroup.IsAffected(chunk, mesh, source)) { continue; }

                    affectsVisibleMesh = true;
                    hasDisplayedMember |= mesh.GeometryUploaded;
                    group.Members.Add(chunk);
                    if (_presentation.EditCohorts.Find(chunk) is { } edit) { group.Edits.Add(edit); }
                }

                if (affectsVisibleMesh) { required.Add(source); }
            }

            // Ready first meshes follow a visible light change without waiting for unfinished first meshes.
            if (!hasDisplayedMember)
            {
                batch.Release();
                continue;
            }

            foreach (var edit in group.Edits) { group.Members.UnionWith(edit); }

            group.Sources.Add(batch, required.ToArray());
            for (var i = _lightGroups.Count - 1; i >= 0; i--)
            {
                if (!group.Members.Overlaps(_lightGroups[i].Members)) { continue; }

                group.Include(_lightGroups[i]);
                _lightGroups.RemoveAt(i);
            }

            _lightGroups.Add(group);
        }

        foreach (var group in _lightGroups)
        {
            foreach (var chunk in group.Members) { _lightGroupsByChunk.Add(chunk, group); }
        }

        var priority = _lightGroups.Where(LightSourcesReady)
            .MinBy(group => group.Members.Min(chunk => Vector2.DistanceSquared(chunk.Center, center)));
        UpdateLightReservations(previousMembers, priority);
    }

    private void UpdateLightReservations(TerrainChunk[] previousMembers, TerrainLightUploadGroup? priorityGroup)
    {
        foreach (var chunk in previousMembers)
        {
            if (!_lightGroupsByChunk.ContainsKey(chunk) &&
                _presentation.ChunkPresentations.TryGet(chunk, out var mesh))
            {
                mesh.lightingCohortPending = false;
                mesh.lightingPresentationPriority = false;
            }
        }

        foreach (var group in _lightGroups)
        {
            var priority = ReferenceEquals(group, priorityGroup) ||
                           group.Members.Any(_subsystemTerrain.Computations.IsInteractive);
            foreach (var chunk in group.Members)
            {
                if (!_presentation.ChunkPresentations.TryGet(chunk, out var mesh) ||
                    (mesh.lightingCohortPending && mesh.lightingPresentationPriority == priority))
                {
                    continue;
                }

                mesh.lightingCohortPending = true;
                mesh.lightingPresentationPriority = priority;
                _subsystemTerrain.Computations.Request(chunk);
            }
        }
    }

    private void PrepareCohortUploads(Vector2 center, TerrainChunk[] chunks)
    {
        BuildLightGroups(center, chunks);
        foreach (var edit in _presentation.EditCohorts.Groups)
        {
            if (edit.All(chunk => _presentation.ChunkPresentations.Get(chunk).CanRetainDisplayedLight(chunk)))
            {
                if (_activeLightGroup != null && edit.Overlaps(_activeLightGroup.Members) && EditGroupReady(edit))
                {
                    InvalidateStagedGeometry();
                }
            }
            else
            {
                foreach (var chunk in edit)
                {
                    _presentation.ChunkPresentations.Get(chunk).CancelDisplayedLightPreview();
                }
            }
        }

        if (_activeCohort != null)
        {
            if (_activeLightGroup is { } previous)
            {
                var current = _lightGroups.FirstOrDefault(previous.Matches);
                if (current == null) { InvalidateStagedGeometry(); }
                else
                {
                    _activeLightGroup = current;
                    _activeCohort = current.Members;
                }
            }

            else if (!EditGroupCurrent(_activeCohort)) { InvalidateStagedGeometry(); }

            if (_activeCohort != null)
            {
                DiscardStaleUploads();
                return;
            }
        }

        _activeCohort = _presentation.EditCohorts.Groups.Where(EditGroupReady)
            .MinBy(group => group.Min(chunk => Vector2.DistanceSquared(chunk.Center, center)));
        if (_activeCohort != null) { return; }

        _activeLightGroup = _lightGroups.Where(LightGroupReady)
            .MinBy(group => group.Members.Min(chunk => Vector2.DistanceSquared(chunk.Center, center)));
        _activeCohort = _activeLightGroup?.Members;
        if (_subsystemTerrain.ReplicaLighting is { } replica)
        {
            // Pin the batch that can upload first. A different batch must not hold updates while
            // the renderer is already staging another group.
            var next = _activeLightGroup ??
                       _lightGroups.Where(LightSourcesReady)
                           .MinBy(group => group.Members.Min(chunk => Vector2.DistanceSquared(chunk.Center, center)));
            if (next != null) { replica.TryHoldPresentation(next.Sources); }
        }
    }

    private void DiscardStaleUploads()
    {
        foreach (var (chunk, upload) in _staged)
        {
            if (_activeCohort!.Contains(chunk) &&
                _presentation.ChunkPresentations.TryGet(chunk, out var mesh) &&
                mesh.CanPublishUpload(chunk, upload.Token))
            {
                continue;
            }

            _staged.Remove(chunk);
            upload.Dispose();
        }
    }

    private void CommitCohortUploads()
    {
        if (_activeCohort is not { } group || !CohortReady(group))
        {
            _commitRequest?.Dispose();
            _commitRequest = null;
            return;
        }

        if (group.Any(chunk => !_staged.ContainsKey(chunk) &&
                               !_presentation.ChunkPresentations.Get(chunk).HasCurrentUploadedGeometry(chunk)
            ))
        {
            return;
        }

        _commitRequest ??= _subsystemTerrain.WorkExecutor.CreateMainRequest();
        if (!_commitRequest.TryEnter(2)) { return; }

        var started = Stopwatch.GetTimestamp();
        var published = new List<StagedUpload>();
        try
        {
            if (_staged.Any(pair => !_presentation.ChunkPresentations.Get(pair.Key)
                    .CanPublishUpload(pair.Key, pair.Value.Token)
                ) ||
                !CohortReady(group))
            {
                return;
            }

            // No drawing or terrain mutation can interleave these pointer/stamp switches.
            foreach (var (chunk, upload) in _staged)
            {
                var mesh = _presentation.ChunkPresentations.Get(chunk);
                upload.Publish(mesh);
                published.Add(upload);

                mesh.MarkUploaded();
                mesh.NewGeometryData = false;
            }

            _staged.Clear();
            if (_activeLightGroup is { } light)
            {
                _subsystemTerrain.ReplicaLighting?.CompletePresentation(light.Sources);

                foreach (var edit in light.Edits) { _presentation.EditCohorts.Complete(edit); }
            }
            else { _presentation.EditCohorts.Complete(group); }

            _activeLightGroup = null;
            _activeCohort = null;
            foreach (var chunk in group) { FinishInteractiveUpload(chunk); }
        }
        finally
        {
            _commitRequest.Leave();
            _commitRequest.Dispose();
            _commitRequest = null;
            foreach (var upload in published) { upload.Dispose(); }

            _uploads.RecordWork(Stopwatch.GetElapsedTime(started));
        }
    }

    private bool TryUploadGeometry(TerrainChunk chunk)
    {
        if (chunk.IsDisposed) { return false; }

        var presentation = _presentation.ChunkPresentations.Get(chunk);
        if (!Monitor.TryEnter(presentation.Geometry)) { return false; }

        try
        {
            if (!presentation.CanUploadGeometry(chunk) || !CanScheduleUpload(chunk, presentation))
            {
                return false;
            }

            if (_activeCohort?.Contains(chunk) == true &&
                !(presentation.HasDisplayedLightPreview &&
                  _presentation.EditCohorts.Find(chunk) == null))
            {
                _staged.Add(chunk, StageUpload(presentation));
                return true;
            }

            using var upload = StageUpload(presentation);
            upload.Publish(presentation);
            presentation.MarkUploaded();
            presentation.NewGeometryData = false;
            FinishInteractiveUpload(chunk);

            return true;
        }
        finally { Monitor.Exit(presentation.Geometry); }
    }

    private void FinishInteractiveUpload(TerrainChunk chunk)
    {
        var mesh = _presentation.ChunkPresentations.Get(chunk);
        if (_subsystemTerrain.Computations.IsInteractive(chunk) && mesh.HasCurrentUploadedGeometry(chunk))
        {
            _subsystemTerrain.Computations.SetInteractive(chunk, false);
        }

        if (!mesh.FinishInteractiveUpload()) { return; }

        // The preview reuses uploaded slices; maintenance subsequently refreshes all lighting/data.
        mesh.RequestMeshRebuild();
        _subsystemTerrain.Computations.Request(chunk);
    }

    internal void PrepareView(Camera camera)
    {
        var xZ = camera.ViewPosition.XZ;
        var visibilityRangeSquared = MathUtils.Sqr(_subsystemSky.VisibilityRange);
        var viewFrustum = camera.ViewFrustum;
        _chunksToDraw.Clear();
        _drawableChunks.Clear();
        var allocatedChunks = _subsystemTerrain.Terrain.AllocatedChunks;
        UploadReadyGeometry(camera, allocatedChunks);
        foreach (var chunk in allocatedChunks)
        {
            if (!_presentation.ChunkPresentations.TryGet(chunk, out var presentation) ||
                !ClientChunkDerivationPipeline.CanDraw(_subsystemTerrain.ContentRole, chunk, presentation))
            {
                continue;
            }

            _drawableChunks.Add(chunk.Coords);
            presentation.DrawDistanceSquared = Vector2.DistanceSquared(xZ, chunk.Center);
            if (NetworkTerrainPolicy.GetChunkDistanceSquared(chunk.Center, xZ) <= visibilityRangeSquared &&
                viewFrustum.Intersection(chunk.BoundingBox))
            {
                _chunksToDraw.Add(chunk);
            }
        }

        if (!_visibilityBoundaries.TryGetValue(camera, out var boundary))
        {
            boundary = new TerrainVisibilityBoundary();
            _visibilityBoundaries.Add(camera, boundary);
        }

        boundary.Update(xZ, _subsystemSky.VisibilityRange, Time.FrameDuration, _isDrawable);
        _visibilityStartEnd = new Vector2(boundary.DisplayDistance * 0.8f, boundary.DisplayDistance);
        ChunksDrawn = 0;
        ChunkDrawCalls = 0;
        ChunkTrianglesDrawn = 0;
    }

    public void DrawOpaque(Camera camera)
    {
        // The sky pass initializes its atmosphere before terrain applies the visible terrain boundary.
        _subsystemSky.ViewVisibilityStartEnd = _visibilityStartEnd;
        var viewPosition = camera.ViewPosition;
        var v = new Vector3(MathUtils.Floor(viewPosition.X), 0f, MathUtils.Floor(viewPosition.Z));
        var value = Matrix.CreateTranslation(v - viewPosition) *
                    camera.ViewMatrix.OrientationMatrix *
                    camera.ProjectionMatrix;
        Display.BlendState = BlendState.Opaque;
        Display.DepthStencilState = DepthStencilState.Default;
        Display.RasterizerState = RasterizerState.CullCounterClockwiseScissor;
        _opaqueShader.GetParameter("u_origin", true).SetValue(v.XZ);
        _opaqueShader.GetParameter("u_viewProjectionMatrix", true).SetValue(value);
        _opaqueShader.GetParameter("u_viewPosition", true).SetValue(viewPosition);
        _opaqueShader.GetParameter("u_samplerState", true)
            .SetValue(
                Configuration.ClientConfiguration.Preferences.TerrainMipmapsEnabled
                    ? _samplerStateMips
                    : _samplerState
            );
        LightingManager.BindTerrainEnvironment(_opaqueShader, _subsystemTerrain);
        _subsystemSky.BindAtmosphere(_opaqueShader, camera);
        foreach (var terrainChunk in _chunksToDraw)
        {
            var subsetMask = 16;
            if (viewPosition.Z > terrainChunk.BoundingBox.Min.Z)
            {
                subsetMask |= 1;
            }

            if (viewPosition.X > terrainChunk.BoundingBox.Min.X)
            {
                subsetMask |= 2;
            }

            if (viewPosition.Z < terrainChunk.BoundingBox.Max.Z)
            {
                subsetMask |= 4;
            }

            if (viewPosition.X < terrainChunk.BoundingBox.Max.X)
            {
                subsetMask |= 8;
            }

            DrawTerrainChunkGeometrySubsets(_opaqueShader, terrainChunk, subsetMask);
            ChunksDrawn++;
        }
    }

    public void DrawAlphaTested(Camera camera)
    {
        var viewPosition = camera.ViewPosition;
        var v = new Vector3(MathUtils.Floor(viewPosition.X), 0f, MathUtils.Floor(viewPosition.Z));
        var value = Matrix.CreateTranslation(v - viewPosition) *
                    camera.ViewMatrix.OrientationMatrix *
                    camera.ProjectionMatrix;
        Display.BlendState = BlendState.Opaque;
        Display.DepthStencilState = DepthStencilState.Default;
        Display.RasterizerState = RasterizerState.CullCounterClockwiseScissor;
        _alphaTestedShader.GetParameter("u_origin", true).SetValue(v.XZ);
        _alphaTestedShader.GetParameter("u_viewProjectionMatrix", true).SetValue(value);
        _alphaTestedShader.GetParameter("u_viewPosition", true).SetValue(viewPosition);
        _alphaTestedShader.GetParameter("u_samplerState", true)
            .SetValue(
                Configuration.ClientConfiguration.Preferences.TerrainMipmapsEnabled
                    ? _samplerStateMips
                    : _samplerState
            );
        LightingManager.BindTerrainEnvironment(_alphaTestedShader, _subsystemTerrain);
        _subsystemSky.BindAtmosphere(_alphaTestedShader, camera);
        _alphaTestedShader.GetParameter("u_alphaThreshold").SetValue(0.5f);
        foreach (var terrainChunk in _chunksToDraw)
        {
            const int subsetsMask = 32;
            DrawTerrainChunkGeometrySubsets(_alphaTestedShader, terrainChunk, subsetsMask);
        }
    }

    public void DrawTransparent(Camera camera)
    {
        if (!HasWaterGeometry()) { return; }

        if (!_depthFramebufferFetch)
        {
            var viewport = Display.Viewport;
            var view = camera.GameWidget.GameWidgetIndex;
            var format = Display.RenderTarget?.DepthFormat ?? DepthFormat.Depth24Stencil8;
            if (!_depthSnapshots.TryGetValue(view, out var depth) ||
                depth.Texture.Width != viewport.Width ||
                depth.Texture.Height != viewport.Height ||
                depth.Format != format)
            {
                _depthSnapshots.Remove(view);
                depth?.Dispose();
                depth = new DepthBufferSnapshot(viewport.Width, viewport.Height, format);
                _depthSnapshots[view] = depth;
            }

            depth.Capture();
            _transparentShader.GetParameter("u_sceneDepth").SetValue(depth.Texture);
            _transparentShader.GetParameter("u_sceneDepthSampler").SetValue(SamplerState.PointClamp);
            _transparentShader.GetParameter("u_depthUvScale").SetValue(
                new Vector2(0.5f, Display.RenderTarget == null ? 0.5f : -0.5f)
            );
        }

        var projection = camera.ProjectionMatrix;
        _transparentShader.GetParameter("u_depthProjection").SetValue(
            new Vector4(projection.M33, projection.M43, projection.M34, projection.M44)
        );
        _transparentShader.GetParameter("u_viewDirection").SetValue(camera.ViewDirection);
        _transparentShader.GetParameter("u_depthScaleBias").SetValue(
            Display.UseReducedZRange ? new Vector2(2f, -1f) : new Vector2(1f, 0f)
        );
        _transparentShader.GetParameter("u_underWater").SetValue(_subsystemSky.ViewUnderWaterDepth > 0f ? 1f : 0f);

        var viewPosition = camera.ViewPosition;
        var v = new Vector3(MathUtils.Floor(viewPosition.X), 0f, MathUtils.Floor(viewPosition.Z));
        var value = Matrix.CreateTranslation(v - viewPosition) *
                    camera.ViewMatrix.OrientationMatrix *
                    camera.ProjectionMatrix;
        Display.BlendState = BlendState.AlphaBlend;
        Display.DepthStencilState = DepthStencilState.DepthRead;
        Display.RasterizerState = _subsystemSky.ViewUnderWaterDepth > 0f
            ? RasterizerState.CullClockwiseScissor
            : RasterizerState.CullCounterClockwiseScissor;
        _transparentShader.GetParameter("u_origin", true).SetValue(v.XZ);
        _transparentShader.GetParameter("u_viewProjectionMatrix", true).SetValue(value);
        _transparentShader.GetParameter("u_viewPosition", true).SetValue(viewPosition);
        _transparentShader.GetParameter("u_samplerState", true)
            .SetValue(
                Configuration.ClientConfiguration.Preferences.TerrainMipmapsEnabled
                    ? _samplerStateMips
                    : _samplerState
            );
        LightingManager.BindTerrainEnvironment(_transparentShader, _subsystemTerrain);
        _subsystemSky.BindAtmosphere(_transparentShader, camera);
        _waterSortCenter = camera.ViewPosition.XZ;
        Array.Sort(_chunksToDraw.Array, 0, _chunksToDraw.Count, _waterComparer);
        foreach (var terrainChunk in _chunksToDraw)
        {
            const int subsetsMask = 64;
            DrawTerrainChunkGeometrySubsets(_transparentShader, terrainChunk, subsetsMask);
        }

        Display.DepthStencilState = DepthStencilState.Default;
        Display.BlendState = BlendState.DepthOnly;
        _waterDepthShader.GetParameter("u_origin").SetValue(v.XZ);
        _waterDepthShader.GetParameter("u_viewProjectionMatrix").SetValue(value);
        foreach (var chunk in _chunksToDraw)
        {
            DrawTerrainChunkGeometrySubsets(_waterDepthShader, chunk, 64, false);
        }

        Display.BlendState = BlendState.AlphaBlend;
    }

    private int CompareWaterChunks(TerrainChunk first, TerrainChunk second)
    {
        return Vector2.DistanceSquared(_waterSortCenter, second.Center)
            .CompareTo(Vector2.DistanceSquared(_waterSortCenter, first.Center));
    }

    private bool HasWaterGeometry()
    {
        foreach (var chunk in _chunksToDraw)
        {
            foreach (var buffer in _presentation.ChunkPresentations.Get(chunk).Buffers)
            {
                if (buffer.SubsetIndexBufferEnds[6] > buffer.SubsetIndexBufferStarts[6]) { return true; }
            }
        }

        return false;
    }

    public void DisplayDeviceReset()
    {
        InvalidateStagedGeometry();
        _subsystemTerrain.WorkExecutor.EnterMain();
        try
        {
            _presentation.MeshUpdater.RequestAllMeshesRebuild(false);
            var allocatedChunks = _subsystemTerrain.Terrain.AllocatedChunks;
            foreach (var terrainChunk in allocatedChunks)
            {
                _presentation.ChunkPresentations.Get(terrainChunk).GeometryUploaded = false;
                _presentation.ChunkPresentations.Get(terrainChunk).NewGeometryData = false;
                if (_subsystemTerrain.ContentRole == TerrainContentRole.Replica)
                {
                    _presentation.ChunkPresentations.Get(terrainChunk).RequestMeshRebuild();
                }

                DisposeTerrainChunkGeometryVertexIndexBuffers(terrainChunk);
            }
        }
        finally
        {
            _subsystemTerrain.WorkExecutor.LeaveMain();
        }
    }

    public void DisposeTerrainChunkGeometryVertexIndexBuffers(TerrainChunk chunk)
    {
        foreach (var buffer in _presentation.ChunkPresentations.Get(chunk).Buffers)
        {
            buffer.Dispose();
        }

        _presentation.ChunkPresentations.Get(chunk).Buffers.Clear();
    }

    private static StagedUpload StageUpload(TerrainChunkPresentation presentation)
    {
        var upload = new StagedUpload(presentation.GeometryUploadToken!);
        try
        {
            if (presentation.CanReuseUploadedTopology)
            {
                if (!presentation.HasChangedLighting) { return upload; }

                upload.lighting = new VertexBuffer?[presentation.Buffers.Count];
                for (var i = 0; i < presentation.Buffers.Count; i++)
                {
                    var buffer = presentation.Buffers[i];
                    var lighting = new VertexBuffer(
                        TerrainVertexLighting.VertexDeclaration,
                        buffer.VertexBuffer.VerticesCount
                    );
                    upload.lighting[i] = lighting;
                    var slices = presentation.Draws[buffer.Texture];
                    if (buffer.LightingBuffer != null) { UploadLightingStream(slices, lighting, buffer.VertexRange); }
                    else
                    {
                        // First display uses the interleaved stream. Migrate only when geometry can be retained.
                        upload.geometry ??= new VertexBuffer?[presentation.Buffers.Count];
                        var geometry = new VertexBuffer(
                            TerrainGeometryVertex.VertexDeclaration,
                            buffer.VertexBuffer.VerticesCount
                        );
                        upload.geometry[i] = geometry;
                        UploadTerrainVertexStreams(slices, geometry, lighting, buffer.VertexRange);
                    }
                }
            }
            else
            {
                upload.buffers = [];
                var separateLighting = presentation.Buffers.Count != 0 &&
                                       presentation.Buffers[0].LightingBuffer != null;
                CompileDrawSubsets(presentation.Draws, upload.buffers, separateLighting: separateLighting);
            }

            return upload;
        }
        catch
        {
            upload.Dispose();
            throw;
        }
    }

    public static void CompileDrawSubsets(
        Dictionary<Texture2D, TerrainGeometry[]> list,
        DynamicArray<TerrainChunkGeometry.Buffer> buffers,
        Func<TerrainVertex, TerrainVertex>? vertexTransform = null,
        bool separateLighting = false
    )
    {
        foreach (var (key, geometry) in list)
        {
            var rangeStart = 0;
            var geometryItemsCount = 7 * TerrainChunk.SlicesCount;
            while (rangeStart < geometryItemsCount)
            {
                var vertexCount = 0;
                var indexCount = 0;
                int i;
                for (i = rangeStart; i < geometryItemsCount; i++)
                {
                    var subsetIndex = i / TerrainChunk.SlicesCount;
                    var sliceIndex = i % TerrainChunk.SlicesCount;
                    var terrainGeometrySubset = geometry[sliceIndex].Subsets[subsetIndex];
                    if (vertexTransform != null)
                    {
                        var tmpList = new DynamicArray<TerrainVertex>();
                        foreach (var terrainVertex in terrainGeometrySubset.Vertices)
                        {
                            var vertex = vertexTransform(terrainVertex);
                            tmpList.Add(vertex);
                        }

                        terrainGeometrySubset.Vertices = tmpList;
                    }

                    if (vertexCount + terrainGeometrySubset.Vertices.Count > 65535 && i > rangeStart)
                    {
                        break;
                    }

                    vertexCount += terrainGeometrySubset.Vertices.Count;
                    indexCount += terrainGeometrySubset.Indices.Count;
                }

                if (vertexCount > 0 && indexCount > 0)
                {
                    var buffer = new TerrainChunkGeometry.Buffer
                    {
                        IndexBuffer = new IndexBuffer(IndexFormat.ThirtyTwoBits, indexCount),
                        Texture = key,
                        VertexRange = (rangeStart, i),
                        VertexBuffer = new VertexBuffer(
                            separateLighting
                                ? TerrainGeometryVertex.VertexDeclaration
                                : TerrainVertex.VertexDeclaration,
                            vertexCount
                        )
                    };
                    buffers.Add(buffer);
                    if (separateLighting)
                    {
                        buffer.LightingBuffer = new VertexBuffer(TerrainVertexLighting.VertexDeclaration, vertexCount);
                        UploadTerrainVertexStreams(
                            geometry,
                            buffer.VertexBuffer,
                            buffer.LightingBuffer,
                            (rangeStart, i)
                        );
                    }

                    var vertexOffset = 0;
                    var indexOffset = 0;
                    for (var j = rangeStart; j < i; j++)
                    {
                        var subsetIndex = j / TerrainChunk.SlicesCount;
                        var sliceIndex = j % TerrainChunk.SlicesCount;
                        var terrainGeometrySubset2 = geometry[sliceIndex].Subsets[subsetIndex];
                        if (sliceIndex == 0 || j == rangeStart)
                        {
                            buffer.SubsetIndexBufferStarts[subsetIndex] = indexOffset;
                        }

                        if (terrainGeometrySubset2.Indices.Count > 0)
                        {
                            _tmpIndices.Count = terrainGeometrySubset2.Indices.Count;
                            ShiftIndices(
                                terrainGeometrySubset2.Indices.Array,
                                _tmpIndices.Array,
                                vertexOffset,
                                terrainGeometrySubset2.Indices.Count
                            );
                            buffer.IndexBuffer.SetData(_tmpIndices.Array, 0, _tmpIndices.Count, indexOffset);
                            if (terrainGeometrySubset2.RemovableBlocks is { Count: > 0 } blocks)
                            {
                                buffer.RemovableBlocks ??= [];
                                foreach (var block in blocks)
                                {
                                    buffer.RemovableBlocks.Add(
                                        block with
                                        {
                                            Start = block.Start + indexOffset,
                                            End = block.End + indexOffset
                                        }
                                    );
                                }
                            }

                            indexOffset += _tmpIndices.Count;
                        }

                        if (terrainGeometrySubset2.Vertices.Count > 0)
                        {
                            if (!separateLighting)
                            {
                                buffer.VertexBuffer.SetData(
                                    terrainGeometrySubset2.Vertices.Array,
                                    0,
                                    terrainGeometrySubset2.Vertices.Count,
                                    vertexOffset
                                );
                            }

                            vertexOffset += terrainGeometrySubset2.Vertices.Count;
                        }

                        if (sliceIndex == TerrainChunk.SlicesCount - 1 || j == i - 1)
                        {
                            buffer.SubsetIndexBufferEnds[subsetIndex] = indexOffset;
                        }
                    }
                }

                rangeStart = i;
            }
        }
    }

    private static void UploadTerrainVertexStreams(
        TerrainGeometry[] slices,
        VertexBuffer geometryBuffer,
        VertexBuffer lightingBuffer,
        (int Begin, int End) range
    )
    {
        var count = geometryBuffer.VerticesCount;
        var geometry = ArrayPool<TerrainGeometryVertex>.Shared.Rent(count);
        var lighting = ArrayPool<TerrainVertexLighting>.Shared.Rent(count);
        try
        {
            var offset = 0;
            for (var i = range.Begin; i < range.End; i++)
            {
                var vertices = slices[i % TerrainChunk.SlicesCount].Subsets[i / TerrainChunk.SlicesCount].Vertices;
                for (var j = 0; j < vertices.Count; j++)
                {
                    ref var vertex = ref vertices.Array[j];
                    geometry[offset] = new TerrainGeometryVertex(
                        new Vector3(vertex.X, vertex.Y, vertex.Z),
                        vertex.Tx,
                        vertex.Ty,
                        vertex.Color
                    );
                    lighting[offset++] = new TerrainVertexLighting(vertex.Lighting, vertex.emissiveMaterial);
                }
            }

            geometryBuffer.SetData(geometry, 0, count);
            lightingBuffer.SetData(lighting, 0, count);
        }
        finally
        {
            ArrayPool<TerrainGeometryVertex>.Shared.Return(geometry);
            ArrayPool<TerrainVertexLighting>.Shared.Return(lighting);
        }
    }

    private static void UploadLightingStream(
        TerrainGeometry[] slices,
        VertexBuffer buffer,
        (int Begin, int End) range
    )
    {
        var lighting = ArrayPool<TerrainVertexLighting>.Shared.Rent(buffer.VerticesCount);
        try
        {
            var offset = 0;
            for (var i = range.Begin; i < range.End; i++)
            {
                var vertices = slices[i % TerrainChunk.SlicesCount].Subsets[i / TerrainChunk.SlicesCount].Vertices;
                for (var j = 0; j < vertices.Count; j++)
                {
                    ref var vertex = ref vertices.Array[j];
                    lighting[offset++] = new TerrainVertexLighting(vertex.Lighting, vertex.emissiveMaterial);
                }
            }

            if (offset != buffer.VerticesCount)
            {
                throw new InvalidOperationException("Terrain lighting no longer matches the uploaded vertex layout.");
            }

            buffer.SetData(lighting, 0, offset);
        }
        finally { ArrayPool<TerrainVertexLighting>.Shared.Return(lighting); }
    }

    private void DrawTerrainChunkGeometrySubsets(
        Shader shader,
        TerrainChunk chunk,
        int subsetsMask,
        bool applyTexture = true
    )
    {
        var mesh = _presentation.ChunkPresentations.Get(chunk);
        foreach (var buffer in mesh.Buffers)
        {
            var firstIndex = 2147483647;
            var endIndex = 0;
            for (var i = 0; i < 8; i++)
            {
                if (i < 7 && (subsetsMask & (1 << i)) != 0)
                {
                    if (buffer.SubsetIndexBufferEnds[i] <= 0)
                    {
                        continue;
                    }

                    if (firstIndex == 2147483647)
                    {
                        firstIndex = buffer.SubsetIndexBufferStarts[i];
                    }

                    endIndex = buffer.SubsetIndexBufferEnds[i];
                }
                else
                {
                    if (endIndex > firstIndex)
                    {
                        if (applyTexture)
                        {
                            shader.GetParameter("u_texture", true).SetValue(buffer.Texture);
                        }

                        DrawRange(firstIndex, endIndex);
                    }

                    firstIndex = 2147483647;
                }
            }

            void DrawRange(int first, int end)
            {
                if (mesh.HiddenBlockModels is { Count: > 0 } hidden && buffer.RemovableBlocks is { } blocks)
                {
                    foreach (var block in blocks)
                    {
                        if (block.Start >= end) { break; }

                        if (block.End <= first ||
                            !hidden.Contains(block.CellIndex) ||
                            _subsystemTerrain.Catalog.Blocks[
                                Terrain.ExtractContents(chunk.GetCellValueForGeometry(block.CellIndex))
                            ] is TorchBlock)
                        {
                            continue;
                        }

                        DrawIndices(first, block.Start);
                        first = block.End;
                    }
                }

                DrawIndices(first, end);
            }

            void DrawIndices(int first, int end)
            {
                if (first >= end) { return; }

                Display.DrawIndexed(
                    PrimitiveType.TriangleList,
                    shader,
                    buffer.VertexBuffer,
                    buffer.IndexBuffer,
                    first,
                    end - first,
                    buffer.LightingBuffer
                );
                ChunkTrianglesDrawn += (end - first) / 3;
                ChunkDrawCalls++;
            }
        }
    }

    private static void ShiftIndices(int[] source, int[] destination, int shift, int count)
    {
        for (var i = 0; i < count; i++)
        {
            destination[i] = source[i] + shift;
        }
    }
}
