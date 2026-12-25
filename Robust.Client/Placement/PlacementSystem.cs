using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Analyzers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Placement;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Reflection;
using Robust.Shared.Utility;
using Direction = Robust.Shared.Maths.Direction;

namespace Robust.Client.Placement
{
    public sealed partial class PlacementSystem : SharedPlacementSystem
    {
        [Dependency] private IPlayerManager _player = default!;
        [Dependency] private IReflectionManager _reflectionManager = default!;
        [Dependency] private IEyeManager _eyeManager = default!;
        [Dependency] private IInputManager _inputManager = default!;
        [Dependency] private IOverlayManager _overlayManager = default!;
        [Dependency] private ITileDefinitionManager _tileDefinitionManager = default!;
        [Dependency] private InputSystem _inputSystem = default!;
        [Dependency] private SharedMapSystem _maps = default!;
        [Dependency] private SharedTransformSystem _xformSystem = default!;
        [Dependency] private SpriteSystem _sprite = default!;

        /// <summary>
        /// The name of the placement mode option to just use the default for the selected entity.
        /// </summary>
        public const string DefaultModeName = "Default";

        private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";

        /// <summary>
        /// Dictionary of all placement mode types
        /// </summary>
        private readonly Dictionary<string, Type> _modeDictionary = new();

        /// <summary>
        /// Tells this system to try to handle placement of an entity during the next frame
        /// </summary>
        private bool _placenextframe;

        // Massive hack to avoid creating a billion grids for now.
        private bool _gridFrameBuffer;

        private bool _dragStarted;

        /// <summary>
        /// Allows various types of placement as singular, line, or grid placement where placement mode allows this type of placement
        /// </summary>
        public PlacementTypes PlacementType { get; set; }

        /// <summary>
        /// Holds the anchor that we can try to spawn in a line or a grid from
        /// </summary>
        public EntityCoordinates StartPoint { get; set; }

        /// <summary>
        /// Whether the placement system is currently in a mode where it accepts actions
        /// </summary>
        public bool IsActive
        {
            get => _isActive;
            private set
            {
                _isActive = value;

                if (CurrentPermission?.UseEditorContext is false)
                    return;

                SwitchEditorContext(value);
            }
        }

        /// <summary>
        /// Determines whether we are using the mode to delete an entity on click
        /// </summary>
        public bool Eraser { get; private set; }

        /// <summary>
        /// Do we replace any existing entities with matching keys.
        /// </summary>
        public bool Replacement { get; set; } = true;

        public bool CreateGrid { get; set; } = true;

        /// <summary>
        /// Holds the selection rectangle for the eraser
        /// </summary>
        public Box2Rotated? EraserRect { get; set; }

        /// <summary>
        /// Drawing shader for drawing without being affected by lighting
        /// </summary>
        private ShaderInstance? _drawingShader;

        /// <summary>
        /// The entity for placement overlay.
        /// Colour of this gets swapped around in PlacementMode.
        /// This entity needs to stay in nullspace.
        /// </summary>
        public EntityUid? CurrentPlacementOverlayEntity { get; set; }

        /// <summary>
        /// A BAD way to explicitly control the icons used!!!
        /// Need to fix Content for this
        /// </summary>
        public List<IDirectionalTextureProvider>? CurrentTextures {
            set {
                PreparePlacementTexList(value, !Hijack?.CanRotate ?? value != null, null);
            }
        }

        /// <summary>
        /// Which of the placement orientations we are trying to place with
        /// </summary>
        public PlacementMode? CurrentMode { get; set; }

        public PlacementInformation? CurrentPermission { get; set; }

        public PlacementHijack? Hijack { get; private set; }

        private EntityPrototype? _currentPrototype;

