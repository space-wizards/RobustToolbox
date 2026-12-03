using System;
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Robust.Client.Placement.Modes
{
    public sealed class AlignPixel : SnapgridCenter
    {
        public AlignPixel(PlacementManager pMan) : base(pMan) { }

        public override void AlignPlacementMode(ScreenCoordinates mouseScreen)
        {
            MouseCoords = ScreenToCursorGrid(mouseScreen);

            var transformSys = pManager.EntityManager.System<SharedTransformSystem>();
            var gridIdOpt = transformSys.GetGrid(MouseCoords);
            SnapSize = 1f;
            if (gridIdOpt is EntityUid gridId && gridId.IsValid())
            {
                Grid = pManager.EntityManager.GetComponent<MapGridComponent>(gridId);
                SnapSize = Grid.TileSize; // Find snap size for the grid.
            }
            else
            {
                Grid = null;
            }

            GridDistancing = SnapSize; // Spacing between each entity for GridMode and LineMode, each entity is placed on the same relative coordinates of each tile.
            var step = 1f / (SnapSize * EyeManager.PixelsPerMeter); // 1 pixel of the tile.
            var mouseLocal = new Vector2( // Round local coordinates onto the nearest pixel. Rounding errors may occur.
                MathF.Round(MouseCoords.Position.X / step) * step,
                MathF.Round(MouseCoords.Position.Y / step) * step);

            // Adjust mouseCoords to new calculated position
            MouseCoords = new EntityCoordinates(MouseCoords.EntityId, mouseLocal + new Vector2(pManager.PlacementOffset.X, pManager.PlacementOffset.Y));
        }
    }
}
