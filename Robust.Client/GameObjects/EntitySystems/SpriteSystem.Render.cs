using System.Collections.Generic;
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.Graphics.Clyde;
using Robust.Client.Utility;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Maths;
using Robust.Shared.Utility;
using static Robust.Client.GameObjects.SpriteComponent;

namespace Robust.Client.GameObjects;

// This partial class contains code related to actually rendering sprites.
public sealed partial class SpriteSystem
{
    public void RenderSprite(
        Entity<SpriteComponent> sprite,
        DrawingHandleWorld drawingHandle,
        Angle eyeRotation,
        Angle worldRotation,
        Vector2 worldPosition,
        IReadOnlyList<SpriteComponent.PostShaderEntry>? postShaders = null)
    {
        RenderSprite(sprite,
            drawingHandle,
            eyeRotation,
            worldRotation,
            worldPosition,
            sprite.Comp.EnableDirectionOverride ? sprite.Comp.DirectionOverride : null,
            postShaders);
    }

    public void RenderSprite(
        Entity<SpriteComponent> sprite,
        DrawingHandleWorld drawingHandle,
        Angle eyeRotation,
        Angle worldRotation,
        Vector2 worldPosition,
        Direction? overrideDirection,
        IReadOnlyList<PostShaderEntry>? postShaders = null)
    {
        if (postShaders is { Count: > 0 })
        {
            drawingHandle.RenderSpritePostShaders(
                sprite,
                postShaders,
                eyeRotation,
                worldRotation,
                worldPosition,
                overrideDirection);
            return;
        }

        // TODO SPRITE RENDERING
        // Add fast path for simple sprites.
        // I.e., when a sprite is modified, check if it is "simple". If it is. cache texture information in a struct
        // and use a fast path here.
        // E.g., simple 1-directional, 1-layer sprites can basically become a direct texture draw call. (most in game items).
        // Similarly, 1-directional multi-layer sprites can become a sequence of direct draw calls (most in game walls).

        if (!sprite.Comp.IsInert)
            _queuedFrameUpdate.Add(sprite);

        var angle = worldRotation + eyeRotation; // angle on-screen. Used to decide the direction of 4/8 directional RSIs
        angle = angle.Reduced().FlipPositive();  // Reduce the angles to fix math shenanigans

        var cardinal = Angle.Zero;

        // If we have a 1-directional sprite then snap it to try and always face it south if applicable.
        if (sprite.Comp is {NoRotation: false, SnapCardinals: true})
            cardinal = angle.RoundToCardinalAngle();

        // worldRotation + eyeRotation should be the angle of the entity on-screen. If no-rot is enabled this is just set to zero.
        // However, at some point later the eye-matrix is applied separately, so we subtract -eye rotation for now:
        var entityMatrix = Matrix3Helpers.CreateTransform(worldPosition, sprite.Comp.NoRotation ? -eyeRotation : worldRotation - cardinal);
        var spriteMatrix = Matrix3x2.Multiply(sprite.Comp.LocalMatrix, entityMatrix);

        // Fast path for when all sprites use the same transform matrix
        if (!sprite.Comp.GranularLayersRendering)
        {
            var renderingStrategies = new LayerRenderingStrategyMatrices(spriteMatrix);
            RenderLayersWithOverride(sprite, drawingHandle, in renderingStrategies, angle, overrideDirection);
        }
        else
        {
            //Default rendering (NoRotation = false)
            entityMatrix = Matrix3Helpers.CreateTransform(worldPosition, worldRotation);
            var transformDefault = Matrix3x2.Multiply(sprite.Comp.LocalMatrix, entityMatrix);

            //Snap to cardinals
            entityMatrix = Matrix3Helpers.CreateTransform(worldPosition, worldRotation - angle.RoundToCardinalAngle());
            var transformSnap = Matrix3x2.Multiply(sprite.Comp.LocalMatrix, entityMatrix);

            //No rotation
            entityMatrix = Matrix3Helpers.CreateTransform(worldPosition, -eyeRotation);
            var transformNoRot = Matrix3x2.Multiply(sprite.Comp.LocalMatrix, entityMatrix);

            var renderingStrategies = new LayerRenderingStrategyMatrices(spriteMatrix, transformDefault, transformSnap, transformNoRot);
            RenderLayersWithOverride(sprite, drawingHandle, in renderingStrategies, angle, overrideDirection);
        }
    }

