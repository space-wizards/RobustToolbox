using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using OpenToolkit.Graphics.OpenGL4;
using Robust.Shared.Graphics;

namespace Robust.Client.Graphics.Clyde
{
    // RenderHandle contains the public/internal API surface to control actual rendering operations in Clyde.

    internal partial class Clyde
    {
        private RenderHandle _renderHandle = default!;

        internal sealed class RenderHandle : IRenderHandle
        {
            private readonly Clyde _clyde;
            private readonly IEntityManager _entities;
            private readonly ClydeTexture _whiteClydeTexture;
            private readonly Box2 _whiteUv;

            public DrawingHandleScreen DrawingHandleScreen { get; }
            public DrawingHandleWorld DrawingHandleWorld { get; }

            public RenderHandle(Clyde clyde, IEntityManager entities)
            {
                _clyde = clyde;
                _entities = entities;

                var white = _clyde.GetStockTexture(ClydeStockTexture.White);
                _whiteClydeTexture = ExtractTexture(white, null, out var whiteBounds);
                _whiteUv = WorldTextureBoundsToUV(_whiteClydeTexture, whiteBounds);
                DrawingHandleScreen = new DrawingHandleScreenImpl(white, this);
                DrawingHandleWorld = new DrawingHandleWorldImpl(white, this);
            }

            public void SetModelTransform(in Matrix3x2 matrix)
            {
                _clyde.DrawSetModelTransform(matrix);
            }

            public Matrix3x2 GetModelTransform()
            {
                return _clyde.DrawGetModelTransform();
            }

            public void SetProjView(in Matrix3x2 proj, in Matrix3x2 view)
            {
                _clyde.DrawSetProjViewTransform(proj, view);
            }

            /// <summary>
            /// Draws a sprite to the screen. The coordinate system is left handed.
            /// Make sure to set <see cref="DrawSetModelTransform"/>
            /// to set the model matrix if needed.
            /// </summary>
            /// <param name="texture">Texture to draw.</param>
            /// <param name="bl">Bottom left vertex of the quad in object space.</param>
            /// <param name="br">Bottom right vertex of the quad in object space.</param>
            /// <param name="tl">Top left vertex of the quad in object space.</param>
            /// <param name="tr">Top right vertex of the quad in object space.</param>
            /// <param name="modulate">A color to multiply the texture by when shading.</param
            /// <param name="subRegion">The four corners of the texture sub region in px.</param>
            public void DrawTextureScreen(Texture texture, Vector2 bl, Vector2 br, Vector2 tl, Vector2 tr,
                in Color modulate, in UIBox2? subRegion)
            {
                if (subRegion == null && texture is AtlasTexture atlas)
                {
                    DrawTextureScreen(atlas, bl, br, tl, tr, in modulate);
                    return;
                }

                var clydeTexture = ExtractTexture(texture, in subRegion, out var csr);

                var (w, h) = clydeTexture.Size;
                var sr = new Box2(csr.Left / w, (h - csr.Bottom) / h, csr.Right / w, (h - csr.Top) / h);

                _clyde.DrawTexture(clydeTexture.TextureId, bl, br, tl, tr, in modulate, in sr);
            }

            public void DrawTextureScreen(AtlasTexture texture, Vector2 bl, Vector2 br, Vector2 tl, Vector2 tr,
                in Color modulate)
            {
                var texCoords = texture.NormalizedSubRegion;
                _clyde.DrawTexture(texture.ClydeTexture!.TextureId, bl, br, tl, tr, in modulate,
                    in texCoords);
            }

