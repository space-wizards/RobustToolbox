using System;
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Robust.Client.Placement.Modes
{
    [Virtual]
    public class SnapgridCenter : PlacementMode
    {
        protected MapGridComponent? Grid;
        protected float SnapSize;

        public override bool HasLineMode => true;
        public override bool HasGridMode => true;

        public SnapgridCenter(PlacementManager pMan) : base(pMan) { }

        public override void Render(in OverlayDrawArgs args)
        {
            var transformSys = pManager.EntityManager.System<SharedTransformSystem>();

            if (Grid != null && transformSys.GetGrid(MouseCoords) is { } gridUid && gridUid.IsValid())
            {
                args.WorldHandle.SetTransform(transformSys.GetWorldMatrix(gridUid));

                // Draw the tile grid within viewport and grid bounds from grid's position and rotation.
                var drawBounds = transformSys.GetInvWorldMatrix(gridUid).TransformBox(args.WorldBounds).Intersect(Grid.LocalAABB);

                if (!drawBounds.IsEmpty())
                {
                    var startX = MathF.Floor(drawBounds.Left / SnapSize) * SnapSize;
                    var endX = MathF.Ceiling(drawBounds.Right / SnapSize) * SnapSize;
                    var startY = MathF.Floor(drawBounds.Bottom / SnapSize) * SnapSize;
                    var endY = MathF.Ceiling(drawBounds.Top / SnapSize) * SnapSize;

                    var gridColor = new Color(0, 0, 0.3f);

                    // Iterate through screen, creating gridlines.
                    for (var x = startX; x <= endX; x += SnapSize)
                        args.WorldHandle.DrawLine(new Vector2(x, startY), new Vector2(x, endY), gridColor);

                    for (var y = startY; y <= endY; y += SnapSize)
                        args.WorldHandle.DrawLine(new Vector2(startX, y), new Vector2(endX, y), gridColor);
                }

                // Return to default matrix after rendering the grid.
                args.WorldHandle.SetTransform(Matrix3x2.Identity);
            }

            // Draw grid BELOW the ghost thing.
            base.Render(args);
        }

        public override void AlignPlacementMode(ScreenCoordinates mouseScreen)
        {
            MouseCoords = ScreenToCursorGrid(mouseScreen);

            var gridIdOpt = pManager.EntityManager.System<SharedTransformSystem>().GetGrid(MouseCoords);
            SnapSize = 1f;
            if (gridIdOpt is { } gridId && gridId.IsValid())
            {
                Grid = pManager.EntityManager.GetComponent<MapGridComponent>(gridId);
                SnapSize = Grid.TileSize; //Find snap size for the grid.
            }
            else
            {
                Grid = null;
            }

            GridDistancing = SnapSize;

            var mouseLocal = new Vector2( //Round local coordinates onto the snap grid
                (float)(MathF.Round((MouseCoords.Position.X / SnapSize - 0.5f), MidpointRounding.AwayFromZero) + 0.5) * SnapSize,
                (float)(MathF.Round((MouseCoords.Position.Y / SnapSize - 0.5f), MidpointRounding.AwayFromZero) + 0.5) * SnapSize);

            //Adjust mouseCoords to new calculated position
            MouseCoords = new EntityCoordinates(MouseCoords.EntityId, mouseLocal + new Vector2(pManager.PlacementOffset.X, pManager.PlacementOffset.Y));
        }

        public override bool IsValidPosition(EntityCoordinates position)
        {
            if (!RangeCheck(position))
            {
                return false;
            }

            return true;
        }
    }
}