    /// <summary>
    /// Pre-step before rendering a sprite's layers, ensuring the order is overriden if <see cref="SpriteComponent.LayersOrderOverride"/> is set.
    /// </summary>
    /// <remarks>This should never run with duplicate layers, or layers being skipped over (fine if out of order though!).</remarks>
    private void RenderLayersWithOverride(Entity<SpriteComponent> sprite, DrawingHandleWorld drawingHandle, ref readonly LayerRenderingStrategyMatrices matrices, Angle angle, Direction? overrideDirection)
    {

#if DEBUG
        HashSet<int> seenLayers = new HashSet<int>();
#endif

        if (sprite.Comp.LayersOrderOverride != null &&
            sprite.Comp.LayersOrderOverride.TryGetValue(Layer.GetDirection(sprite.Comp.LayersOrderOverrideDirectionType, angle), out var layerDirection))
        {
            var highestIndex = 0;
            foreach (var index in layerDirection)
            {
                if (index >= sprite.Comp.Layers.Count || index < 0)
                {
                    Log.Error($"Tried to override the layer render order with an index '{index}' outside the bounds of the layer list for {ToPrettyString(sprite)}");
                    continue;
                }

                if (highestIndex <= index)
                    highestIndex = index + 1;

                var layer = sprite.Comp.Layers[index];

                // Overrides indexes may in certain instances be child layers.
                // This tends to be the case when a layer has a CopyToShaderParameters layer that needs to run before it.
                // Layers should never be rendered twice, so to account for parentage we simply move up the tree and render from there.
                while (layer.ParentLayer != null)
                {
                    layer = sprite.Comp.Layers[layer.ParentLayer.Value];
                }

                RenderLayerWithChildren(sprite, layer, drawingHandle, in matrices, angle, overrideDirection);
            }

            if (highestIndex == sprite.Comp.Layers.Count)
                return;

            // Render any remaining layers beyond the override
            // We do this because some added-on-top layers may not have a corresponding LayerMap for the entity!
            // This is intentional for those layers, but it does mean we have to make this assumption for layers past the override.
            foreach (var layer in sprite.Comp.Layers[highestIndex..])
            {
                if (layer.ParentLayer != null)
                    continue;

                RenderLayerWithChildren(sprite, layer, drawingHandle, in matrices, angle, overrideDirection);
            }

#if DEBUG
            for (int i = 0; i < sprite.Comp.Layers.Count; i++)
            {
                //if (!seenLayers.Contains(i))  // A less disruptive error message, useful when debugging for multiple layers.
                    //Log.Error($"SpriteComponent of entity {ToPrettyString(sprite)} somehow skipped rendering a layer with index {i}; incorrectly applied LayersOrderOverride?");
                DebugTools.Assert(seenLayers.Contains(i), $"SpriteComponent of entity {ToPrettyString(sprite)} somehow skipped rendering a layer with index {i}; incorrectly applied LayersOrderOverride?");
            }
#endif

        }
        else
        {
            foreach (var layer in sprite.Comp.Layers)
            {
                if (layer.ParentLayer != null)
                    continue;

                RenderLayerWithChildren(sprite, layer, drawingHandle, in matrices, angle, overrideDirection);
            }
        }

        return;

        // Pre-step before rendering a sprite's layer, first rendering the given layer using the set rendering strategy and then recursively rendering any child layers after.
        void RenderLayerWithChildren(Entity<SpriteComponent> sprite, Layer layer, DrawingHandleWorld drawingHandle, ref readonly LayerRenderingStrategyMatrices matrices, Angle angle, Direction? overrideDirection)
        {
            if (sprite.Comp.GranularLayersRendering || layer.RenderingStrategy == LayerRenderingStrategy.UseSpriteStrategy)
            {
                RenderLayer(layer, drawingHandle, in matrices.UseSpriteStrategy, angle, overrideDirection);
            }
            else
            {
                switch (layer.RenderingStrategy)
                {
                    case LayerRenderingStrategy.UseSpriteStrategy:
                    case var _ when sprite.Comp.GranularLayersRendering:
                        RenderLayer(layer, drawingHandle, in matrices.UseSpriteStrategy, angle, overrideDirection);
                        break;
                    case LayerRenderingStrategy.Default:
                        RenderLayer(layer, drawingHandle, in matrices.Default, angle, overrideDirection);
                        break;
                    case LayerRenderingStrategy.NoRotation:
                        RenderLayer(layer, drawingHandle, in matrices.NoRotation, angle, overrideDirection);
                        break;
                    case LayerRenderingStrategy.SnapToCardinals:
                        RenderLayer(layer, drawingHandle, in matrices.SnapToCardinals, angle, overrideDirection);
                        break;
                    default:
                        Log.Error($"Tried to render a layer with unknown rendering stragegy: {layer.RenderingStrategy}");
                        break;
                }
            }

            foreach (var childIndex in layer.ChildLayers)
            {
                if (childIndex >= sprite.Comp.Layers.Count || childIndex < 0)
                {
                    Log.Error($"Tried to access a child layer with an index '{childIndex}' outside the bounds of the layer list for entity {ToPrettyString(sprite)}");
                    continue;
                }

                RenderLayerWithChildren(sprite, sprite.Comp.Layers[childIndex], drawingHandle, in matrices, angle, overrideDirection); // Recursion scares me.
            }

#if DEBUG
            //if (!seenLayers.Add(layer.Index)) // A less disruptive error message, useful when debugging for multiple layers.
                //Log.Error($"SpriteComponent of entity {ToPrettyString(sprite)} tried to render the same layer with index {layer.Index} more than once; looping recursion?");
            DebugTools.Assert(seenLayers.Add(layer.Index), $"SpriteComponent of entity {ToPrettyString(sprite)} tried to render the same layer with index {layer.Index} more than once; looping recursion?");
#endif

        }
    }