            /// <summary>
            /// Draws a sprite to the world. The coordinate system is right handed.
            /// Make sure to set <see cref="DrawSetModelTransform"/>
            /// to set the model matrix if needed.
            /// </summary>
            /// <param name="texture">Texture to draw.</param>
            /// <param name="bl">Bottom left vertex of the quad in object space.</param>
            /// <param name="br">Bottom right vertex of the quad in object space.</param>
            /// <param name="tl">Top left vertex of the quad in object space.</param>
            /// <param name="tr">Top right vertex of the quad in object space.</param>
            /// <param name="modulate">A color to multiply the texture by when shading.</param>
            /// <param name="subRegion">The four corners of the texture sub region in px.</param>
            public void DrawTextureWorld(Texture texture, Vector2 bl, Vector2 br, Vector2 tl, Vector2 tr,
                Color modulate, in UIBox2? subRegion)
            {
                if (subRegion == null && texture is AtlasTexture atlas)
                {
                    DrawTextureWorld(atlas, bl, br, tl, tr, modulate);
                    return;
                }

                var clydeTexture = ExtractTexture(texture, in subRegion, out var csr);

                var sr = WorldTextureBoundsToUV(clydeTexture, csr);

                _clyde.DrawTexture(clydeTexture.TextureId, bl, br, tl, tr, in modulate, in sr);
            }

            public void DrawTextureWorld(AtlasTexture texture, Vector2 bl, Vector2 br, Vector2 tl, Vector2 tr,
                Color modulate)
            {
                var texCoords = texture.NormalizedSubRegion;
                _clyde.DrawTexture(texture.ClydeTexture!.TextureId, bl, br, tl, tr, in modulate,
                    in texCoords);
            }

            public void DrawTextureWorldBatch(Texture texture, ReadOnlySpan<WorldTextureRect> rects, Color modulate)
            {
                if (texture is AtlasTexture atlas)
                {
                    DrawTextureWorldBatch(atlas, rects, modulate);
                    return;
                }

                var clydeTexture = ExtractTexture(texture, null, out var csr);
                var sr = WorldTextureBoundsToUV(clydeTexture, csr);
                _clyde.DrawTextureBatch(clydeTexture.TextureId, rects, modulate, in sr);
            }

            public void DrawTextureWorldBatch(AtlasTexture texture, ReadOnlySpan<WorldTextureRect> rects,
                Color modulate)
            {
                var texCoords = texture.NormalizedSubRegion;
                _clyde.DrawTextureBatch(texture.ClydeTexture!.TextureId, rects, modulate,
                    in texCoords);
            }

            public void DrawTextureWorldBatchUnmodulated(Texture texture, ReadOnlySpan<WorldTextureRect> rects)
            {
                if (texture is AtlasTexture atlas)
                {
                    DrawTextureWorldBatchUnmodulated(atlas, rects);
                    return;
                }

                var clydeTexture = ExtractTexture(texture, null, out var csr);
                var sr = WorldTextureBoundsToUV(clydeTexture, csr);
                _clyde.DrawTextureBatchUnmodulated(clydeTexture.TextureId, rects, in sr);
            }

            public void DrawTextureWorldBatchUnmodulated(AtlasTexture texture, ReadOnlySpan<WorldTextureRect> rects)
            {
                var texCoords = texture.NormalizedSubRegion;
                _clyde.DrawTextureBatchUnmodulated(texture.ClydeTexture!.TextureId, rects,
                    in texCoords);
            }

            public void DrawRectWorldBatch(ReadOnlySpan<WorldRect> rects, Color modulate)
            {
                _clyde.DrawRectBatch(_whiteClydeTexture.TextureId, rects, modulate, in _whiteUv);
            }

            public void DrawRectWorldBatchUnmodulated(ReadOnlySpan<WorldRect> rects)
            {
                _clyde.DrawRectBatchUnmodulated(_whiteClydeTexture.TextureId, rects, in _whiteUv);
            }

            internal static Box2 WorldTextureBoundsToUV(ClydeTexture texture, UIBox2 csr)
            {
                var (w, h) = texture.Size;
                return new Box2(csr.Left / w, (h - csr.Bottom) / h, csr.Right / w, (h - csr.Top) / h);
            }

            /// <summary>
            /// Converts a subRegion (px) into texture coords (0-1) of a given texture (cells of the textureAtlas).
            /// </summary>
            internal static ClydeTexture ExtractTexture(Texture texture, in UIBox2? subRegion, out UIBox2 sr)
            {
                if (texture is AtlasTexture atlas)
                {
                    if (subRegion.HasValue)
                    {
                        var offset = atlas.SubRegion.TopLeft;
                        sr = new UIBox2(
                            subRegion.Value.TopLeft + offset,
                            subRegion.Value.BottomRight + offset);
                    }
                    else
                    {
                        sr = atlas.SubRegion;
                    }

                    return atlas.ClydeTexture!;
                }

                sr = subRegion ?? new UIBox2(0, 0, texture.Width, texture.Height);
                return (ClydeTexture) texture;
            }