        /// <summary>
        /// The prototype of the entity we are going to spawn on click
        /// </summary>
        public EntityPrototype? CurrentPrototype
        {
            get => _currentPrototype;
            set
            {
                _currentPrototype = value;

                if (value != null)
                {
                    PlacementOffset = value.PlacementOffset;
                }

                ColliderAABB = new Box2(0f, 0f, 0f, 0f);
            }
        }

        public Vector2i PlacementOffset { get; set; }

        /// <summary>
        /// The box which certain placement modes collision checks will be done against
        /// </summary>
        public Box2 ColliderAABB { get; set; } = new(0f, 0f, 0f, 0f);

        private Direction _direction = Direction.South;

        private bool _mirrored;

        /// <summary>
        /// Whether a tile placement should be mirrored or not.
        /// </summary>
        public bool Mirrored
        {
            get => _mirrored;
            set
            {
                _mirrored = value;
                MirroredChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// The direction to spawn the entity in (presently exposed for EntitySpawnWindow UI)
        /// </summary>
        public Direction Direction
        {
            get => _direction;
            set
            {
                _direction = value;
                DirectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private string[]? _allModeNames;

        /// <summary>
        /// An array of the names of all available placement modes.
        /// </summary>
        public string[] AllModeNames => _allModeNames ??= [DefaultModeName, .. _modeDictionary.Keys.Order()];

        public static string[] GetAllModeNames(IReflectionManager reflection)
        {
            return [DefaultModeName, .. reflection.GetAllChildren<PlacementMode>().Select(t => t.Name).Order()];
        }

        /// <summary>
        /// Gets called when Direction changed (presently for EntitySpawnWindow/TileSpawnWindow UI)
        /// </summary>
        public event EventHandler? DirectionChanged;

        /// <summary>
        /// Gets called when Mirrored changed (presently for TileSpawnWindow UI)
        /// </summary>
        public event EventHandler? MirroredChanged;

        /// <summary>
        /// Gets called when the placement system changed its build/erase mode or when the hijacks changed
        /// </summary>
        public event EventHandler? PlacementChanged;

        private PlacementOverlay _drawOverlay = default!;
        private bool _isActive;

        public override void Initialize()
        {
            base.Initialize();

            UpdatesAfter.Add(typeof(EyeSystem));

            _drawingShader = ProtoMan.Index(UnshadedShader).Instance();

            foreach (var type in _reflectionManager.GetAllChildren<PlacementMode>())
            {
                _modeDictionary.Add(type.Name, type);
            }

            _drawOverlay = new PlacementOverlay(this);
            _overlayManager.AddOverlay(_drawOverlay);

            CommandBinds.Builder
                .Bind(EngineKeyFunctions.EditorLinePlace, InputCmdHandler.FromDelegate(
                    session =>
                    {
                        if (IsActive && !Eraser) ActivateLineMode();
                    }))
                .Bind(EngineKeyFunctions.EditorGridPlace, InputCmdHandler.FromDelegate(
                    session =>
                    {
                        if (IsActive)
                        {
                            if (Eraser)
                            {
                                EraseRectMode();
                            }
                            else
                            {
                                ActivateGridMode();
                            }
                        }
                    }))
                .Bind(EngineKeyFunctions.EditorPlaceObject, new PointerStateInputCmdHandler(
                    (session, netCoords, nent) =>
                    {
                        if (!IsActive)
                            return false;

                        if (EraserRect.HasValue)
                        {
                            HandleRectDeletion(StartPoint, EraserRect.Value);
                            EraserRect = null;
                            return true;
                        }

                        if (Eraser)
                        {
                            if (HandleDeletion(netCoords))
                                return true;

                            if (nent == EntityUid.Invalid)
                            {
                                return false;
                            }

                            HandleDeletion(nent);
                        }
                        else
                        {
                            _placenextframe = true;
                            _dragStarted = false;
                        }

                        return true;
                    },
                    (session, coords, uid) =>
                    {
                        if (!IsActive || Eraser || !_placenextframe)
                            return false;

                        //Places objects for non-tile entities
                        if (!CurrentPermission!.IsTile)
                            HandlePlacement();

                        _gridFrameBuffer = false;
                        _placenextframe = false;
                        _dragStarted = false;
                        return true;
                    }, true))
                .Bind(EngineKeyFunctions.EditorRotateObject, InputCmdHandler.FromDelegate(
                    session =>
                    {
                        if (IsActive && !Eraser) Rotate();
                    }))
                .Bind(EngineKeyFunctions.EditorCancelPlace, InputCmdHandler.FromDelegate(
                    session =>
                    {
                        if (!IsActive)
                            return;
                        if (DeactivateSpecialPlacement())
                            return;
                        Clear();
                    }, outsidePrediction: true))
                .Register<PlacementSystem>();
        }

        public override void Shutdown()
        {
            base.Shutdown();

            CommandBinds.Unregister<PlacementSystem>();
            _overlayManager.RemoveOverlay(_drawOverlay);
            _drawOverlay.Dispose();
        }

        [SubscribeLocalEvent]
        private void OnDetached(LocalPlayerDetachedEvent args)
        {
            Clear();
        }

        private void SwitchEditorContext(bool enabled)
        {
            if (enabled)
            {
                _inputManager.Contexts.SetActiveContext("editor");
            }
            else
            {
                _inputSystem.SetEntityContextActive();
            }
        }

        [SubscribeNetworkEvent]
        private void OnStartPlacement(PlacementStartEvent msg)
        {
            CurrentPermission = new PlacementInformation
            {
                Range = msg.Range,
                IsTile = msg.IsTile,
                EntityType = msg.ObjType, // tile or ent type
                PlacementOption = msg.AlignOption,
            };

            BeginPlacing(CurrentPermission);
        }

        [SubscribeNetworkEvent]
        private void OnCancelPlacement(PlacementCancelEvent msg)
        {
            Clear();
        }

        public void Clear()
        {
            ClearWithoutDeactivation();
            IsActive = false;
        }

        private void ClearWithoutDeactivation()
        {
            PlacementChanged?.Invoke(this, EventArgs.Empty);
            Hijack = null;
            EnsureNoPlacementOverlayEntity();
            CurrentPrototype = null;
            CurrentPermission = null;
            CurrentMode = null;
            DeactivateSpecialPlacement();
            _placenextframe = false;
            _dragStarted = false;
            Eraser = false;
            EraserRect = null;
            PlacementOffset = Vector2i.Zero;
        }

        public void Rotate()
        {
            if (Hijack != null && !Hijack.CanRotate)
                return;

            switch (Direction)
            {
                case Direction.North:
                    Direction = Direction.East;
                    break;
                case Direction.East:
                    Direction = Direction.South;
                    break;
                case Direction.South:
                    Direction = Direction.West;
                    break;
                case Direction.West:
                    Direction = Direction.North;
                    break;
            }
        }

        public void HandlePlacement()
        {
            if (!IsActive || Eraser)
                return;

            switch (PlacementType)
            {
                case PlacementTypes.None:
                    RequestPlacement([CurrentMode!.MouseCoords], continueDrag: _dragStarted);
                    _dragStarted = true;
                    break;
                case PlacementTypes.Line:
                    RequestPlacement(CurrentMode!.LineCoordinates());
                    DeactivateSpecialPlacement();
                    break;
                case PlacementTypes.Grid:
                    _gridFrameBuffer = true;
                    RequestPlacement(CurrentMode!.GridCoordinates());
                    DeactivateSpecialPlacement();
                    break;
            }
        }

        public bool HandleDeletion(EntityCoordinates coordinates)
        {
            if (!IsActive || !Eraser) return false;
            if (Hijack != null)
                return Hijack.HijackDeletion(coordinates);

            return false;
        }

        public void HandleDeletion(EntityUid entity)
        {
            if (!IsActive || !Eraser) return;
            if (Hijack != null && Hijack.HijackDeletion(entity)) return;

            RaiseNetworkEvent(new RequestEraseEntityEvent
            {
                Entity = GetNetEntity(entity),
            });
        }

        public void HandleRectDeletion(EntityCoordinates start, Box2Rotated rect)
        {
            var centerCoords = _xformSystem.ToCoordinates(new MapCoordinates(rect.Origin, _xformSystem.GetMapId(start)));

            RaiseNetworkEvent(new RequestEraseRectEvent
            {
                Center = GetNetCoordinates(centerCoords),
                Size = rect.Box.Size,
                Rotation = rect.Rotation,
            });
        }

        public void ToggleEraser()
        {
            if (!Eraser && !IsActive)
            {
                IsActive = true;
                Eraser = true;
            }
            else Clear();
        }

        public void ToggleEraserHijacked(PlacementHijack hijack)
        {
            if (!Eraser && !IsActive)
            {
                IsActive = true;
                Eraser = true;
                Hijack = hijack;
            }
            else Clear();
        }

        public void BeginPlacing(PlacementInformation info, PlacementHijack? hijack = null)
        {
            BeginHijackedPlacing(info, hijack);
        }

        public void BeginHijackedPlacing(PlacementInformation info, PlacementHijack? hijack = null)
        {
            ClearWithoutDeactivation();

            if (info.PlacementOption is not { } option || !_modeDictionary.TryGetValue(option, out var placeMode))
            {
                Log.Warning($"Invalid placement mode `{info.PlacementOption}`");
                Clear();
                return;
            }

            CurrentPermission = info;
            CurrentMode = (PlacementMode) Activator.CreateInstance(placeMode, this)!;

            if (hijack != null)
            {
                Hijack = hijack;
                Hijack.StartHijack(this);
                IsActive = true;
                return;
            }

            if (info.IsTile)
                PreparePlacementTile();
            else
                PreparePlacement(info.EntityType!);
        }

        private bool CurrentMousePosition(out ScreenCoordinates coordinates)
        {
            // Try to get current map.
            var map = MapId.Nullspace;
            if (TryComp(_player.LocalEntity, out TransformComponent? xform))
            {
                map = xform.MapID;
            }

            if (map == MapId.Nullspace || CurrentPermission == null || CurrentMode == null)
            {
                coordinates = default;
                return false;
            }

            coordinates = _inputManager.MouseScreenPosition;
            return coordinates.IsValid;
        }

        private bool CurrentEraserMouseCoordinates(out EntityCoordinates coordinates)
        {
            if (!TryComp(_player.LocalEntity, out TransformComponent? xform))
            {
                coordinates = new EntityCoordinates();
                return false;
            }

            var mousePosition = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);

            if (xform.MapID == MapId.Nullspace || !Eraser || mousePosition.MapId == MapId.Nullspace)
            {
                coordinates = new EntityCoordinates();
                return false;
            }

            coordinates = _xformSystem.ToCoordinates(mousePosition);
            return true;
        }

        public override void FrameUpdate(float frameTime)
        {
            base.FrameUpdate(frameTime);

            if (!CurrentMousePosition(out var mouseScreen))
            {
                if (EraserRect.HasValue)
                {
                    if (!CurrentEraserMouseCoordinates(out EntityCoordinates end))
                        return;

                    var startPos = _xformSystem.ToWorldPosition(StartPoint);
                    var endPos = _xformSystem.ToWorldPosition(end);
                    var eyeRot = _eyeManager.CurrentEye.Rotation;

                    var diff = eyeRot.RotateVec(endPos - startPos);
                    var size = new Vector2(MathF.Abs(diff.X), MathF.Abs(diff.Y));
                    var centerPos = (startPos + endPos) / 2f;
                    EraserRect = new Box2Rotated(Box2.CenteredAround(centerPos, size), -eyeRot, centerPos);
                }
                return;
            }

            CurrentMode!.AlignPlacementMode(mouseScreen);

            // continues tile placement but placement of entities only occurs on mouseUp
            if (_placenextframe && CurrentPermission!.IsTile && !_gridFrameBuffer)
            {
                HandlePlacement();
            }
        }

        private void ActivateLineMode()
        {
            if (!CurrentMode!.HasLineMode)
                return;

            if (!CurrentMousePosition(out var mouseScreen))
                return;

            CurrentMode.AlignPlacementMode(mouseScreen);
            StartPoint = CurrentMode.MouseCoords;
            PlacementType = PlacementTypes.Line;
        }

        private void ActivateGridMode()
        {
            if (!CurrentMode!.HasGridMode)
                return;

            if (!CurrentMousePosition(out var mouseScreen))
                return;

            CurrentMode.AlignPlacementMode(mouseScreen);
            StartPoint = CurrentMode.MouseCoords;
            PlacementType = PlacementTypes.Grid;
        }

        private void EraseRectMode()
        {
            if (!CurrentEraserMouseCoordinates(out EntityCoordinates coordinates))
                return;

            StartPoint = coordinates;
            var startPos = _xformSystem.ToWorldPosition(coordinates);
            var eyeRot = _eyeManager.CurrentEye.Rotation;
            EraserRect = new Box2Rotated(new Box2(startPos, startPos), -eyeRot, startPos);
        }

        private bool DeactivateSpecialPlacement()
        {
            if (PlacementType == PlacementTypes.None)
                return false;

            PlacementType = PlacementTypes.None;
            return true;
        }

        private void Render(in OverlayDrawArgs args)
        {
            if (CurrentMode == null || !IsActive)
            {
                if (EraserRect.HasValue)
                {
                    args.WorldHandle.UseShader(_drawingShader);
                    args.WorldHandle.DrawRect(EraserRect.Value, new Color(255, 0, 0, 50));
                }
                return;
            }

            CurrentMode.Render(args);

            if (CurrentPermission is not {Range: > 0} ||
                !CurrentMode.RangeRequired ||
                _player.LocalEntity is not {Valid: true} controlled)
                return;

            var worldPos = _xformSystem.GetWorldPosition(controlled);

            args.WorldHandle.DrawCircle(worldPos, CurrentPermission.Range, new Color(1, 1, 1, 0.25f));
        }

        private void EnsureNoPlacementOverlayEntity()
        {
            if (CurrentPlacementOverlayEntity == null)
                return;

            if (!Deleted(CurrentPlacementOverlayEntity))
                Del(CurrentPlacementOverlayEntity.Value);

            CurrentPlacementOverlayEntity = null;
        }

        private Entity<SpriteComponent> SetupPlacementOverlayEntity()
        {
            EnsureNoPlacementOverlayEntity();
            CurrentPlacementOverlayEntity = Spawn();
            return (CurrentPlacementOverlayEntity.Value, EnsureComp<SpriteComponent>(CurrentPlacementOverlayEntity.Value));
        }

        private void PreparePlacement(string templateName)
        {
            EnsureNoPlacementOverlayEntity();

            var prototype = ProtoMan.Index<EntityPrototype>(templateName);
            CurrentPrototype = prototype;
            IsActive = true;

            CurrentPlacementOverlayEntity = Spawn(templateName);
            EntityManager.RunMapInit(
                CurrentPlacementOverlayEntity.Value,
                MetaData(CurrentPlacementOverlayEntity.Value));
        }

        public void PreparePlacementSprite(Entity<SpriteComponent> sprite)
        {
            var sc = SetupPlacementOverlayEntity();
            _sprite.CopySprite(sprite.AsNullable(), sc.AsNullable());
        }

        [Obsolete("Use the Entity<SpriteComponent> overload.")]
        public void PreparePlacementSprite(SpriteComponent sprite)
        {
            PreparePlacementSprite((sprite.Owner, sprite));
        }

        public void PreparePlacementTexList(List<IDirectionalTextureProvider>? texs, bool noRot, EntityPrototype? prototype)
        {
            var sc = SetupPlacementOverlayEntity();
            if (texs != null)
            {
                // This one covers most cases (including Construction)
                foreach (var v in texs)
                {
                    if (v is RSI.State st)
                    {
                        _sprite.AddRsiLayer(sc.AsNullable(), st.StateId, st.RSI);
                    }
                    else
                    {
                        // Fallback
                        _sprite.AddTextureLayer(sc.AsNullable(), v.Default);
                    }
                }
            }
            else
            {
                _sprite.AddTextureLayer(sc.AsNullable(), new ResPath("/Textures/Interface/tilebuildoverlay.png"));
            }

            sc.Comp.NoRotation = noRot;

            if (prototype != null && prototype.TryComp<SpriteComponent>(out var spriteComp, Factory))
            {
                _sprite.SetScale(sc.AsNullable(), spriteComp.Scale);
            }
        }

        private void PreparePlacementTile()
        {
            var sc = SetupPlacementOverlayEntity();
            _sprite.AddTextureLayer(sc.AsNullable(), new ResPath("/Textures/Interface/tilebuildoverlay.png"));

            IsActive = true;
        }

        private void RequestPlacement(IEnumerable<EntityCoordinates> coordinates, bool continueDrag = false)
        {
            if (CurrentPermission == null)
                return;

            var netCoordinates = new List<NetCoordinates>();

            foreach (var coords in coordinates)
            {
                if (!CurrentMode!.IsValidPosition(coords))
                    continue;

                if (Hijack != null && Hijack.HijackPlacementRequest(coords))
                    continue;

                if (CurrentPermission.IsTile && IsSameTile(coords))
                    continue;

                netCoordinates.Add(GetNetCoordinates(coords));
            }

            if (netCoordinates.Count == 0)
                return;

            if (CurrentPermission.IsTile)
            {
                RaiseNetworkEvent(new RequestPlaceTilesEvent
                {
                    TileType = CurrentPermission.TileType,
                    Direction = Direction,
                    Mirrored = Mirrored,
                    CreateGrid = CreateGrid,
                    ContinueDrag = continueDrag,
                    Coordinates = netCoordinates,
                    // Sirius
                    TileLayer = CurrentPermission.TileLayer,
                    TileAlpha = CurrentPermission.TileAlpha,
                });
            }
            else
            {
                RaisePredictiveEvent(new RequestPlaceEntitiesEvent
                {
                    Prototype = CurrentPermission.EntityType ?? string.Empty,
                    Direction = Direction,
                    Replacement = Replacement,
                    Coordinates = netCoordinates,
                });
            }
        }

        private bool IsSameTile(EntityCoordinates coordinates)
        {
            // If we have actually placed something on a valid grid...
            if (_xformSystem.GetGrid(coordinates) is not { } gridId || !TryComp(gridId, out MapGridComponent? grid))
                return false;

            if (!_tileDefinitionManager.TryGetDefinition(CurrentPermission!.TileType, out var tileDef))
                return false;

            // no point changing the tile to the same thing.
            var tile = _maps.GetTileRef(gridId, grid, coordinates).Tile;
            var placed = GetPlacementTile(tileDef, Direction, Mirrored);
            return tile.TypeId == placed.TypeId && tile.RotationMirroring == placed.RotationMirroring;
        }

        public enum PlacementTypes : byte
        {
            None = 0,
            Line = 1,
            Grid = 2
        }

        internal sealed class PlacementOverlay : Overlay
        {
            private readonly PlacementSystem _system;
            public override OverlaySpace Space => OverlaySpace.WorldSpace;

            public PlacementOverlay(PlacementSystem system)
            {
                _system = system;
                ZIndex = 100;
            }

            protected internal override void Draw(in OverlayDrawArgs args)
            {
                _system.Render(args);
            }
        }
    }
}
