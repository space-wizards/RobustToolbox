using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using OpenToolkit.Graphics.OpenGL4;
using Robust.Client.GameObjects;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Profiling;
using Robust.Shared.Utility;

namespace Robust.Client.Graphics.Clyde
{
    // "HLR" stands for "high level rendering" here.
    // The left side of my monitor only has so much space, OK?
    // The idea is this shouldn't contain too much GL specific stuff.
    internal partial class Clyde
    {
        public ClydeDebugLayers DebugLayers { get; set; }

        // TODO allow this scale to be passed with PostShader as variable
        /// <summary>
        ///     Some shaders that enlarge the final sprite, like emission or highlight effects, need to use a slightly larger render target.
        /// </summary>
        public static float PostShadeScale = 1.25f;

        private List<Overlay> _overlays = new();

        public void Render()
        {
            CheckTransferringScreenshots();

            var allMinimized = true;
            foreach (var windowReg in _windows)
            {
                if (!windowReg.IsMinimized)
                {
                    allMinimized = false;
                    break;
                }
            }

            var size = ScreenSize;
            if (size.X == 0 || size.Y == 0 || allMinimized)
            {
                ClearFramebuffer(Color.Black);

                // Sleep to avoid turning the computer into a heater.
                Thread.Sleep(16);
                return;
            }

            // Completely flush renderer state back to 0.
            // This should make the renderer more robust
            // in case an exception got thrown during rendering of the previous frame.
            ClearRenderState();
            ResetDebugGroups();

            _debugStats.Reset();

            // Basic pre-render busywork.

            // Update shared UBOs.
            _updateUniformConstants(_mainWindow!.FramebufferSize);

            {
                CalcScreenMatrices(ScreenSize, out var proj, out var view);
                SetProjViewFull(proj, view);
            }

            // Short path to render only the splash.
            if (_drawingLoadingScreen)
            {
                using (DebugGroup("Loading screen"))
                {
                    DrawLoadingScreen(_renderHandle);
                    FlushRenderQueue();
                }

                SwapAllBuffers();
                return;
            }

            foreach (var weak in _viewports.Values)
            {
                if (weak.TryGetTarget(out var viewport) && viewport.AutomaticRender)
                    RenderViewport(viewport);
            }

            // Clear screen to correct color.
            ClearFramebuffer(ConvertClearFromSrgb(_userInterfaceManager.GetMainClearColor()));

            using (DebugGroup("UI"))
            using (_prof.Group("UI"))
            {
                _userInterfaceManager.Render(_renderHandle);
                FlushRenderQueue();
            }

            TakeScreenshot(ScreenshotType.Final);

            using (_prof.Group("Swap buffers"))
            {
                // And finally, swap those buffers!
                SwapAllBuffers();
            }

            using (_prof.Group("Stats"))
            {
                _prof.WriteValue("GL Draw Calls", ProfData.Int32(_debugStats.LastGLDrawCalls));
                _prof.WriteValue("Clyde Draw Calls", ProfData.Int32(_debugStats.LastClydeDrawCalls));
                _prof.WriteValue("Batches", ProfData.Int32(_debugStats.LastBatches));
                _prof.WriteValue("Max Batch Verts", ProfData.Int32(_debugStats.LargestBatchVertices));
                _prof.WriteValue("Max Batch Idxes", ProfData.Int32(_debugStats.LargestBatchIndices));
                _prof.WriteValue("Lights", ProfData.Int32(_debugStats.TotalLights));
                _prof.WriteValue("Shadow Lights", ProfData.Int32(_debugStats.ShadowLights));
                _prof.WriteValue("Occluders", ProfData.Int32(_debugStats.Occluders));
            }
        }

        public void RenderNow(IRenderTarget renderTarget, Action<IRenderHandle> callback)
        {
            ClearRenderState();

            using var _ = DebugGroup(nameof(RenderNow));

            _renderHandle.RenderInRenderTarget(
                renderTarget,
                () =>
                {
                    callback(_renderHandle);
                },
                null);
        }