            public void RenderInRenderTarget(IRenderTarget target, Action a, Color? clearColor)
            {
                _clyde.RenderInRenderTarget((RenderTargetBase) target, a, clearColor);
            }

            public void SetScissor(UIBox2i? scissorBox)
            {
                _clyde.DrawSetScissor(scissorBox);
            }

            /// <summary>
            /// Draws an entity.
            /// </summary>
            /// <param name="entity">The entity to draw</param>
            /// <param name="position">The local pixel position where the entity should be drawn.</param>
            /// <param name="scale">Scales the drawn entity</param>
            /// <param name="worldRot">The world rotation to use when drawing the entity.
            /// This impacts the sprites RSI direction. Null will retrieve the entity's actual rotation.
            /// </param>
            /// <param name="eyeRot">The effective "eye" angle.
            /// This will cause the entity to be rotated, and may also affect the RSI directions.
            /// Draws the entity at some given angle.</param>
            /// <param name="overrideDirection">RSI direction override.</param>
            /// <param name="sprite">The entity's sprite component</param>
            /// <param name="xform">The entity's transform component.
            /// Only required if <see cref="overrideDirection"/> is null.</param>
            /// <param name="xformSystem">The transform system</param>
            public void DrawEntity(EntityUid entity,
                Vector2 position,
                Vector2 scale,
                Angle? worldRot,
                Angle eyeRot = default,
                Direction? overrideDirection = null,
                SpriteComponent? sprite = null,
                TransformComponent? xform = null,
                SharedTransformSystem? xformSystem = null,
                IReadOnlyList<SpriteComponent.PostShaderEntry>? postShaders = null)
            {
                if (_entities.Deleted(entity))
                {
                    throw new ArgumentException("Tried to draw an entity has been deleted.", nameof(entity));
                }

                sprite ??= _entities.GetComponent<SpriteComponent>(entity);

                if (worldRot == null)
                {
                    xformSystem ??= _entities.System<SharedTransformSystem>();
                    var query = _entities.GetEntityQuery<TransformComponent>();
                    xform ??= query.GetComponent(entity);
                    worldRot = xformSystem.GetWorldRotation(xform, query);
                }

                if (postShaders is { Count: > 0 })
                {
                    DrawEntityPostShaders(entity, position, scale, worldRot.Value, eyeRot, overrideDirection, sprite, postShaders);
                    return;
                }

                DrawEntityRaw(entity, position, scale, worldRot.Value, eyeRot, overrideDirection, sprite);
            }

            private void DrawEntityRaw(
                EntityUid entity,
                Vector2 position,
                Vector2 scale,
                Angle worldRot,
                Angle eyeRot,
                Direction? overrideDirection,
                SpriteComponent sprite,
                bool applyModelTranslation = true)
            {
                var oldProj = _clyde._currentMatrixProj;
                var oldView = _clyde._currentMatrixView;
                var oldModel = _clyde._currentMatrixModel;

                var newModel = oldModel;
                if (applyModelTranslation)
                    position += new Vector2(oldModel.M31, oldModel.M32);
                newModel.M31 = 0;
                newModel.M32 = 0;
                SetModelTransform(newModel);

                // Switch rendering to pseudo-world space.
                {
                    _clyde.CalcWorldProjMatrix(_clyde._currentRenderTarget.Size, out var proj);

                    var ofsX = position.X - _clyde._currentRenderTarget.Size.X / 2f;
                    var ofsY = position.Y - _clyde._currentRenderTarget.Size.Y / 2f;
                    ofsX /= EyeManager.PixelsPerMeter;
                    ofsY /= -EyeManager.PixelsPerMeter;

                    // Maaaaybe this is meant to have a minus sign.
                    var rot = -(float) eyeRot.Theta;

                    var view = Matrix3Helpers.CreateTransform(ofsX, ofsY, rot, scale.X, scale.Y);
                    SetProjView(proj, view);
                }

                // Draw the entity.
                sprite.Render(
                    DrawingHandleWorld,
                    eyeRot,
                    worldRot,
                    overrideDirection);

                // Reset to screen space
                SetProjView(oldProj, oldView);
                SetModelTransform(oldModel);
            }