    /// <summary>
    /// Render a layer. This assumes that the input angle is between 0 and 2pi.
    /// </summary>
    private void RenderLayer(Layer layer, DrawingHandleWorld drawingHandle, ref readonly Matrix3x2 spriteMatrix, Angle angle, Direction? overrideDirection)
    {
        if (!layer.Visible || layer.Blank)
            return;

        var state = layer._actualState;
        var dir = state == null ? RsiDirection.South : Layer.GetDirection(state.RsiDirections, angle);

        // Set the drawing transform for this layer
        layer.GetLayerDrawMatrix(dir, out var layerMatrix, layer.Owner.Comp.NoRotation);

        // The direction used to draw the sprite can differ from the one that the angle would naively suggest,
        // due to direction overrides or offsets.
        if (overrideDirection != null && state != null)
            dir = overrideDirection.Value.Convert(state.RsiDirections);
        dir = dir.OffsetRsiDir(layer.DirOffset);

        AtlasTexture? atlasTexture = null;
        Texture texture;
        if (state != null)
        {
            atlasTexture = state.GetAtlasFrame(dir, layer.AnimationFrame);
            texture = atlasTexture;
        }
        else
        {
            texture = layer.Texture ?? GetFallbackTexture();
        }

        // TODO SPRITE
        // Refactor shader-param-layers to a separate layer type after layers are split into types & collections.
        // I.e., separate Layer -> RsiLayer, TextureLayer, LayerCollection, SpriteLayer, and ShaderLayer
        if (layer.CopyToShaderParameters != null)
        {
            HandleShaderLayer(layer, texture, layer.CopyToShaderParameters);
            return;
        }

        // Set the drawing transform for this layer
        var transformMatrix = Matrix3x2.Multiply(layerMatrix, spriteMatrix);
        drawingHandle.SetTransform(in transformMatrix);

        if (layer.Shader != null)
            drawingHandle.UseShader(layer.Shader);

        var layerColor = layer.Owner.Comp.color * layer.Color;
        var textureSize = texture.Size / (float) EyeManager.PixelsPerMeter;
        var quad = Box2.FromDimensions(textureSize / -2, textureSize);

        if (layer.UnShaded)
        {
            DebugTools.AssertNull(layer.Shader);
            DebugTools.Assert(layerColor is {R: >= 0, G: >= 0, B: >= 0, A: >= 0}, "Default shader should not be used with negative color modulation.");

            // Negative color modulation values are by the default shader to disable light shading.
            // Specifically we set colour = - 1 - colour
            // This is good enough to ensure that non-negative values become negative & is trivially invertible.
            layerColor = new(new Vector4(-1) - layerColor.RGBA);
        }

        if (atlasTexture != null)
            drawingHandle.DrawTextureRect(atlasTexture, quad, layerColor);
        else
            drawingHandle.DrawTextureRectRegion(texture, quad, layerColor);

        if (layer.Shader != null)
            drawingHandle.UseShader(null);
    }

    /// <summary>
    /// Handle a "fake layer" that just exists to modify the parameters of a shader being used by some other
    /// layer.
    /// </summary>
    private void HandleShaderLayer(Layer layer, Texture texture, CopyToShaderParameters @params)
    {
        // Multiple atrocities to god being committed right here.
        var otherLayerIdx = layer._parent.LayerMap[@params.LayerKey!];
        var otherLayer = layer._parent.Layers[otherLayerIdx];
        if (otherLayer.Shader is not { } shader)
            return;

        if (!shader.Mutable)
            otherLayer.Shader = shader = shader.Duplicate();

        var clydeTexture = Clyde.RenderHandle.ExtractTexture(texture, null, out var csr);

        if (@params.ParameterTexture is { } paramTexture)
            shader.SetParameter(paramTexture, clydeTexture);

        if (@params.ParameterUV is not { } paramUV)
            return;

        var sr = Clyde.RenderHandle.WorldTextureBoundsToUV(clydeTexture, csr);
        var uv = new Vector4(sr.Left, sr.Bottom, sr.Right, sr.Top);
        shader.SetParameter(paramUV, uv);
    }
}

/// <summary>
/// Stores the rendering matrices used for a sprite's layers.
/// </summary>
public readonly struct LayerRenderingStrategyMatrices
{
    public readonly Matrix3x2 UseSpriteStrategy;
    public readonly Matrix3x2 Default;
    public readonly Matrix3x2 SnapToCardinals;
    public readonly Matrix3x2 NoRotation;

    public LayerRenderingStrategyMatrices(Matrix3x2 useSpriteStrategy)
    {
        UseSpriteStrategy = useSpriteStrategy;
    }

    public LayerRenderingStrategyMatrices(Matrix3x2 useSpriteStrategy, Matrix3x2 defaultMatrix, Matrix3x2 snapToCardinals, Matrix3x2 noRotation)
    {
        UseSpriteStrategy = useSpriteStrategy;
        Default = defaultMatrix;
        SnapToCardinals = snapToCardinals;
        NoRotation = noRotation;
    }
}