        private void RenderSingleWorldOverlay(Overlay overlay, Viewport vp, OverlaySpace space, in Box2 worldBox, in Box2Rotated worldBounds,
            ShaderInstance? defaultShader = null)
        {
            // Check that entity manager has started.
            // This is required for us to be able to use MapSystem.
            DebugTools.Assert(_entityManager.Started, "Entity manager should be started/initialized before rendering world-space overlays");

            DebugTools.Assert(space != OverlaySpace.ScreenSpaceBelowWorld && space != OverlaySpace.ScreenSpace);

            var mapId = vp.Eye?.Position.MapId ?? MapId.Nullspace;
            var args = new OverlayDrawArgs(space, null, vp, _renderHandle, new UIBox2i((0, 0), vp.Size), _mapSystem.GetMapOrInvalid(mapId), mapId, worldBox, worldBounds);

            ResetOverlayDrawState(defaultShader);

            using var _ = DebugGroupDeferred(overlay.GetType().Name);

            try
            {
                if (!overlay.BeforeDraw(args))
                    return;

                if (overlay.RequestScreenTexture)
                {
                    FlushRenderQueue();
                    overlay.ScreenTexture = CopyScreenTexture(vp.RenderTarget);
                }

                if (overlay.OverwriteTargetFrameBuffer)
                {
                    using (DebugGroupImmediate("Clear"))
                        ClearFramebuffer(default);
                }

                overlay.Draw(args);
            }
            catch (Exception e)
            {
                _logManager.GetSawmill("clyde.overlay")
                    .Error($"Caught exception while drawing overlay {overlay.GetType()}. Exception: {e}");
            }
            finally
            {
                // cleanup state so shaders/transforms dont leak into future overlays
                // many overlays already do cleanup manually, but ideally they don't have to at all
                ResetOverlayDrawState(defaultShader);
            }
        }

        private void ResetOverlayDrawState(ShaderInstance? shader = null)
        {
            _renderHandle.SetModelTransform(Matrix3x2.Identity);
            _renderHandle.UseShader(shader);
        }

        private static void ResetOverlayDrawState(DrawingHandleBase handle)
        {
            handle.SetTransform(Matrix3x2.Identity);
            handle.UseShader(null);
        }

        private void RenderOverlays(Viewport vp, OverlaySpace space, in Box2 worldBox, in Box2Rotated worldBounds,
            ShaderInstance? defaultShader = null)
        {
            DebugTools.Assert(space != OverlaySpace.ScreenSpaceBelowWorld && space != OverlaySpace.ScreenSpace);
            using (DebugGroupDeferred("Overlays", space))
            {
                foreach (var overlay in GetOverlaysForSpace(space))
                {
                    RenderSingleWorldOverlay(overlay, vp, space, worldBox, worldBounds, defaultShader);
                }
            }

            FlushRenderQueue();
        }