            private void DrawEntityPostShaders(
                EntityUid entity,
                Vector2 position,
                Vector2 scale,
                Angle worldRot,
                Angle eyeRot,
                Direction? overrideDirection,
                SpriteComponent sprite,
                IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders)
            {
                var oldModel = _clyde._currentMatrixModel;
                var finalPosition = position + new Vector2(oldModel.M31, oldModel.M32);
                var screenScale = scale * new Vector2(EyeManager.PixelsPerMeter, -EyeManager.PixelsPerMeter);

                if (screenScale.X == 0 || screenScale.Y == 0 ||
                    !_clyde._currentRenderTarget.Instance.TryGetTarget(out var finalTarget))
                {
                    DrawEntityRaw(entity, position, scale, worldRot, eyeRot, overrideDirection, sprite);
                    return;
                }

                var spriteSystem = _entities.System<SpriteSystem>();
                var finalRotation = sprite.NoRotation
                    ? sprite.Rotation
                    : sprite.Rotation + worldRot + eyeRot;
                var screenCenter = finalPosition / screenScale;
                if (sprite.Offset != Vector2.Zero)
                {
                    var spriteOffset = sprite.NoRotation
                        ? (-eyeRot).RotateVec(sprite.Offset)
                        : worldRot.RotateVec(sprite.Offset);
                    screenCenter += eyeRot.RotateVec(spriteOffset);
                }

                var spriteScreenBounds = Clyde.TransformCenteredBox(
                    spriteSystem.GetLocalBounds((entity, sprite)),
                    (float) finalRotation.Theta,
                    screenCenter,
                    screenScale);
                var entityPostRenderTargetSize = Clyde.GetPostShaderTargetSize(spriteScreenBounds);
                var entityPostRenderTarget = _clyde.RentPostShaderRenderTarget(entityPostRenderTargetSize);

                if (entityPostRenderTarget == null)
                {
                    DrawEntityRaw(entity, position, scale, worldRot, eyeRot, overrideDirection, sprite);
                    return;
                }

                RenderTexture? entityPostRenderTarget2 = null;
                try
                {
                    entityPostRenderTarget2 = postShaders.Count > 1
                        ? _clyde.RentPostShaderRenderTarget(entityPostRenderTargetSize)
                        : null;

                    if (PostShadersNeedScreenTexture(postShaders))
                    {
                        if (finalTarget is not RenderTexture screenTarget)
                        {
                            DrawEntityRaw(entity, position, scale, worldRot, eyeRot, overrideDirection, sprite);
                            return;
                        }

                        _clyde.FlushRenderQueue();
                        var screenTexture = _clyde.CopyScreenTexture(screenTarget);
                        if (screenTexture == null)
                        {
                            DrawEntityRaw(entity, position, scale, worldRot, eyeRot, overrideDirection, sprite);
                            return;
                        }

                        foreach (var postShader in postShaders)
                        {
                            if (postShader.GetScreenTexture)
                                postShader.Shader.SetParameter("SCREEN_TEXTURE", screenTexture);
                        }
                    }

                    UseRenderTarget(entityPostRenderTarget);
                    Clear(default, 0, ClearBufferMask.ColorBufferBit | ClearBufferMask.StencilBufferBit);
                    Viewport(Box2i.FromDimensions(Vector2i.Zero, entityPostRenderTarget.Size));

                    var sourcePosition = finalPosition + entityPostRenderTarget.Size / 2f - spriteScreenBounds.Center;
                    DrawEntityRaw(entity, sourcePosition, scale, worldRot, eyeRot, overrideDirection, sprite, false);

                    var oldProj = _clyde._currentMatrixProj;
                    var oldView = _clyde._currentMatrixView;
                    _clyde.DrawEntityPostShaders(
                        finalTarget,
                        finalTarget.Size,
                        (Vector2i) spriteScreenBounds.Center,
                        entityPostRenderTargetSize,
                        entityPostRenderTarget,
                        entityPostRenderTarget2,
                        postShaders);

                    SetProjView(oldProj, oldView);
                    UseShader(null);
                    SetModelTransform(oldModel);
                }
                finally
                {
                    if (entityPostRenderTarget2 != null)
                        _clyde.ReturnPostShaderRenderTarget(entityPostRenderTarget2);

                    _clyde.ReturnPostShaderRenderTarget(entityPostRenderTarget);
                }
            }