        private void RenderOverlaysDirect(
            Viewport vp,
            IViewportControl vpControl,
            IRenderHandle handle,
            OverlaySpace space,
            in UIBox2i bounds)
        {
            using var _ = _prof.Group($"Overlays SS {space}");
            using var _d = DebugGroupDeferred("Overlays", space);

            var list = GetOverlaysForSpace(space);

            var worldBounds = CalcWorldBounds(vp);
            var worldAABB = worldBounds.CalcBoundingBox();
            var mapId = vp.Eye?.Position.MapId ?? MapId.Nullspace;
            var mapUid = EntityUid.Invalid;

            // Screen space overlays may be getting used before entity manager & entity systems have been initialized.
            // This might mean that _mapSystem is currently null.
            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            if (_entityManager.Started && _mapSystem != null)
                mapUid = _mapSystem.GetMapOrInvalid(mapId);

            DebugTools.Assert(_mapSystem != null || !_entityManager.Started);

            var args = new OverlayDrawArgs(space, vpControl, vp, handle, bounds, mapUid, mapId, worldAABB, worldBounds);

            foreach (var overlay in list)
            {
                ResetOverlayDrawState(handle.DrawingHandleScreen);

                using var _o = DebugGroupDeferred(overlay.GetType().Name);

                try
                {
                    if (!overlay.BeforeDraw(args))
                        continue;
                    
                    if (overlay.RequestScreenTexture)
                    {
                        FlushRenderQueue();
                        overlay.ScreenTexture = CopyScreenTexture(vp.RenderTarget);
                    }

                    if (overlay.OverwriteTargetFrameBuffer)
                    {
                        using (DebugGroupImmediate("Clear"))
                            ClearFramebuffer(default);
                    }

                    overlay.Draw(args);
                }
                catch (Exception e)
                {
                    _logManager.GetSawmill("clyde.overlay")
                        .Error($"Caught exception while drawing overlay {overlay.GetType()}. Exception: {e}");
                }
                finally
                {
                    // cleanup state so shaders/transforms dont leak into future overlays
                    // many overlays already do cleanup manually, but ideally they don't have to at all
                    // screen and world handles are backed by the same renderhandle, so we only need to do this for one
                    ResetOverlayDrawState(handle.DrawingHandleScreen);
                }
            }
        }

        private List<Overlay> GetOverlaysForSpace(OverlaySpace space)
        {
            _overlays.Clear();

            foreach (var overlay in _overlayManager.AllOverlays)
            {
                if ((overlay.Space & space) != 0)
                {
                    _overlays.Add(overlay);
                }
            }

            return _overlays;
        }

        private ClydeTexture? ScreenBufferTexture;
        private GLHandle screenBufferHandle;
        private Vector2 lastFrameSize;
        private readonly List<SpriteComponent.PostShaderEntry> _postShaderEventEntries = new();