            public void RenderSpritePostShaders(
                Entity<SpriteComponent> sprite,
                IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders,
                Angle eyeRotation,
                Angle worldRotation,
                Vector2 worldPosition,
                Direction? overrideDirection)
            {
                if (_clyde._currentViewport is not { } viewport)
                    throw new InvalidOperationException("Post-shader sprites must be rendered with a viewport.");

                var spriteSystem = _entities.System<SpriteSystem>();
                var screenBounds = viewport.GetWorldToLocalMatrix().TransformBox(
                    spriteSystem.CalculateBounds(sprite, worldPosition, worldRotation, eyeRotation));

                _clyde.RenderSpritePostShaders(
                    sprite,
                    postShaders,
                    eyeRotation,
                    worldRotation,
                    worldPosition,
                    overrideDirection,
                    screenBounds,
                    spriteSystem);
            }

            public void DrawLine(Vector2 a, Vector2 b, Color color)
            {
                _clyde.DrawLine(a, b, color);
            }

            public void UseShader(ShaderInstance? shader)
            {
                if (shader != null && shader.Disposed)
                {
                    throw new ArgumentException("Unable to use disposed shader instance.", nameof(shader));
                }

                var clydeShader = (ClydeShaderInstance?) shader;

                _clyde.DrawUseShader(clydeShader ?? _clyde._defaultShader);
            }

            public ShaderInstance? GetShader()
            {
                return _clyde._queuedShaderInstance == _clyde._defaultShader
                    ? null
                    : _clyde._queuedShaderInstance;
            }

            public void Viewport(Box2i viewport)
            {
                _clyde.DrawViewport(viewport);
            }

            public void UseRenderTarget(IRenderTarget? renderTarget)
            {
                var target = (RenderTexture?) renderTarget;

                _clyde.DrawRenderTarget(target?.Handle ?? default);
            }

            public void Clear(Color color, int stencil = 0, ClearBufferMask mask = ClearBufferMask.ColorBufferBit)
            {
                _clyde.DrawClear(color, stencil, mask);
            }

            public void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                ReadOnlySpan<DrawVertexUV2DColor> vertices)
            {
                if (!(texture is ClydeTexture clydeTexture))
                {
                    throw new ArgumentException("Texture must be a basic texture.");
                }

                var castSpan = MemoryMarshal.Cast<DrawVertexUV2DColor, Vertex2D>(vertices);

                _clyde.DrawPrimitives(primitiveTopology, clydeTexture.TextureId, castSpan);
            }

            public void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                ReadOnlySpan<ushort> indices,
                ReadOnlySpan<DrawVertexUV2DColor> vertices)
            {
                if (!(texture is ClydeTexture clydeTexture))
                {
                    throw new ArgumentException("Texture must be a basic texture.");
                }

                var castSpan = MemoryMarshal.Cast<DrawVertexUV2DColor, Vertex2D>(vertices);

                _clyde.DrawPrimitives(primitiveTopology, clydeTexture.TextureId, indices, castSpan);
            }