        /// <summary>
        ///    Sends SCREEN_TEXTURE to all overlays in the given OverlaySpace that request it.
        /// </summary>
        private Texture? CopyScreenTexture(RenderTexture texture)
        {
            //This currently does NOT consider viewports and just grabs the current screen framebuffer. This will need to be improved upon in the future.

            if (ScreenBufferTexture == null)
                return null;

            using var _ = DebugGroupImmediate(nameof(CopyScreenTexture));

            if (lastFrameSize != texture.Size)
            {
                GL.BindTexture(TextureTarget.Texture2D, screenBufferHandle.Handle);

                GL.TexImage2D(TextureTarget.Texture2D, 0,
                    _hasGLSrgb ? PixelInternalFormat.Srgb8Alpha8 : PixelInternalFormat.Rgba8, texture.Size.X,
                    texture.Size.Y, 0,
                    PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
            }

            lastFrameSize = texture.Size;
            CopyRenderTextureToTexture(texture, ScreenBufferTexture);
            return ScreenBufferTexture;
        }

        private void DrawEntities(Viewport viewport, Box2Rotated worldBounds, Box2 worldAABB, IEye eye)
        {
            var mapId = eye.Position.MapId;
            if (mapId == MapId.Nullspace)
                return;

            RenderOverlays(viewport, OverlaySpace.WorldSpaceBelowEntities, worldAABB, worldBounds);
            var worldOverlays = GetOverlaysForSpace(OverlaySpace.WorldSpaceEntities);

            var spriteSystem = _entityManager.System<SpriteSystem>();
            int[] indexList;
            using (_prof.Group("Gather Sprites"))
            {
                GetSprites(mapId, viewport, eye, worldBounds, out indexList);
            }

            var overlayIndex = 0;

            bool flushed = false;
            using var _drawZone = _prof.Group("Draw");

            using (DebugGroupDeferred("Sprites"))
            {
                for (var i = 0; i < _drawingSpriteList.Count; i++)
                {
                    ref var entry = ref _drawingSpriteList[indexList[i]];
                    var postShaders = spriteSystem.GetPostShaders(entry.Sprite);

                    for (; overlayIndex < worldOverlays.Count; overlayIndex++)
                    {
                        var overlay = worldOverlays[overlayIndex];

                        if (overlay.ZIndex > entry.Sprite.DrawDepth)
                        {
                            flushed = false;
                            break;
                        }

                        if (!flushed)
                        {
                            FlushRenderQueue();
                            flushed = true;
                        }

                        RenderSingleWorldOverlay(overlay, viewport, OverlaySpace.WorldSpaceEntities, worldAABB, worldBounds);
                    }

                    spriteSystem.RenderSprite(
                        new(entry.Uid, entry.Sprite),
                        _renderHandle.DrawingHandleWorld,
                        eye.Rotation,
                        entry.WorldRot,
                        entry.WorldPos,
                        entry.Sprite.EnableDirectionOverride ? entry.Sprite.DirectionOverride : null,
                        postShaders);
                }
            }

            // draw remainder of overlays
            for (; overlayIndex < worldOverlays.Count; overlayIndex++)
            {
                if (!flushed)
                {
                    FlushRenderQueue();
                    flushed = true;
                }

                RenderSingleWorldOverlay(worldOverlays[overlayIndex], viewport, OverlaySpace.WorldSpaceEntities, worldAABB, worldBounds);
            }

            ArrayPool<int>.Shared.Return(indexList);

            _debugStats.Entities += _drawingSpriteList.Count;
            _drawingSpriteList.Clear();
            FlushRenderQueue();
        }

        private void RenderSpritePostShaders(
            Entity<SpriteComponent> sprite,
            IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders,
            Angle eyeRotation,
            Angle worldRotation,
            Vector2 worldPosition,
            Direction? overrideDirection,
            Box2 spriteScreenBounds,
            SpriteSystem spriteSystem)
        {
            if (_currentViewport is not { } viewport)
                throw new InvalidOperationException("Post-shader sprites must be rendered through their active viewport.");

            using var _ = DebugGroupDeferred("Post-shaders", sprite.Owner);

            RenderTexture? entityPostRenderTarget = null;
            RenderTexture? entityPostRenderTarget2 = null;
            var screenSize = viewport.Size;
            var roundedPos = default(Vector2i);

            if (PostShadersNeedScreenTexture(postShaders))
            {
                FlushRenderQueue();
                var tex = CopyScreenTexture(viewport.RenderTarget);
                if (tex == null)
                {
                    spriteSystem.RenderSprite(sprite, _renderHandle.DrawingHandleWorld, eyeRotation, worldRotation, worldPosition, overrideDirection);
                    return;
                }

                foreach (var postShader in postShaders)
                {
                    if (postShader.GetScreenTexture)
                        postShader.Shader.SetParameter("SCREEN_TEXTURE", tex);
                }
            }

            var entityPostRenderTargetSize = GetPostShaderTargetSize(spriteScreenBounds);
            entityPostRenderTarget = RentPostShaderRenderTarget(entityPostRenderTargetSize);

            if (entityPostRenderTarget == null)
            {
                spriteSystem.RenderSprite(sprite, _renderHandle.DrawingHandleWorld, eyeRotation, worldRotation, worldPosition, overrideDirection);
                return;
            }

            try
            {
                entityPostRenderTarget2 = postShaders.Count > 1
                    ? RentPostShaderRenderTarget(entityPostRenderTargetSize)
                    : null;

                _renderHandle.UseRenderTarget(entityPostRenderTarget);
                _renderHandle.Clear(default, 0, ClearBufferMask.ColorBufferBit | ClearBufferMask.StencilBufferBit);

                // Calculate viewport so that the entity thinks it's drawing to the same position,
                // which is necessary for light application,
                // but it's ACTUALLY drawing into the center of the render target.
                roundedPos = (Vector2i) spriteScreenBounds.Center;
                var flippedPos = new Vector2i(roundedPos.X, screenSize.Y - roundedPos.Y);
                flippedPos -= entityPostRenderTarget.Size / 2;
                _renderHandle.Viewport(Box2i.FromDimensions(-flippedPos, screenSize));

                _postShaderEventEntries.Clear();
                foreach (var postShader in postShaders)
                {
                    if (postShader.RaiseShaderEvent)
                        _postShaderEventEntries.Add(postShader);
                }

                try
                {
                    foreach (var postShader in _postShaderEventEntries)
                    {
                        var args = new BeforePostShaderRenderEvent(
                            postShader.Id,
                            postShader.Shader,
                            sprite.Comp,
                            viewport);
                        _entityManager.EventBus.RaiseLocalEvent(sprite.Owner, ref args, false);
                    }
                }
                finally
                {
                    _postShaderEventEntries.Clear();
                }

                spriteSystem.RenderSprite(sprite, _renderHandle.DrawingHandleWorld, eyeRotation, worldRotation, worldPosition, overrideDirection);

                var oldProj = _currentMatrixProj;
                var oldView = _currentMatrixView;

                DrawEntityPostShaders(
                    viewport.RenderTarget,
                    screenSize,
                    roundedPos,
                    entityPostRenderTargetSize,
                    entityPostRenderTarget,
                    entityPostRenderTarget2,
                    postShaders);

                _renderHandle.SetProjView(oldProj, oldView);
                _renderHandle.UseShader(null);
            }
            finally
            {
                if (entityPostRenderTarget2 != null)
                    ReturnPostShaderRenderTarget(entityPostRenderTarget2);

                ReturnPostShaderRenderTarget(entityPostRenderTarget);
            }
        }

        private static Vector2i GetPostShaderTargetSize(Box2 spriteScreenBox)
        {
            // get the size of the sprite on screen, scaled slightly to allow for shaders that increase the final sprite size.
            var screenSpriteSize = (Vector2i)(spriteScreenBox.Size * PostShadeScale).Rounded();

            // I'm not 100% sure why it works, but without it post-shader
            // can be lower or upper by 1px than original sprite depending on sprite rotation or scale
            // probably some rotation rounding error
            if (screenSpriteSize.X % 2 != 0)
                screenSpriteSize.X++;
            if (screenSpriteSize.Y % 2 != 0)
                screenSpriteSize.Y++;

            return screenSpriteSize;
        }

        private static bool PostShadersNeedScreenTexture(IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders)
        {
            foreach (var postShader in postShaders)
            {
                if (postShader.GetScreenTexture)
                    return true;
            }

            return false;
        }

        private void DrawEntityPostShaders(
            RenderTargetBase renderTarget,
            Vector2i screenSize,
            Vector2i roundedPos,
            Vector2i spriteRenderTargetSize,
            RenderTexture entityPostRenderTarget,
            RenderTexture? entityPostRenderTarget2,
            IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders)
        {
            var source = entityPostRenderTarget;
            var screenUvRect = GetEntityPostShaderScreenUvRect(screenSize, roundedPos, spriteRenderTargetSize);
            var oldScreenUvRect = _queuedScreenUvRect;

            DrawSetScreenUvRect(screenUvRect);
            try
            {
                for (var i = 0; i < postShaders.Count; i++)
                {
                    var finalPass = i == postShaders.Count - 1;
                    var shader = postShaders[i].Shader;

                    if (finalPass)
                    {
                        DrawRenderTarget(renderTarget.Handle);
                        _renderHandle.Viewport(Box2i.FromDimensions(Vector2i.Zero, screenSize));
                        // The sprite has already been drawn into a transparent RT, so its color is already multiplied
                        // by alpha. Use premultiplied blending for the final viewport composite to avoid applying
                        // translucent sprite alpha twice. Stuff like an interaction outline would make the entire sprite double transparent.
                        _renderHandle.UseShader(GetPremultipliedBlendShaderInstance(shader));
                        CalcScreenMatrices(screenSize, out var finalProj, out var finalView);
                        _renderHandle.SetProjView(finalProj, finalView);
                        _renderHandle.SetModelTransform(Matrix3x2.Identity);

                        var rounded = roundedPos - spriteRenderTargetSize / 2;
                        var finalBox = Box2i.FromDimensions(rounded, spriteRenderTargetSize);

                        _renderHandle.DrawTextureScreen(source.Texture,
                            finalBox.TopLeft, finalBox.TopRight, finalBox.BottomLeft, finalBox.BottomRight,
                            Color.White, GetEntityPostRenderTargetSubRegion(source, spriteRenderTargetSize));
                        continue;
                    }

                    DebugTools.AssertNotNull(entityPostRenderTarget2);
                    var destination = source == entityPostRenderTarget ? entityPostRenderTarget2! : entityPostRenderTarget;

                    _renderHandle.UseRenderTarget(destination);
                    _renderHandle.Clear(default, 0, ClearBufferMask.ColorBufferBit);
                    _renderHandle.Viewport(Box2i.FromDimensions(Vector2i.Zero, destination.Size));
                    // Intermediate post-shader passes are texture transforms. Write the
                    // shader output directly so stuff like alpha-cut passes do not get alpha-applied before the final viewport draw.
                    // The easiest way to know if this happens is your sprite getting darker / changing from the multiple passes when it shouldn't be.
                    _renderHandle.UseShader(GetNoBlendShaderInstance(shader));
                    CalcScreenMatrices(destination.Size, out var intermediateProj, out var intermediateView);
                    _renderHandle.SetProjView(intermediateProj, intermediateView);
                    _renderHandle.SetModelTransform(Matrix3x2.Identity);

                    var intermediateBox = GetEntityPostRenderTargetBox(destination, spriteRenderTargetSize);
                    _renderHandle.DrawTextureScreen(source.Texture,
                        intermediateBox.TopLeft, intermediateBox.TopRight, intermediateBox.BottomLeft, intermediateBox.BottomRight,
                        Color.White, GetEntityPostRenderTargetSubRegion(source, spriteRenderTargetSize));

                    source = destination;
                }
            }
            finally
            {
                DrawSetScreenUvRect(oldScreenUvRect);
            }
        }
        private static UIBox2? GetEntityPostRenderTargetSubRegion(RenderTexture renderTarget, Vector2i size)
        {
            if (renderTarget.Size == size)
                return null;

            var offset = (renderTarget.Size - size) / 2;
            return new UIBox2(offset.X, offset.Y, offset.X + size.X, offset.Y + size.Y);
        }

        private static Box2i GetEntityPostRenderTargetBox(RenderTexture renderTarget, Vector2i size)
        {
            var offset = (renderTarget.Size - size) / 2;
            return Box2i.FromDimensions(offset, size);
        }

        private static Vector4 GetEntityPostShaderScreenUvRect(Vector2i screenSize, Vector2i roundedPos, Vector2i size)
        {
            var topLeft = roundedPos - size / 2;
            var bottomRight = topLeft + size;

            // SCREEN_UV follows gl_FragCoord / screenSize, so the y origin is bottom-left.
            // SCREEN_UV_RECT is bottom-left/top-right because UV2.y is 0 at the quad bottom and 1 at the top.
            return new Vector4(
                topLeft.X / (float) screenSize.X,
                1f - bottomRight.Y / (float) screenSize.Y,
                bottomRight.X / (float) screenSize.X,
                1f - topLeft.Y / (float) screenSize.Y);
        }

        private void DrawLoadingScreen(IRenderHandle handle)
        {
            ClearFramebuffer(Color.Black);

            _loadingScreenManager.DrawLoadingScreen(handle, ScreenSize);
        }

        private void RenderInRenderTarget(
            RenderTargetBase rt,
            Action a,
            Color? clearColor = default,
            string debugGroup = "Render target",
            string? debugName = null)
        {
            // TODO: for the love of god all this state pushing/popping needs to be cleaned up.

            var oldTransform = _currentMatrixModel;
            var oldScissor = _currentScissorState;
            var oldMatrixProj = _currentMatrixProj;
            var oldMatrixView = _currentMatrixView;
            var oldBoundTarget = _currentBoundRenderTarget;
            var oldRenderTarget = _currentRenderTarget;
            var oldShader = _queuedShaderInstance;
            var oldCaps = _glCaps;

            // Need to get state before flushing render queue in case they modify the original state.
            var state = PushRenderStateFull();

            // Have to flush the render queue so that all commands finish rendering to the previous framebuffer.
            FlushRenderQueue();

            var loadedRt = RtToLoaded(rt);
            using (DebugGroup(debugGroup, debugName ?? loadedRt.Name))
            {
                BindRenderTargetFull(loadedRt);
                if (clearColor is not null)
                {
                    var mask = ClearBufferMask.ColorBufferBit | ClearBufferMask.StencilBufferBit;
                    if (loadedRt.DepthStencilHandle != default)
                        mask |= ClearBufferMask.DepthBufferBit;

                    ClearFramebuffer(ConvertClearFromSrgb(clearColor.Value), mask: mask);
                }

                SetViewportImmediate(Box2i.FromDimensions(Vector2i.Zero, rt.Size));
                _updateUniformConstants(rt.Size);
                CalcScreenMatrices(rt.Size, out var proj, out var view);
                SetProjViewFull(proj, view);

                // Smugleaf moment
                a();

                FlushRenderQueue();
            }

            FenceRenderTarget(rt);

            PopRenderStateFull(state);
            _updateUniformConstants(_currentRenderTarget.Size);

            DrawSetModelTransform(oldTransform);

            DebugTools.Assert(oldCaps.Equals(_glCaps));
            DebugTools.Assert(_currentMatrixModel.Equals(oldTransform));
            DebugTools.Assert(_currentScissorState.Equals(oldScissor));
            DebugTools.Assert(_currentMatrixProj.Equals(oldMatrixProj));
            DebugTools.Assert(oldMatrixView.Equals(_currentMatrixView));
            DebugTools.Assert(oldRenderTarget.Equals(_currentRenderTarget));
            DebugTools.Assert(oldBoundTarget.Equals(_currentBoundRenderTarget));
            DebugTools.Assert(oldShader.Equals(_queuedShaderInstance));
        }

        private void RenderViewport(Viewport viewport)
        {
            if (viewport.Eye == null || viewport.Eye.Position.MapId == MapId.Nullspace)
            {
                if (viewport.ClearWhenMissingEye)
                    RenderInRenderTarget(viewport.RenderTarget, () => { }, viewport.ClearColor, "Viewport", viewport.Name);

                return;
            }

            using var _ = _prof.Group("Viewport");

            RenderInRenderTarget(viewport.RenderTarget, () =>
            {
                var oldVp = _currentViewport;

                _currentViewport = viewport;
                var eye = viewport.Eye;

                // Actual code that isn't just pushing/popping renderer state so we can return safely.

                CalcWorldMatrices(viewport.RenderTarget.Size, viewport.RenderScale, eye, out var proj, out var view);
                SetProjViewFull(proj, view);

                // Calculate world-space AABB for camera, to cull off-screen things.
                var worldBounds = CalcWorldBounds(viewport);
                var worldAABB = worldBounds.CalcBoundingBox();

                if (eye.Position.MapId != MapId.Nullspace)
                {
                    using (DebugGroup("Lights"))
                    using (_prof.Group("Lights"))
                    {
                        DrawLightsAndFov(viewport, worldBounds, worldAABB, eye);
                    }

                    using (_prof.Group("Overlays WSBW"))
                    {
                        RenderOverlays(viewport, OverlaySpace.WorldSpaceBelowWorld, worldAABB, worldBounds);
                    }

                    using (DebugGroup("Grids"))
                    using (_prof.Group("Grids"))
                    {
                        _drawGrids(viewport, worldAABB, worldBounds, eye);
                    }

                    // We will also render worldspace overlays here so we can do them under / above entities as necessary
                    using (DebugGroup("Entities"))
                    using (_prof.Group("Entities"))
                    {
                        DrawEntities(viewport, worldBounds, worldAABB, eye);
                    }

                    using (_prof.Group("Overlays WSBFOV"))
                    {
                        RenderOverlays(viewport, OverlaySpace.WorldSpaceBelowFOV, worldAABB, worldBounds);
                    }

                    var fovApplied = false;
                    if (_lightManager.Enabled && _lightManager.DrawHardFov && eye.DrawLight && eye.DrawFov)
                    {
                        var mapUid = _mapSystem.GetMap(eye.Position.MapId);
                        if (_entityManager.GetComponent<MapComponent>(mapUid).LightingEnabled)
                        {
                            ApplyFovToBuffer(viewport, eye);
                            fovApplied = true;
                        }
                    }

                    // Sirius: render occluded-only world overlays (e.g. roof layer) clipped by the FOV stencil.
                    using (_prof.Group("Overlays WSAFOV"))
                    {
                        RenderOverlays(viewport, OverlaySpace.WorldSpaceAboveFOV, worldAABB, worldBounds,
                            fovApplied ? _occludedOnlyShader : _occludedNeverShader);
                    }
                }

                _lightingReady = false;

                if (DebugLayers == ClydeDebugLayers.Fov)
                {
                    using var _ = DebugGroupDeferred("Debug layer: Fov");

                    // I'm refactoring this code and I found this comment:
                    // NOTE
                    // Yes, it just says "NOTE". Thank you past me.
                    // Anyways I'm 99% sure this was about the fact that this debug layer is actually broken.
                    // Because the math is wrong.
                    // So there are distortions from incorrect projection.
                    _renderHandle.UseShader(_fovDebugShaderInstance);
                    _renderHandle.DrawingHandleScreen.SetTransform(Matrix3x2.Identity);
                    var pos = UIBox2.FromDimensions(viewport.Size / 2 - new Vector2(200, 200), new Vector2(400, 400));
                    _renderHandle.DrawingHandleScreen.DrawTextureRect(FovTexture, pos);
                }

                if (DebugLayers == ClydeDebugLayers.Light)
                {
                    using var _ = DebugGroupDeferred("Debug layer: Light");

                    _renderHandle.UseShader(null);
                    _renderHandle.DrawingHandleScreen.SetTransform(Matrix3x2.Identity);
                    _renderHandle.DrawingHandleScreen.DrawTextureRect(
                        viewport.WallBleedIntermediateRenderTarget2.Texture,
                        UIBox2.FromDimensions(Vector2.Zero, viewport.Size), new Color(1, 1, 1, 0.5f));
                }

                if (eye.Position.MapId != MapId.Nullspace)
                {
                    using (_prof.Group("Overlays WS"))
                    {
                        RenderOverlays(viewport, OverlaySpace.WorldSpace, worldAABB, worldBounds);
                    }
                }

                _currentViewport = oldVp;
            }, viewport.ClearColor, "Viewport", viewport.Name);
        }

        private static Box2 GetAABB(IEye eye, Viewport viewport)
        {
            return Box2.CenteredAround(eye.Position.Position + eye.Offset,
                viewport.Size / viewport.RenderScale / EyeManager.PixelsPerMeter * eye.Zoom);
        }

        private static Box2Rotated CalcWorldBounds(Viewport viewport)
        {
            var eye = viewport.Eye;
            if (eye == null)
                return default;

            var rotation = -eye.Rotation;
            var aabb = GetAABB(eye, viewport);

            return new Box2Rotated(aabb, rotation, aabb.Center);
        }
    }
}