            public void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                PrimitiveBuffer buffer, int startIndex, int indexCount)
            {
                if (texture is not ClydeTexture clydeTexture)
                    throw new ArgumentException("Texture must be a basic texture.", nameof(texture));

                if (buffer is not ClydePrimitiveBuffer geometry || geometry.Owner != _clyde)
                    throw new ArgumentException("Buffer belongs to a different renderer.", nameof(buffer));

                buffer.ValidateRange(startIndex, indexCount);
                if (indexCount == 0)
                    return;

                _clyde.BreakBatch();
                _clyde.QueuePrimitives(primitiveTopology, clydeTexture.TextureId, geometry.Vao, true, startIndex, indexCount);
            }

            // ---- (end) ----

            private sealed class DrawingHandleScreenImpl : DrawingHandleScreen
            {
                private readonly RenderHandle _renderHandle;

                public DrawingHandleScreenImpl(Texture white, RenderHandle renderHandle) : base(white)
                {
                    _renderHandle = renderHandle;
                }

                public override void SetTransform(in Matrix3x2 matrix)
                {
                    _renderHandle.SetModelTransform(matrix);
                }

                public override Matrix3x2 GetTransform()
                {
                    return _renderHandle.GetModelTransform();
                }

                public override void UseShader(ShaderInstance? shader)
                {
                    _renderHandle.UseShader(shader);
                }

                public override ShaderInstance? GetShader()
                {
                    return _renderHandle.GetShader();
                }

                public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                    PrimitiveBuffer buffer, int startIndex, int indexCount)
                {
                    _renderHandle.DrawPrimitives(primitiveTopology, texture, buffer, startIndex, indexCount);
                }

                public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                    ReadOnlySpan<DrawVertexUV2DColor> vertices)
                {
                    _renderHandle.DrawPrimitives(primitiveTopology, texture, vertices);
                }

                public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                    ReadOnlySpan<ushort> indices, ReadOnlySpan<DrawVertexUV2DColor> vertices)
                {
                    _renderHandle.DrawPrimitives(primitiveTopology, texture, indices, vertices);
                }

                public override void DrawLine(Vector2 from, Vector2 to, Color color)
                {
                    _renderHandle.DrawLine(@from, to, color * Modulate);
                }

                public override void RenderInRenderTarget(IRenderTarget target, Action a, Color? clearColor)
                {
                    _renderHandle.RenderInRenderTarget(target, a, clearColor);
                }

                public override void DrawRect(UIBox2 rect, Color color, bool filled = true)
                {
                    if (filled)
                    {
                        DrawTextureRect(White, rect, color);
                    }
                    else
                    {
                        DrawLine(rect.TopLeft, rect.TopRight, color);
                        DrawLine(rect.TopRight, rect.BottomRight, color);
                        DrawLine(rect.BottomRight, rect.BottomLeft, color);
                        DrawLine(rect.BottomLeft, rect.TopLeft, color);
                    }
                }

                public override void DrawTextureRectRegion(Texture texture, UIBox2 rect, UIBox2? subRegion = null,
                    Color? modulate = null)
                {
                    var color = (modulate ?? Color.White) * Modulate;
                    _renderHandle.DrawTextureScreen(texture, rect.BottomLeft, rect.BottomRight,
                        rect.TopLeft, rect.TopRight, color, subRegion);
                }

                public override void DrawTexture(Texture texture, Vector2 position, Color? modulate = null)
                {
                    CheckDisposed();

                    var color = (modulate ?? Color.White) * Modulate;
                    var rect = UIBox2.FromDimensions(position, texture.Size);
                    _renderHandle.DrawTextureScreen(texture, rect.BottomLeft, rect.BottomRight,
                        rect.TopLeft, rect.TopRight, color, null);
                }

                /// <summary>
                /// Draws an entity.
                /// </summary>
                /// <param name="entity">The entity to draw</param>
                /// <param name="position">The local pixel position where the entity should be drawn.</param>
                /// <param name="scale">Scales the drawn entity</param>
                /// <param name="worldRot">The world rotation to use when drawing the entity.
                /// This impacts the sprites RSI direction. Null will retrieve the entity's actual rotation.
                /// </param>
                /// <param name="eyeRot">The effective "eye" angle.
                /// This will cause the entity to be rotated, and may also affect the RSI directions.
                /// Draws the entity at some given angle.</param>
                /// <param name="overrideDirection">RSI direction override.</param>
                /// <param name="sprite">The entity's sprite component</param>
                /// <param name="xform">The entity's transform component.
                /// Only required if <see cref="overrideDirection"/> is null.</param>
                /// <param name="xformSystem">The transform system</param>
                /// <param name="postShaders">The post-shader passes to apply to this draw.</param>
                public override void DrawEntity(EntityUid entity,
                    Vector2 position,
                    Vector2 scale,
                    Angle? worldRot,
                    Angle eyeRot = default,
                    Direction? overrideDirection = null,
                    SpriteComponent? sprite = null,
                    TransformComponent? xform = null,
                    SharedTransformSystem? xformSystem = null,
                    IReadOnlyList<SpriteComponent.PostShaderEntry>? postShaders = null)
                {
                    _renderHandle.DrawEntity(entity, position, scale, worldRot, eyeRot, overrideDirection, sprite, xform, xformSystem, postShaders);
                }
            }

            private sealed class DrawingHandleWorldImpl : DrawingHandleWorld
            {
                private readonly RenderHandle _renderHandle;

                public DrawingHandleWorldImpl(Texture white, RenderHandle renderHandle) : base(white)
                {
                    _renderHandle = renderHandle;
                }

                public override void SetTransform(in Matrix3x2 matrix)
                {
                    _renderHandle.SetModelTransform(matrix);
                }

                public override Matrix3x2 GetTransform()
                {
                    return _renderHandle.GetModelTransform();
                }

                public override void UseShader(ShaderInstance? shader)
                {
                    _renderHandle.UseShader(shader);
                }

                public override ShaderInstance? GetShader()
                {
                    return _renderHandle.GetShader();
                }

                public override void DrawCircle(Vector2 position, float radius, Color color, bool filled = true)
                {
                    int divisions = Math.Max(16,(int)(radius * 16));
                    float arcLength = MathF.PI * 2 / divisions;

                    var colorReal = color * Modulate;

                    if (filled)
                    {
                        // Unfilled (using _renderHandle.DrawLine) does the linear conversion internally.
                        // Filled meanwhile uses DrawPrimitives, so has to do it here.
                        colorReal = Color.FromSrgb(color);
                    }

                    Span<DrawVertexUV2DColor> filledTriangle = stackalloc DrawVertexUV2DColor[3];

                    // Draws a "circle", but its just a polygon with a bunch of sides
                    // this is the GL_LINES version, not GL_LINE_STRIP
                    for (int i = 0; i < divisions; i++)
                    {
                        var startPos = new Vector2(MathF.Cos(arcLength * i) * radius, MathF.Sin(arcLength * i) * radius);
                        var endPos = new Vector2(MathF.Cos(arcLength * (i+1)) * radius, MathF.Sin(arcLength * (i + 1)) * radius);

                        if(!filled)
                            _renderHandle.DrawLine(startPos + position, endPos + position, colorReal);
                        else
                        {
                            filledTriangle[0] = new DrawVertexUV2DColor(startPos + position, colorReal);
                            filledTriangle[1] = new DrawVertexUV2DColor(endPos + position, colorReal);
                            filledTriangle[2] = new DrawVertexUV2DColor(position, colorReal);

                            _renderHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, White, filledTriangle);
                        }
                    }
                }

                public override void DrawLine(Vector2 from, Vector2 to, Color color)
                {
                    _renderHandle.DrawLine(@from, to, color * Modulate);
                }

                public override void RenderInRenderTarget(IRenderTarget target, Action a, Color? clearColor)
                {
                    _renderHandle.RenderInRenderTarget(target, a, clearColor);
                }

                public override void DrawRect(Box2 rect, Color color, bool filled = true)
                {
                    if (filled)
                    {
                        DrawTextureRect(White, rect, color);
                    }
                    else
                    {
                        DrawLine(rect.TopLeft, rect.TopRight, color);
                        DrawLine(rect.TopRight, rect.BottomRight, color);
                        DrawLine(rect.BottomRight, rect.BottomLeft, color);
                        DrawLine(rect.BottomLeft, rect.TopLeft, color);
                    }
                }

                public override void DrawRects(ReadOnlySpan<WorldRect> rects)
                {
                    _renderHandle.DrawRectWorldBatch(rects, Modulate);
                }

                public override void DrawRectsUnmodulated(ReadOnlySpan<WorldRect> rects)
                {
                    _renderHandle.DrawRectWorldBatchUnmodulated(rects);
                }

                public override void DrawRect(in Box2Rotated rect, Color color, bool filled = true)
                {
                    if (filled)
                    {
                        DrawTextureRect(White, rect, color);
                    }
                    else
                    {
                        rect.GetCorners(out var bottomLeft, out var bottomRight, out var topRight, out var topLeft);

                        DrawLine(topLeft, topRight, color);
                        DrawLine(topRight, bottomRight, color);
                        DrawLine(bottomRight, bottomLeft, color);
                        DrawLine(bottomLeft, topLeft, color);
                    }
                }

                /// <summary>
                /// Draws a sprite to the world. The coordinate system is right handed.
                /// Make sure to set <see cref="DrawSetModelTransform"/>
                /// to set the model matrix if needed.
                /// </summary>
                /// <param name="texture">Texture to draw.</param>
                /// <param name="quad">The four vertices of the quad in object space (or world if the transform is identity.).</param>
                /// <param name="modulate">A color to multiply the texture by when shading.</param>
                /// <param name="subRegion">The four corners of the texture sub region in px.</param>
                public override void DrawTextureRectRegion(Texture texture, Box2 quad,
                    Color? modulate = null, UIBox2? subRegion = null)
                {
                    var color = (modulate ?? Color.White) * Modulate;

                    _renderHandle.DrawTextureWorld(texture, quad.BottomLeft, quad.BottomRight,
                        quad.TopLeft, quad.TopRight, color, in subRegion);
                }

                public override void DrawTextureRect(AtlasTexture texture, Box2 quad, Color? modulate = null)
                {
                    CheckDisposed();

                    var color = (modulate ?? Color.White) * Modulate;
                    _renderHandle.DrawTextureWorld(texture, quad.BottomLeft, quad.BottomRight,
                        quad.TopLeft, quad.TopRight, color);
                }

                /// <summary>
                /// Draws a sprite to the world. The coordinate system is right handed.
                /// Make sure to set <see cref="DrawSetModelTransform"/>
                /// to set the model matrix if needed.
                /// </summary>
                /// <param name="texture">Texture to draw.</param>
                /// <param name="quad">The four vertices of the quad in object space (or world if the transform is identity.).</param>
                /// <param name="modulate">A color to multiply the texture by when shading.</param>
                /// <param name="subRegion">The four corners of the texture sub region in px.</param>
                public override void DrawTextureRectRegion(Texture texture, in Box2Rotated quad,
                    Color? modulate = null, UIBox2? subRegion = null)
                {
                    var color = (modulate ?? Color.White) * Modulate;
                    quad.GetCorners(out var bottomLeft, out var bottomRight, out var topRight, out var topLeft);

                    _renderHandle.DrawTextureWorld(texture, bottomLeft, bottomRight, topLeft, topRight, color, in subRegion);
                }

                /// <inheritdoc />
                public override void DrawTextureRects(Texture texture, ReadOnlySpan<WorldTextureRect> rects)
                {
                    _renderHandle.DrawTextureWorldBatch(texture, rects, Modulate);
                }

                /// <inheritdoc />
                public override void DrawTextureRectsUnmodulated(Texture texture, ReadOnlySpan<WorldTextureRect> rects)
                {
                    _renderHandle.DrawTextureWorldBatchUnmodulated(texture, rects);
                }

                public override void RenderSpritePostShaders(
                    Entity<SpriteComponent> sprite,
                    IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders,
                    Angle eyeRotation,
                    Angle worldRotation,
                    Vector2 worldPosition,
                    Direction? overrideDirection)
                {
                    _renderHandle.RenderSpritePostShaders(
                        sprite,
                        postShaders,
                        eyeRotation,
                        worldRotation,
                        worldPosition,
                        overrideDirection);
                }

                public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                    PrimitiveBuffer buffer, int startIndex, int indexCount)
                {
                    _renderHandle.DrawPrimitives(primitiveTopology, texture, buffer, startIndex, indexCount);
                }

                public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                    ReadOnlySpan<DrawVertexUV2DColor> vertices)
                {
                    _renderHandle.DrawPrimitives(primitiveTopology, texture, vertices);
                }

                public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture,
                    ReadOnlySpan<ushort> indices, ReadOnlySpan<DrawVertexUV2DColor> vertices)
                {
                    _renderHandle.DrawPrimitives(primitiveTopology, texture, indices, vertices);
                }
            }
        }
    }
}
