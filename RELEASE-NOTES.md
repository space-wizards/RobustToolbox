# Release notes for RobustToolbox.

<!--
NOTE: automatically updated sometimes by version.py.
Don't change the format without looking at the script!
-->

<!--START TEMPLATE
## Master

### Breaking changes

*None yet*

### New features

*None yet*

### Bugfixes

*None yet*

### Other

*None yet*

### Internal

*None yet*


END TEMPLATE-->

## Master

### Breaking changes

* `MassData.I` from `FixtureSystem.GetMassData` is now the inertia about the shape's centroid instead of the body origin.
* The container spawn methods now raise `MapInitEvent` after the entity has been inserted or dropped instead of before while it was still in nullspace. Container and parent change eventbus handlers may now see these entities before they are map-initialized.
* `SpawnNextToOrDrop(string?,EntityUid,TransformComponent?,ComponentRegistry?)` methods have been marked obsolete in favour of `SpawnNextToOrDrop(EntProtoId?,Entity<TransformComponent?>,Vector2 = default,ComponentRegistry?)`. Because of this, some `Entity<T>`s will need to first be explicity converted into `EntityUid`s. Some intances of the obsoletetion warning will not need any changes and will be properly converted as is.
* DropNextTo and anything using it will now inherit the rotation of the target instead of the target's parent.

### New features

* Added `TrySpawnInContainer` and `SpawnInContainerOrDrop` overloads that take a `BaseContainer`.
* Added a `SharedContainerSystem.InsertOrDrop` overload that takes a container ID.
* Added `[SubscribeAllEvent]` to replace `[EventSubscription]`, which is now obsolete.
* SpawnNextToOrDrop methods can now offset their spawns by passing in a Vector2. This offset is always relative to the target.

### Bugfixes

* Fixed audio effects set by the server not being applied to newly played audio on the client.
* Fixed auxiliary audio slots never being freed, which broke all audio effects once OpenAL ran out of them.
* Fixed changes to an audio effect not doing anything until it was set on the auxiliary slot again.
* Fixed audio effects still calling into OpenAL on headless clients, or if the audio device doesn't support them.
* Fixed contained entities ending up outside of their containers on the client when they were moved between containers while out of PVS range.
* Fix PVS disconnections not being cleared.
* Fix body inertia losing precision for fixtures far from the body origin e.g. grid chunks.
* Fixed a server crash when a player disconnects while the PVS data of deleted entities is still being cleared.
* Entity network messages from clients can no longer be queued forever on the server. Messages stamped too far in the future are now moved back to a limit, exceeding a per-client queue limit disconnects the client, and queued messages are dropped when a client disconnects. See the new `net.entity_msg_max_tick_lead` and `net.entity_msg_max_queued_per_client` CVars.
* Fixed sandbox checks being skipped for parts of some methods.
* The client now validates the transfer channel endpoint sent by the server. Endpoints on a private or loopback address only work if the server itself is on one.
* Fixed the console log handler hanging on some messages containing emoji.
* The `loglevel` command can no longer create sawmills.
* The status host no longer tries to generate ACZ data if `build.download_url` is set, and errors while packaging assets no longer crash the process.
* Sandboxed content can no longer clear or create dependency collections, mount custom content roots, or construct and inherit some engine managers.
* Sandboxed content can no longer use `ISerializationManager` to create engine types that are not data definitions.
* Sandboxed content can no longer register engine types to `IDependencyCollection` without a factory.
* Fixed memory growing throughout a round from archetypes that no longer have any entities.
* Fixed `gl_FrontFacing` being inverted in shaders after lighting is drawn.

### Other

* Fixture proxies use enlarged AABBs and only re-query the broadphase once a shape leaves its enlarged AABB. Approximate lookups can return things up to that much further away.

### Internal

*None yet*


## 300.0.1


## 300.0.0

### Breaking changes

* `IAudioSource.Gain` and `Volume` no longer include occlusion when read. Use `FinalGain` for that.
* Colors passed to `DrawPrimitives` and filled `DrawCircle` are no longer converted from sRGB twice, so they will look brighter. Remove any `Color.ToSrgb` calls that made up for it.
* `DrawVertexUV2DColor.Color` is documented as sRGB and not linear which is how it was already being rendered. Remove any `Color.FromSrgb` calls for it.
* Content can no longer define ref fields, or write to readonly fields of other assemblies.
* Content can no longer write through readonly references, such as `in` parameters and `ref readonly` returns.
* `ControlRenderArguments.Total` and `ControlRenderArguments.CoordinateTransform` are now internal.
* `IDynamicTypeFactory` and `ISandboxHelper` can no longer create delegates.
* Content on the client can only write files with known safe extensions to user data, and can no longer modify the client config or `/soundfonts`.
* Malformed soundfonts from content are now rejected. User soundfonts can only be loaded from `/soundfonts`.
* MIDI NRPN events are now ignored.
* `MapLightComponent.AmbientLightColor`, `SharedMapSystem.SetAmbientLight`, `GetClearColorEvent.Color` and `IClyde.GetClearColor` are now sRGB. Remove any `Color.FromSrgb` calls from values passed to them.
* `LightLevelSystem` light colors are now sRGB instead of linear. Use `Color.ToLinear()` before doing any maths on them.

### New features

* Added `ClientGain` to `IAudioSource` and `AudioComponent`, a multiplier for clients to change how loud they hear a sound without it being overwritten.
* `replay_load` opens the FileDialogManager if no args are supplied.
* Replays now have their own compression level cvar, `replay.compress_level` (default 9) instead of using `net.pvs_compress_level` (default 3).
* `MarkupNode` is now lazy-loaded and only allocates the attributes dictionary when accessed. To avoid the allocation use `node.TryGetAttribute`.
* Added `IClyde.CreatePrimitiveBuffer` and a `DrawPrimitives` overload for drawing a range of indices from a buffer.
* Added `LinearColor` for colors in linear light, and `Color.ToLinear()` to get one.

### Bugfixes

* Fixed `DrawPrimitives` and filled `DrawCircle` colors being too dark.
* Fixed filled circles drawn with `DrawingHandleWorld.DrawCircle` ignoring `Modulate`.
* `BaseButton.SetClickPressed` no longer plays the click sound if the button was already in the requested state.
* Fixed a client crash when disconnecting with the entity or tile spawn window open.
* Fix clients that join just after the server starts being sent a full game state every tick until their first ack arrives.
* Fix zstd streams and WebView reading out of bounds with misbehaving streams.
* Fix `IFileDialogManager.SaveFile` being able to save outside of the folder the user picked when appending an extension.
* Closing a secondary window no longer leaks its OpenGL context, and frees its render texture right away instead of waiting for the GC.
* Fix client crash when no audio device is available.
* `LightLevelSystem` now converts light colors to linear like the renderer does.

### Other

* The client now compiles NetSerializer's deserializers during startup rather than the first time each type is received.
* Fluidsynth is now loaded during the loading screen, rather than when the first instrument starts playing.
* Updated SpaceWizards.NetSerializer to 1.2.0.
* Graphics debugger groups now go through the render queue so that queued draws show up in the right group.
* Exceptions from the client's user data directory no longer contain the real path on disk.

### Internal

* Game states are now serialized into a `MemoryStream` again that each PVS session reuses.
* Disable pooling for ImageSharp while preloading images, saving a significant amount of memory for a running game.


## 299.3.0

### New features

* `CompletionHelper` for directories now adds a trailing separator.
* All of the map commands now have `CompletionHelpers`.

### Bugfixes

* Fix RichTextEntry causing exceptions in some instances.
* PVS no longer resends every visible entity each tick to clients whose acks take more than 20 ticks to arrive.

### Other

* Contained entities no longer implicitly detach when leaving PVS range, only when containers re-enter and the contained entities are no longer present in the state. This is both a clientside optimization and an indirect bugfix.
* Game states now only include entity deletions the player hasn't acked yet instead of every deletion since the highest ping player's last ack. Full states also no longer include deletions.
* `DirtyFields` no longer allocates when dirtying up to 8 fields.
* Update lidgren to 5c62ba0f57f5f4216b7287654dfb972a3fe7ea66


## 299.2.2

### New features

* Added the `toolshed.max_input_length` CVar (default 4096) to limit the length of Toolshed commands and autocomplete requests sent by players. The server console and session-less invocations are not limited.

### Bugfixes

* Fixed deeply nested Toolshed expressions overflowing the stack and crashing the server, and nested block commands like `map` taking exponential time to parse. The parser now limits nesting depth and total parse work.


## 299.2.1

### Bugfixes

* Increased unreliable input buffer to avoid any getting stalled in the roundtrip.


## 299.2.0

### Bugfixes

* Fixed reconnecting without restarting the game leaving the client replaying stale inputs from the old connection.
* Mouse clicks in web views now carry the Shift, Ctrl and Alt keys, so pages see `shiftKey`, `ctrlKey` and `altKey` on them.
* Fix SplitContainer not measuring properly.

### Other

* Physics no longer allocates island lists every step.
* Raised the default `net.pvs_unacked_enter_budget` from 250 to 500. This should cover up to 330ms ping with the same pop-in rate as before unreliable states.


## 299.1.0

### New features

* Input commands are now sent unreliably with every command the server hasn't acknowledged repeated each tick, instead of once over a reliable channel. A lost packet now costs one tick instead of a resend round trip which stops your own character rubber-banding on lossy connections. Set `net.input_redundant` to false to go back to reliable inputs.
* Predictive events can opt into the same treatment with `[RedundantPredictiveEvent]`; they are sent with the input commands and repeated until acknowledged. Meant for events raised every tick like, inputs.
* Added `net.pvs_unacked_enter_budget` (default 250): the most entering entities a client can queue while waiting for an ack in high load / ping situations.

### Bugfixes

* The server now only acknowledges a client message sequence once every earlier one has been processed.
* Cache soundfonts to avoid re-parsing packaged ones and stalling the game thread.

### Internal

* Reduce PVS lock-contention over `RobustSerializer` stats.


## 299.0.0

### Breaking changes

* PlacementManager is now PlacementSystem. All of its prior `NetMessages` are `EntityEventArgs` and it needs to be treated as a system dependency.
* Removed `MsgState.ReliableThreshold`. Game states are no longer sent reliably due to size.
* Lidgren now fragments unreliable messages larger than the MTU (`NetUnreliableSizeBehaviour.NormalFragmentation`) instead of sending them as one oversized datagram.
* Comp registration order is now consistent, ordered alphabetically. MetaData, Transform, and Physics are always registered first, in that order. This makes it so starting components is always done in the same order consistently across client, server, and instances of the game. This affects the order in which an entity's components are started, and the order in which components receive events, if no explicit ordering is specified for them in an entity system. To fix any bugs from this, either specify the order in which components should receive events, using before: and after: in RaiseLocalEvent, or make the code that runs when those events are raised not order-dependant.

### New features

* Made `WordWrap` public.
* You can now drag tile placement without creating additional grids with placement.
* ReplayControlWidget now has a game.time_scale slider.
* `IFileDialogManager.SaveFile` has a new optional `appendExtension` parameter. When true, the selected filter's extension is appended if the chosen name has none of the filters' extensions, unless that would select a file that already exists.
* Add `GetWorldMatrix` and `GetRelativeMatrix` methods to get matrices where you have an ancestor's existing matrix or to get one relative to them.

### Bugfixes

* Fix replay writing returning the TCS before writing is finished.
* `CurTime` no longer moves back and forth within a tick while a replay is paused.
* `Sprite` and `AnimationPlayer` animations now follow `game.time_scale` and stop while the game or a replay is paused. Use`IClientGameTiming.AnimationSpeed` and `IClientGameTiming.AnimationTime` instead of `RealTime` for visuals in the game world.
* Prototype validation now reports prototypes that fail to be read e.g. because a required data-field is missing. These errors were being silently discarded.
* Fix a crash when opening multiple popout windows at once.
* ClientGameStateManager will now drop predicted deletions if they occur while an entity is detached to nullspace due to PVS.
* Fixed grids being created / split constantly when placing bulk tiles.
* Fix boxed struct events raised through the directed `RaiseLocalEvent(EntityUid, object)` causing memory corruption.
* Fix replay entities being map-init on the client, causing playback differences.
* From the game state change the game should be significantly more resilient to packet loss.

### Other

* Test pairs now also fail on errors logged while starting up.
* `replay.replay_tick_batchSize` (default 1MB) is now set to 16MB to further increase compression of replays.

### Internal

* Entity prototypes now cache data needed for spawning, making it faster.
* Bumped the string interning limit for prototypes significantly, reducing memory usage for prototypes.
* Optimize occluder transforms in rendering.
* Updated Lidgren to 49df30772596602127f7d806809e3170042d85e4


## 298.0.0

### Breaking changes

* Entities no longer directly store their EventTables for the EventBus and they are stored as an archetype.
- All events are now also ordered with no additional cost.
- This may expose some ordering-specific behavior and require ordering subscriptions.
- Memory usage for entities is expected to drop by almost half.
* Physics fixtures no longer have a default unit-box and require a shape to be specified. The fixtures API will also convert any `PhysShapeAabb` passed in to a `PolygonShape`.

### New features

* EntityQueries now contain methods to ensure and remove components, using the faster TryComps of the queries.
* Added Reanchoring field to AnchorStateChangedEvent. Also added Reanchor arg to Unanchor if you are manually re-anchoring entities.
* Added client-side `ReenteredPvsEvent` raised directed on entities after they re-enter PVS.

### Bugfixes

* Fix appearance updates that were pending when an entity left PVS never running after it re-entered.
* Fix input exceptions on replays.
* Fix replay errors due to entity re-entry on checkpoints when scrubbing.
* Fix chunk entity bugs around networked states.
* Avoid unnecessarily updating physics broadphase twice on entity spawning in most instances.

### Other

* ContainerSystem.CleanContainer now skips deleting entities during state application.
* Marginally speedup eventbus subscriptions by using the concrete implementation and not interface.

### Internal

* Avoid cloning appearance data on client appearance state if it's unchanged.
* Made RaiseCompEvent 2x faster. This is primarily used internally for component state subscriptions.
* `TransformComponent.Children` exposes a shared empty set across instances and only allocates when children are added, saving memory.
* Significantly optimize fixture initialization for entities.
* EventBus subscription raises now use arrays and not FrozenDictionary internally for better performance.


## 297.0.0

### Breaking changes

* Client integration tests no longer preload RSIs / sprites and have to be opted into with PreloadClientResources / PreloadResources. Textures are already not preloaded.
* ComponentShutdown event is now raised by-ref and includes the entity's lifestage.
* Removed the redundant MathHelpers that double MathF / Math constants (Pi and E).

### Bugfixes

* Joints now reference the same object on both entities and removed the redundant error log.

### Other

* Duplicate subscription errors now tell you the first subscriber's system type.

### Internal

* Refactor PoolManager to avoid polluting future tests on test failure.
* Slightly tweak enum matching for tryloosegettype to be more consistent.


## 296.0.0

### Breaking changes

* Robust.Packaging console logging now has a minimum level of Debug and drops logs below the specified level.
* Fixed adding to lists with partial prototypes adding the elements in reverse order. Before this change, clearing a list and adding [4, 5, 6] to it would result in [6, 5, 4]. Now it correctly results in [4, 5, 6]. If you were accounting for this in your partial YML, you will need to fix your existing sequences to be in the expected order.
* Fixed mixed sequence-value pairs in partial prototypes not being read correctly. If both are values, as in they have no dashes and no square brackets, the partial value will replace the original value. If both are sequences, they will be combined together, optionally clearing if the !Clear tag is present in the partial. If one is a sequence, and another is a value, both are treated as sequences, and a !Clear present on the partial's value will clear the original's sequence. This affects partial prototype parent changes. If your game gets stuck loading, check that your partial prototype YML is not adding the same parent twice, for example by not !Clear-ing the parent field first, with parent: !Clear Parent1 or parent: !Clear [ Parent1, Parent2 ]. For more detail, see https://docs.spacestation14.com/en/robust-toolbox/partial-prototypes.html
* InitialCapacity has been removed from ComponentTreeSystem.
* EnteredTree and ExitedTree now have [MustCallBase] as they require cleanup. To fix it add base.OnEnteredTree / base.OnExitedTree to your control overrides.
* Analyzer categories were standardized under DiagnosticCategories.

### New features

* Added an error for duplicate parent IDs.
* Make yaml linter errors more descriptive with kind and ID.
* IClydeWindow.Maximize exists to maximize the game window.

### Other

* Reduce the default DynamicTree capacities to 16 to potentially reduce unnecessary memory overhead for small grids / maps.

### Internal

* Reduce memory usage of MappedStringDict.


## 295.0.3

### Breaking changes

* Fixed adding to lists with partial prototypes adding the elements in reverse order. Before this change, clearing a list and adding [4, 5, 6] to it would result in [6, 5, 4]. Now it correctly results in [4, 5, 6]. If you were accounting for this in your partial YML, you will need to fix your existing sequences to be in the expected order.
* Fixed mixed sequence-value pairs in partial prototypes not being read correctly. If both are values, as in they have no dashes and no square brackets, the partial value will replace the original value. If both are sequences, they will be combined together, optionally clearing if the !Clear tag is present in the partial. If one is a sequence, and another is a value, both are treated as sequences, and a !Clear present on the partial's value will clear the original's sequence. This affects partial prototype parent changes. If your game gets stuck loading, check that your partial prototype YML is not adding the same parent twice, for example by not !Clear-ing the parent field first, with parent: !Clear Parent1 or parent: !Clear [ Parent1, Parent2 ]. For more detail, see https://docs.spacestation14.com/en/robust-toolbox/partial-prototypes.html

### New features

* Added a new !Partial:N tag for defining partials outside the explicitly marked partial files and partial directories.
* !PartialOnly now also optionally accepts a number in the format !PartialOnly:N, which works the same way as the new !Partial:N tag. If N isn't defined, !PartialOnly works the same way as before.

### Bugfixes

* Fixed a race condition in parallel prototype loading that could corrupt the prototype variant collection and throw an `ArgumentNullException` when freezing prototype kinds.
* Fixed a prototype losing its inherited data when a partial prototype changes its `parent:`.
* Fixed partials not working with component registries defined inside components, or top-level on non-entity prototypes.


## 295.0.0

### Breaking changes

* NetSerializer is now referenced through the `SpaceWizards.NetSerializer` NuGet package instead of the `NetSerializer` git submodule. The assembly is now named `SpaceWizards.NetSerializer` instead of `Robust.NetSerializer`, the `NetSerializer` namespace is unchanged. Anything that references the old project or loads the old assembly by name needs updating.
* The `NetSerializer` submodule has been removed. Run `git submodule deinit -f NetSerializer` (or re-clone) after updating. Projects that referenced `RobustToolbox/NetSerializer/NetSerializer/NetSerializer.csproj` must remove that reference. In particular, `SpaceStation14.slnx` must have its `/RobustToolbox/NetSerializer/` folder and project entry removed, or the solution will point at a missing project.

### Bugfixes

* Fix Windows Robust.Packaging not using correct path separators for zip archives.

### Internal

* NetSerializer is now versioned and published independently (`SpaceWizards.NetSerializer` 1.0.0 on NuGet, from `space-wizards/SpaceWizards.NetSerializer`), and is restored through `Directory.Packages.props`.


## 294.0.1

### New features

* build.* CVars now include source information.

### Bugfixes

* The server now processes non-predicted client network events from the same tick in the order they were received, instead of arbitrarily.
* Fix model transforms not being reset fully in RenderInRenderTarget.
* Fix the debug connection screen throwing if the connect button is hit twice.


## 294.0.0

### Breaking changes

- `MarkupDrawingContext.Tags` are now a `List<IMarkupTagHandler>` instead of `List<IMarkupTag>`, as `IMarkupTag` is obsolete.

### New features

- `MarkupDrawingContext` now provides a `TryGetStyleProperty{T}` method and a `MarkupDrawingContext(Control? owner, int capacity = 0)` constructor, which exposes `Control.TryGetStyleProperty{T}` to rich text markup tags. This lets you write tags that can read style properties set on their parents via stylesheets, just like any Control could.

### Bugfixes

* The default AnchorEntity method now snaps to tile center again.
* Fixed the `MapId` overloads of `RayCastSystem.CastRay`, `CastRayClosest` and `CastShape` missing entities parented directly to a map, i.e. anything off-grid.
* Fixed the `MapId` overloads of `RayCastSystem.CastRayClosest` and `CastShape` returning a grid-local hit point when a hit on a grid replaced a farther hit already found on the map or another grid.

### Other

- `MarkupDrawingContext` constructors without an `owner` parameter are now obsolete (use the new variants that take a `Control owner` parameter).


## 293.0.1

### Breaking changes

* ImageSharp's dynamic/automatic decoder detection code (used in Image.Load()) no longer includes TIFF (due to security vulnerabilities)


## 293.0.0

### Breaking changes
* Transform lerping rework from the previous release (292.0.0) has been reverted due to unforseen bugs. As a short summary, this should have the following impact: The lerping-related fields in TransformComponent (`NextPosition`, `NextRotation `, `PrevPosition `, `PrevRotation` , `ActivelyLerping` , `LastLerp` ) are back; The lerping-related cvars (`NetInterpMaxDistance`, `NetInterpMinDistance`, `NetInterpCorrectionHalfLife`, `NetInterpCorrectionMinTranslation`, `NetInterpCorrectionMinRotation`) and the `RenderTransform` struct are gone; The related functions in TransformSystem (i.e `ActivateLerp` , `GetRender...`, etc) have been removed.

### Other

* `SpawnEntity` and the `EntityCoordinates` version of `SpawnEntities` have been marked as obsolete.


## 292.0.0

### Breaking changes

* `BoundUserInterfaceMessageAttempt` is now a by-ref struct. It can no longer be assigned to `CancellableEntityEventArgs`.
* TransformComponent.Anchored setter is now removed. All anchoring is done via TransformSystem.TryAnchor / TransformSystem.AnchorEntity.
* ReAnchorEvent has been removed for grid splitting and now normal unanchor / anchor events are raised.
* Transform lerping has been reworked to handle dropped ticks and position corrections in cases of mispredicts.
  It will also no longer raise MoveEvent on FrameUpdates as the TransformComponent fields will reflect the simulation data.
  To get the render position on client use the equivalent Render methods e.g. GetRenderWorldPosition. This will have any relevant corrections or lerping applied.
  Any teleports should call SnapRenderTransform to ensure lerping isn't run in scenarios where it is unwanted.

### New features

* Added SpriteComponent.LayerData for read-only list access to layers.
* Persist the entity spawn menu placement mode in a CVar.
* Added GetIntersectingTrees to ComponentTreeSystem for an allocation-free way to get the relevant trees.
* Expose IClyde.MouseMove as an event for when the mouse is moved.

### Bugfixes

* Rollback the LastModifiedTick for components when re-running state handling on the client.
* Fix `display.compat` and `display.angle` being set to true at the same time crashing the game.
* Fix the client sometimes not re-applying container states correctly when using `EnsureEntity`.
* Added some PendingAck locks to fix some race conditions around client connection state and PvsSystem Acks.

### Internal

* Removed internal parallel solving for islands to simplify physics code and significantly reduce allocations. Now all islands will be solved in parallel regardless of size.
* Fix BroadphaseContactJob allocations.


## 291.0.0

### Breaking changes

* Ignore ctrl + alt key bindings while AltGr is held.
* Serialize PVS states asynchronously.

### Bugfixes

* Fix more instances of stale fixture proxies being erroneously cleared on the wrong tree.

### Internal

* Remove global container subscription to entity initialization.


## 290.0.0

### Breaking changes

* Add missing proxies for predicted spawn methods.
* Rename SetFallbackCluture to SetFallbackCulture

### New features

* `Control.Restyle` has been made public for manually restyling controls on edge cases.
* `EntityManager.PredictedSpawn(string?,ComponentRegistry?,bool)`, `EntityManager.PredictedSpawn(string?,MapCoordinates,ComponentRegistry?,Angle)`, `EntityManager.PredictedSpawnAtPosition(string?,EntityCoordinates,Angle,ComponentRegistry?)`, and `EntityManager.PredictedSpawnInContainerOrDrop(string?,EntityUid,string,out bool,TransformComponent?,ContainerManagerComponent?,ComponentRegistry?)` now all have proxies for EntitySystems.

### Bugfixes

* Make OutputPanel orphan controls when modifying messages.
* Don't invoke OnTextChanged when scrolling through commands.
* Dirty BodyType on SetBodyType for physics.
* Fix some PVS scenarios with physics dying.

### Other

* Rate-limited full game state requests.
* Allow prototype uploads to pass unknown fields to server.


## 289.0.2

### Bugfixes

* Fixed a partial prototype exception message mentioning the wrong tag to use to combine data at a specific index on a sequence. The correct one is !CombineIndex:0 for example.
* Fixed components with delta states causing a serializer error if they contain an automatically networked field of an abstract type. This fixes usages of SoundSpecifier, for example.
* Fixed an exception caused by inheriting an entity that has had a component removed by a partial prototype without removing the component data.

## 289.0.1

### Breaking changes

* Using partial prototypes, use the tag !CombineIndex to combine a node in a sequence. This fixes a bug where modifying sequences (lists) in partial prototypes was buggy and inconsistent. If you are adding to a sequence or removing from it you don't need to change anything. If you were trying to modify existing sequence elements, you will need to replace - "a": 1 with - !CombineIndex:0 "a": 1 for example.

### New features

* Toolshed now supports parsing array and list arguments.
* Toolshed commands can now use CommandDescriptionAttribute and CommandHelpAttribute to define default description and help strings. Localized strings will still take priority, and if neither is defined, the raw localization string is returned, same as before.

### Bugfixes

* Fixed partial component additions and removals being inconsistent and sometimes overwriting components.
* Fixed partial prototypes not being able to modify existing sequence indexes. Use !CombineIndex:0 to modify the first element of a list, for example.
* Fixed the game not loading if you partially load a non-partial prototype.
* Fixed the YML linter not working with partial prototypes, and added a partialNoOriginalError parameter to ValidateDirectory that when set to true will error when a non !PartialOnly partial prototype is found without an original to reference. This is set to false by default. This can be useful if you are not mixing partials and non-partials in the same directory.
* Fixed not copying the original YML that is kept in PartialOriginals, resulting in duplicated data after applying partials.
* Fixed YML hot reload not working with prototype partials.
* Fixed inconsistent partial ordering if the same prototype is modified more than once in the same directory. Now it is ordered by the file path's name.

### Internal

* TransformComponent now uses delta states, reducing bandwidth usage.
* Debug asserts in EntityManager.Dirty calls now check Component.Networked instead of checking for NetworkedComponentAttribute, reducing heap allocations on Debug.
* Added per-step verbose logging for prototype partials that logs every step of applying a partial prototype, if PrototypeManager's sawmill is set to show verbose logs.


## 289.0.0

### Breaking changes

* PrototypeIdSerializers and prototype ID validation attributes have been removed in lieu of directly using `ProtoId<T>`.

### New features

* `TextEdit.GetLineCount` is now public. Also the `TextEdit` control now has a `MaxLines` property that limits the ammount of newlines you can place
* `IRobustRandom` can now make random longs with `NextLong`.
* `AppearanceChangeEvent` now has a `TryGetData` function that checks the type of the data at a given key.
* Add SCREEN_UV property to shaders for post-shader usage. It returns the texture's UV in relation to the SCREEN_TEXTURE.
* Draw state is now reset after every overlay.
* Allow CompletionHelper entries to be clicked.
* Partial prototypes have been added that allow specifying prototype entry removals.
* Automatically generate prototype variants at runtime.
* PrototypeTypeParser now returns its results sorted.
* Add API for getting the current and main IClydeMonitors.

### Bugfixes

* Update CompletionHelper entries on text changed rather than key events.
* Potentially fix steam overlay leaking memory when secondary windows are open.
* Fix StyleBoxTexture potentially using negative bounds.

### Other

* Render handle shaders and transforms are reset after every overlay call.

### Internal

* Move component interning to ComponentRegistrySerializer.
* Manually read parent nodes rather than using SerializationManager.
* Optimise EventBus dispatch with versions and directly using components.
* Disable analysis of generated code.


## 288.1.0

### New features

* `LayerSetShader` now supports setting shaders to `null` when using an `object` layer key.
* Reject nullable parameters for entity event subscription generation.
* Add physics queries EntityLookupSystem and obsolete the old sharedphysicssystem ones.

### Bugfixes

* Fix close button not working on DefaultWindow.
* Revert sRGB framebuffer change due to causing more issues.
* Fix potential deadlock on nvidia/wayland.
* Fix inconsistent bug with state handling caused by chunk entity changes / ac13da4328c0305f3284f4770004c67bc03b9bbe


## 288.0.1

### Bugfixes

* Fix server and client getstate not being aligned for ComponentNetworkGenerator.
* Fix components removed on entity deserializer not flagging the entity as dirty.


## 288.0.0

### Breaking changes

* `ReplayData` no longer exposes the `States`/`Messages` lists; use `Count`, `GetState(index)` and `GetMessages(index)` instead. Replay history is now provided lazily through the new `IReplayDataProvider` interface, and `IReplayLoadManager.GenerateCheckpointsAsync` is no longer part of the public API.
* GridFixtureSystem now updates the grid origin for split grids to re-centre them.
* Batch font outline drawing with new API methods.
* SharedMapSystem enumerators can now use struct foreach loops instead of .MoveNext calls and obsoleted the other ones.

### New features

* Added IAudioManager.ConvertAudioDeviceNameForDisplay helper method for decoding OpenAL device names into a more human-readable format.
* The replay client now streams replay history from disk instead of keeping the entire deserialized replay resident in RAM, both while loading (history is streamed block-by-block through checkpoint generation) and during playback (data blocks are lazily re-read through a small LRU window, configurable via the `replay.loaded_block_window` cvar). Measured on an 861 MB, 1h38m replay this halves load time and cuts peak memory from ~22 GB to ~12 GB.
* Added WithCompOrNull helper methods to EntitySystems.
* Fix deletion rectangle rotation
* Added CVar to mute on unfocus.

### Bugfixes

* Failed runtime prototype uploads are now dropped.
* Fix spawn tiles window UIBox2 errors.
* Release all keybinds when window loses focus.
* Fix chunt pausing not aligning with the attached root pausing.

### Internal

* ISimulation no longer has SpawnEntity methods, resolve IEntityManager and call the spawn methods directly instead.
* Run GenerateClient and GenerateServer in parallel.


## 287.0.0

### Breaking changes

* OccluderComponent now supports convex polygons and no longer uses a bounding box. These use the same limitations as convex hulls for physics (no more than 8 points).
* Update Yamldotnet to 18.1.0
* EntityPrototype components are now interned and shared. Any components that have the same datafield data are now shared when stored on PrototypeManager, saving significant amounts of memory.
* RSIStates now store AtlasTexture and not Texture, speeding up RSI rendering by directly passing it through.
* Reverted BUI state queueing.

### New features

* Added a field to `ComponentNetworkGenerator` to exclude components from replays.
* Added support for before and after subscriptions for the new `[SubscribeLocalEvent]` and related attributes.

### Bugfixes

* Make DefaultWindow call base.FrameUpdate to support animations.
* Fix Discord RPC playtime resetting on join.
* Fix some WordWrap bugs.

### Other

* Change `OccluderComponent` access to `ReadExecute`.
* Components that are being removed are no longer serialized.
* Added test workflows for the template repos.

### Internal

* Rewrite ReflectionManager for performance reasons.
* Made many optimizations to GameStates, componentregistryserializer, IoC dependencies, and collection serializers.
* Remove redundant MsgEntity properties.
* Cached texture UVs for rendering atlas textures.
* Pool sprite post-shader render targets in Clyde.


## 286.0.0

### Breaking changes

* Box2 and Box2Rotated now validate their inputs and no longer accepts negative sizes.
* Multiple PostShaders are now supported for SpriteComponent. The rendering paths for sprites also optionally take in post-shaders as well.

### New features

* `Thickness` is now serializable.
* Added support for text outlines in `Font`, `DrawingHandleScreen`, `Label`, `RichTextLabel`, and overlays.
* `IPrototypeManager `now has a new method, `TryGetEntityPrototypesByCategory `. It returns a set of serialized entity prototypes that form part of the given entity category
* Expose relative mouse mode for windows.

### Bugfixes

* Fix Box2.EnlargeAabb's top bounds check.
* Fix the NaN check for Box2.
* Fix MoveBuffer not dropping proxies that move across maps in some cases.
* Fix some serv5 edge cases.
* Fix RobustIntegrationTest not raising an OnConnecting event for dummy sessions.
* Fix server max player count on Discord RPC.

### Other

* Added Box2Rotated's Origin to its Hashcode.

### Internal

* Speedup many hotpaths on Box2 and Box2Rotated.
* Cleanup ContainerSystem internally.
* Standardize Roslyn analyzers and speed up some of them.
* Make ComponentTreeEntry faster with GetHashCode.
* Mark Direction extensions as Pure.


## 285.0.1

### Bugfixes

* Fix FreeBSD builds and align CI with packaged builds.
* Fix sRGB framebuffer for linux in GLES compatibility mode.


## 285.0.0

### Breaking changes

- XamlX has been upgraded, and has a new style class syntax.
  The syntax for multiple style classes has changed from:
  ```xaml
  <Control.StyleClasses>
    <system:String>Hello</system:String>
    <system:String>World</system:String>
  </Control.StyleClasses>
  ```
  to
  ```xaml
  <Control StyleClasses="Hello World" />
  ```

- Setting `StyleClasses` in XAML now overrides all of the style classes with the provided list, instead of concatenating the given style class with any existing style classes.
  The stock Button controls have modified setters to provide compatibility with older stylesheets, but user-defined controls may need to watch out for this.

### New features

* Add chunk-based entity support to PVS. The API is accessed via ChunkEntitySystem. This can be used instead of manually handling streaming chunk-based data.
* Allow passing a reason to the shutdown command.
* Exposed CVar for AL's doppler factor.

### Bugfixes

* Fix last state passed in for EnsureClientBui on UI system.


## 284.0.0

### New features

* Serializers can now take [Dependency] fields.
* Added a SplitCenterChangingEventArgs to SplitContainer for when it's being moved around.
* Added a LightLevelSystem to measure how lit-up entities are.

### Bugfixes

* Fix PredictedQueueDel not rolling back properly on the client.
* Fix sprites jittering on grids due to matrix imprecision.

### Other

* EntityManager.IsDefault now fast-paths with direct datafield equality methods
* Updated Lidgren to f7ecb5aa384013d920f7925340cc4608ed156e83

### Internal

* Added profiling zones to the physics update, splitting it into broadphase, collision, solver (island build/solve) and per-controller pre/post-solve phases.
* Added profiling zones splitting entity rendering into sprite gathering and drawing.
* Cache component net IDs and component changes in ClientGameStateManager.
* Optimise entities being detached + re-inserted during PVS.
* Moved the release build to the end of the content test action so tests are still run in debug.


## 283.1.0

### New features

* The `Color` API now includes a `bool TryFromHex(ReadOnlySpan<char> hexColor, out Color color)` signature for returning a `bool` and `out Color` instead of a `Color?`.

### Other

* The `Color` API is now better documented.


## 283.0.0

### Breaking changes

* The CompNetworkGenerator now .Clears and .Adds for collections where possible on the client.
* Defer UI state application until the Update loop.
* Expose the file name for selected file in dialog.
* Removed unused GridEventHandler.

### New features

* Added a NetMessage.EstimateBufferSize() to provide an estimate of the initialCapacity required for NetMessages. This will make NetMessage take an existing adequately sized pooled buffer for your message. This is opt-in and will default to the old 4-byte size if not specified.
* Add AudioParams.AddVariation.
* Made AudioAuxiliaryComponent public.
* Added API for OwnedTexture to load a texture without caching it.
* Make TableContainer virtual and public.
* Try to make connection failure message more useful by not defaulting to the first message (on IPV4 or IPV6).
* Add methods for generating Color palettes.
* Expose FovRenderTarget for the viewport.
* Add TryComp(EntityUid, Type, IComponent?) proxy methods to EntitySystem.

### Bugfixes

* Static + StaticSundries will now also be considered for grid-traversal when a grid moves over these entities.
* Fix field deltas not supporting 1-field states.
* Fix interface cast in serialization generator.
* Dispose PVS session states on disconnect.
* Fix BaseWindow jittering on resize.

### Internal

* Improve clean and incremental build times around serialization generators.
* Cleanup engine warnings around transform handling.
* Made several internal performance improvements on debug and release.


## 282.0.0

### Breaking changes

* Serv5 has been merged, re-doing the internals of DataDefinition serialization.
  * It can now write into readonly fields.
  * DataFields defined on objects that don't have DataDefinitions will cause errors in the analyzer and require the attribute.
  * Value types will now be copied directly where possible rather than round-tripping through TryCustomCopy if no custom serializer is specified.
  * It no longer uses as many expression trees so more tests should be able to run concurrently


## 281.0.0

### Breaking changes

* Updated Lidgren.Network to `04678d057cc503f14f49801a725e61cfe27790a0` with additional fixes around MTU handling, NAT handling, and malformed packets.

### New features

* Exposed new Lidgren properties/CVARs for the above-mentioned fixes and previous updates around rate-limit settings.

### Bugfixes

* Fixed `EntitySystemSubscriptionsGenerator` not targeting server-side `SubscribeLocalEvent`/`SubscribeNetworkEvent` attributes.


## 280.0.1

### Bugfixes

* Fix DynamicTree.Clear not removing node references.
* Reverted validation for `UiBox2i` `ctor`s as it was causing regressions in debug UIs.
* Fix command completions not being ordered. The list will still populate by any commands that contain the supplied arg.
* Lidgren rate-limit settings were tweaked to make it less likely that players will unintentionally trigger it

### Other

* `EyeComponent.DrawLight` is now serialized.


## 280.0.0

### Breaking changes

* Validate UIBox2i inputs
* IMapManager has been completely nuked from the codebase. Almost all of its content-facing functionality was ported to `SharedMapSystem` in https://github.com/space-wizards/RobustToolbox/pull/6579 beforehand.

### New features

* Lidgren now rate-limits logging. You can control this via the `net.lidgren_log_rate_...` CVars.

### Bugfixes

* Fixed Lidgren.ChatClient/ChatServer not building properly.
* Fixed multiple sources of memory exhaustion/DOS attack surfaces in Lidgren.


## 279.0.1

### Bugfixes

* Fix SubscribeLocalEvent name and added `MeansImplicitUse` attribute to the sourcegenned eventbus methods.


## 279.0.0

### Breaking changes

* Validate Box2i inputs to ensure no negative-sized boxes.
* Removed QuadTree due to lack of maintenance, test coverage, and usage.
* Partivally reverted the additional mouse cursors on button hovers.
* Changed SpawnAtPosition EntityCoordinates overload to use the attached entity's rotation, and also added a rotation override argument.
* Reduced the default ReallyBeIdle tick count from 25 to 5.

### New features

* Added DictionaryEquals helper method to compare elements to determine if 2 dictionaries are identical.
* Tracy integration is now supported for profiling.
* SubscribeLocalEvent and SubscribeNetworkEvent can now be replaced with the similarly named attributes on methods.
* Adds `AttachedAudioDespawnedEvent`, which is raised against the parent of a despawning `AudioComponent`.
* Added a DictionaryEquals extension method to check equality between two dictionaries.
* Added support for uploading .ftl files. Format is: /<your-uploaded-folder>/<language-code>.ftl - Example: /TestUpload/en-US.ftl , you can have multiple files, so long they are on different subfolders, they will all be loaded.

### Bugfixes

* Fix IsHardCollidable mask check.
* Fix Robust.Benchmarks not compiling in some instances.
* Fix ApplyLinearImpulse not correctly using world-space.
* Fix OnClientRequestFull throwing an error when logging deleted entities.

### Internal

* Unnecessary prototypemanager dependencies were removed from engine systems.
* Added a 30m timeout to engine test workflows.
* Cleaned up ContainerSystems and PlayerManagers code-files.


## 278.0.0

### Breaking changes

* Remove the duplicate serialization copy of components kept on ComponentRegistryEntry; now it only stores the deserialized component. To get the raw MappingDataNode for EntityPrototypes use PrototypeManager. This is expected to significantly reduce memory usage.
* Obsolete LocalRotation in favor of the system method. The angle is now also normalized to 2PI and no longer grows indefinitely.
* Obsoleted IMapManager methods in lieu of SharedMapSystem.

### New features

* Add a `OnlyRotation` property to MoveEvent where the EntityCoordinates remain the same.
* ValueList now implements IList and not just IEnumerable.
* Add a BoundUserInterfaceMessageReceivedEvent that will be raised whenever a BoundUserInterfaceMessage is received regardless of validation.
* Added `IsHardCollidable` to `SharedPhysicsSystem`.
* Added `GetFilledTileCount` to `SharedMapSystem`.
* Changed the cursors on interactive controls.
* Added new `StyleProperty` `track` to `ScrollBar` that takes a `StyleBox` and displays it as a backing track for the whole height of the `ScrollBar`.
* Scroll Lock is now a bindable key.
* The obsoleted TryIndex methods on PrototypeManager have now been removed.
* Add batched Box2 / Box2Rotated drawing methods to Clyde WorldHandle.
* Completion filter now works by Contains instead of StartsWith
* Add SwitchAudioDevice API to AudioManager.
* Added a PhysicsBodyStatusChangedEvent (self-descriptive).
* Allow enumeration on EntityQuery.

### Bugfixes

* Fix ValueList TryPop not clearing element references.
* Fix ValueList Peek always throwing by referencing the wrong index.
* Windows will stay at relative position not absolute pixel position on window resize.
* Fixed override properties in `WrapContainer` not actually overriding the Style Properties.
* Fixed `BoxContainer`'s `SeparationOverride` not overriding the Style Properties.
* Fixed `SeparationOverride` not invalidating measure.
* Fixed swapped parameters in `MapManager`'s `FindGridsIntersecting` methods.
* Fix DataRecord serialization.

### Other

* Optimise Direction and DirectionFlag methods.
* Added Pure attributes to the `EntityLookup` bounds methods.
* Improved performance of collision filter test.
* Removed an outdated xmldoc comment regarding dependency injection.
* Audio resources now use `AsSpan` when checking signatures.

### Internal

* Reduce TryParseEnum string allocations.
* Reduce TryRelativeTo string allocations.
* Reduce OpenGL logging string allocations on debug for the client.
* Optimise sprite sorting slightly.
* Simplify and optimise Box2.Contains(Vector2)
* Optimise ComponentRegistry deserialization slightly.
* Optimise Box2Rotated.TransformBox slightly.
* Added several test helpers to avoid boilerplate in integration tests around client connection / disconnection.
* Simplifed AccessAnalyzer check to speed it up.

## 277.2.1

### Bugfixes

* Fixed a bug in Lidgren.Network HandleReleasedFragment that could cause out of memory errors.


## 277.2.0

### New features

* Local and guest trust scores are now assigned via the `auth.localtrust` and `auth.guesttrust` CVars.

### Bugfixes

* Fixed exceptions related to WebSocket transfer system.


## 277.1.0

### New features

* Console commands can now be "hidden" by prefixing them with `_`.
* Add `ESCAPE()` and `ESCAPE-PARAM()` localization functions, for escaping text for markup formatting.
* The `[cmdlink /]` tag can now have a tooltip specified with the optional "title" attribute.
* Added `CommandParsing.EscapeCommand()` for *formatting* command strings easily.
* Added `IUserInterfaceManager.GetRootForMouse()`.
* Added `Popup.OpenAtCursor()`.
* Added `FormattedStringBuilder` for safely constructing markup with code.
* Added `VBox` and `HBox` convenience types for more concisely construct `BoxContainer`s.
* Added `IsLocal` to `NetUserData`.
* Add `SharedMapSystem.GetFilledTileCount()`
* Add a `track` style property for scroll bars.
* Added `ScrollLock` key.

### Bugfixes

* Fixes override properties in `WrapContainer` not being respected properly.
* Fix `BoxContainer.SeparationOverride` not being respected properly and not invalidating layout.
* Fixed swapped arguments being passed through in various `FindGridsIntersecting` overloads.
* Fixed a doc comment in `LocalizationManager`.

### Other

* Add Pure attributes to the EntityLookup bounds methods
* Bump `Robust.Natives` to `0.2.5`.
* Minor performance improvement in `IsHardCollidable()`.
* Remove an outdated paragraph from `[DependencyAttribute]` documentation related to `readonly` fields.
* More stock controls use alternative cursor shapes where appropriate.
* Minor performance improvement to audio loading.

### Internal

* Added `.lscache` to `.gitignore`.


## 277.0.0

### New features

* Statics on interfaces, and other cases of `static abstract` methods and properties, are now allowed by the sandbox.
* `INumber<T>` and all associated types in `System.Numerics` are now allowed by the sandbox.
* `BigInteger` is now allowed by the sandbox.
* `ISpanFormattable` and `IUtf8SpanFormattable` are now allowed by the sandbox.
* `IParsable`, `ISpanParsable`, and `IUtf8SpanParsable` are now allowed by the sandbox.
* Added `MarkupNode.IsPlainText` helper property.
* Added an analyzer to detect and warn about `[Dependency]` fields with nullable types. These have never done anything special and are programming error.
* Added a `[Dependency]` source generator. This should reduce runtime codegen overhead amount and reduce reflection use.
  * Existing code using dependency fields should be updated to be `partial` and not use `readonly`. Analyzers and code fixers exist for this. It is not yet an error, but will become one in the future.
* `IEntityManager` has a new family of 1-4 component methods for working with *singleton entities*, entities which only
  one instance of exists at a time for state management. Consult `IEntityManager.Single.cs` and the documentation for
  details.
* `INetManager` receive bandwidth stats are now tracked on release builds.
* OpenAL is now configured for HRTF support. This should make positional audio sound better on headphones.
* More fields on `AudioComponent` are now accessible to be modified by user code, in case you replace the built-in occlusion code or similar.
* Added `IDependencyCollection.Create()` and `.CreateFrom()`.
* Added a system for explicitly unloading `IResourceCache` resources. Use with care!
* `System.Numerics.Tensors.TensorPrimitives` is now available to sandbox.
* A new analyzer prevents `[Virtual]` from being used on `static`, `sealed` or `abstract` types.

### Bugfixes

* `ComponentNetworkGenerator` received some internal refactoring, and should now work on `internal` types.
* Matrix and shader state are now automatically cleaned up after each overlay draw.
* Fixed `ScrollContainer` not arranging child elements correctly, causing buggy behavior with `RichTextLabel` and other controls.
* Fix Happy Eyeballs HTTP connections being left alive in some cases.
* Fixed some doc comments.
* Fix VRAM leak related to grid chunk edges.

### Other

* Game server now informs the auth server of its address when confirming client connections.
* CEF for `Robust.Client.WebView` has been updated to version 147.

### Internal

* More warning fixes.


## 276.0.0

### Breaking changes

* Obsolete methods in `MapGridComponent` have been fully removed. Use the corresponding `MapSystem` API methods instead.

### Bugfixes

* Fixed `EntitySystem` dependencies throwing an exception when opening a BUI.
* Fixed some cross-grid collisions being ignored.
* Tagged more auto-generated code with `[RobustAutoGenerated]`.
* `SharedTransformSystem.SetCoordinates` no longer causes a grid traversal check, which was causing unexpected parenting.
* Fixed `ComponentNetworkGenerator` generating invalid code for nullable `IRobustCloneable` field deltas.
* `TryGetEntitySystem` and `GetEntitySystemOrNull` no longer throw an exception if `EntitySystemManager` is uninitialized.
* Fixed several more sources of netencryption exceptions.

### Other

* `TestPair`s with multiple failed assertions now report all failures instead of saying to consult the server logs.


## 275.2.0

### Bugfixes

* Fixed clients being unable to connect to dev servers.


## 275.1.0

### Bugfixes

* Fixed a DoS exploit related to decrypting network packets.


## 275.0.0

### Breaking changes

* Removed some obsolete code that has been marked as obsolete for over 2 years.
  * Several methods were removed from `PvsOverrideSystem` and `ContainerManagerComponent`.
  * `TimerComponent` has been completely removed.

### New features

* Added `StringReader` and `StringWriter` to the sandbox whitelist.
* Added `IEmitter`, `Emitter`, and `EmitterSettings` from `YamlDotNet` to the sandbox whitelist.

### Bugfixes

* Fixed hiding scrollbars preventing manual scrolling, but better.


## 274.0.1

### Bugfixes

- Fixed hiding the scrollbar preventing manual scrolling
- Fixed wrong behavior in `HScrollBarHidden` getter

### Other

- Add documentation for analyzer attributes

## 274.0.0

### Breaking changes

- ITestPair.Init() now requires a TextWriter be provided to write its gravestone to.
  This gravestone is where TestPair test history is now written to.
- ITestPair.AddToHistory() must be used to add tests to the test history.
- Test history is now stored in ITestPair.ExtendedTestHistory.
- Engine and content tests relying on TestPair using NUnit will now automatically
  output gravestone files for test history. You should set the working directory for tests if you wish to
  use these artifacts.
- Using test pairs outside of a test environment without providing an `ITestContextLike` implementor will
  now crash due to the lack of a running NUnit test. Use an `ExternalTestContext` for this use case.
- Test logs no longer contain TestPair history.
- Test history now includes the GC total memory usage at time of AddToHistory() call. This is typically while the test
  is obtaining a pair.
- ITestPair is now `[NotContentImplementable]` and future additions to the interface will not be considered breaking.
- Erroneous logs in tests are now allowed to occur more than once, and assert a failure at the end of the test while doing pair cleanup instead of during it.
- `Prototype<T>`, a precursor to `ProtoId<T>` used by toolshed, has been removed.

### New features

- TestPairs now automatically log their test history to a gravestone file.
- The visibility of `ScrollContainer` scrollbars can now controlled by the `VScrollBarHidden` and `HScrollBarHidden` properties.
- Improved error message when failing to create a cursor.
- Improved error logging for exceptions raised while applying entity states in `ClientGameStateManager`.

### Bugfixes

- Toolshed commands trying to complete `EntProtoId` fields now actually return completion results.
- UI styling and update limits are now disabled in testing through the `ui.obey_update_limits` cvar. This cvar is only
  functional in debug builds of engine.


## 273.0.0

### Breaking changes

* `RemoveJoint(uid, id)` now accepts an optional recursive argument, which is true by default. This recursive argument controls whether or not relayed joints attached to the uid are also removed. Code that relies on relayed joints not being deleted should set the recursive argument to false.

### New features

* If a sandbox error is caused by a compiler-generated method, the engine will now attempt to point out which using code is responsible.
* Added `OrderedDictionary<TKey, TValue>` and `System.StringComparer` to the sandbox whitelist.
* Added more overloads to `MapLoaderSystem` taking `TextReader`/`TextWriter` where appropriate.
* The tooltip when hovering an entry in the entity spawn panel now contains the entity's protoid as well as its description.
* Added more info to the exception thrown when failing to validate a static `ProtoId` field in a generic class.
* `EntityQuery`s can now be injected as dependencies using the `[Dependency]` attribute.
* BUIs can now inject systems (and `EntityQuery`s) as dependencies.
* Added `[Animatable]` to `SharedPointlightComponent.Offset`.
* Added `[AlwaysPushInheritance]` to `UserInterfaceComponent.Interfaces`.
* Added an analyzer to raise a warning for instances where a proxy method available within a class is not used (for example, calling `EntityManager.TryGetComponent` within an `EntitySystem` instead of using `TryComp`). A code fixer is also provided that can automatically correct such instances.
* Added a new attribute `[ProxyFor]` which is used to mark a method as a proxy to a method in another class. The attribute has been applied to the methods in `EntitySystem.Proxy`.
* `RemoveComponentImmediate` now throws an `InvalidOperationException` when attempting to remove a component that is in the PreAdd stage.

### Bugfixes

* Rectangle delete no longer deletes child entities of Actors.
* Fixed `OSWindow` size on MacOS.
* Fixed a potential exception when calling `EnsureComp(ref Entity<T>)` with only an `EntityUid` when the component is present on the entity.
* Shader compilation is now wrapped in a try-catch block to prevent client crashes while developing shaders.
* Fixed incorrect `UIBox2i.Center` calculation.

### Other

* Public APIs involving `System.Random` have been obsoleted. Use `IRobustRandom`/`RobustRandom` and such instead.


## 272.0.0

### Breaking changes

* Reversed an undocumented breaking change from `v267.3.0`: entity spawning with a `MapCoordinates` now takes the rotation as relative to the map again instead of relative to the grid the entity was attached to.

### New features

* Added `ProfManager.Value` guard method.

### Bugfixes

* Fixed `ValidateMemberAnalyzer` taking a ridiculous amount of compile time.

### Other

* `ProfManager` is now initialized on the server.


## 271.2.0

### New features

* `IRobustSerializer` can now be configured to remove float NaN values when reading.
  * This is intended to blanket block cheat clients from sending NaN values in input commands they shouldn't.
  * To enable, set `IRobustSerializer.FloatFlags` from your content entrypoint.
  * If you do really want to send NaN values while using the above, you can use the new `UnsafeFloat`, `UnsafeHalf`, and `UnsafeDouble` types to indicate a field that is exempt.

### Other

* Improved some debug asserts related to contacts.

### Internal

* Warning cleanup.


## 271.1.0

### New features

* Added `AnimationStartedEvent` and `Control.AnimationStarted` events.

### Bugfixes

* Fixed the new transfer system not working.
* Fixed `NetManager` client state not getting reset properly when disconnected without call to `ClientDisconnect()`.

### Other

* The `launchauth` command now displays completions.


## 271.0.0

### Breaking changes

* Made types & methods related to `SharedNetworkResourceManager` internals `internal`.

### New features

* Added a new "high-bandwidth transfer" subsystem accessible via `ITransferManager`. Requires server-side setup with new CVars to get full benefit.
* Added `NetMessage.SequenceChannel`.
* Added `INetChannel.CanSendImmediately`.
* Added `[Animatable]` to some control properties.

### Bugfixes

* Localization string fixes that were causing warning spam.
* Fixed `MarkupNode.ToString()` not properly separating attributes with whitespace.
* Fixed `SpriteComponent.Layer` copy constructor not properly copying unshaded shaders.
* Fixed looped audio playback getting stuck in some cases by "exceeding" the length of the audio track.

### Other

* Resource uploads/downloads now use the new high-bandwidth transfer system.
* `DebugTools.AssertNotNull()` has been marked with `[NotNull]`, making C# nullable analysis recognize it.
* `SpriteView` updates its size when changing the set entity.
* Improved error message when directly referencing RT projects.
* Improve container remove assert message.
* `TabContainer` now wraps tabs if there are too many for the width of the control.
* The game now displays task bar progress when loading.
* Switched order of `TileChangedEvent` and `RegenerateCollision()` when setting tiles on grids, so the grid gets deleted *after* raising the event.
* Reverted change that made `SharedAudioSystem.Stop` not do nothing when the current tick has already been predicted.
* VV works with structs in components.
* Fixed `Robust.Benchmarks` failing to run due to project structure changes.
* Made component tree system more robust to errors to avoid entire game freezing.

### Internal

* Updated SDL3 to 3.4.0


## 270.1.0

### New features

* macOS: there is now tooling in place to build a content start binary to an app bundle in the development environment. This is a prerequisite for WebView support.
* Added override of `SharedPhysicsSystem.GetHardCollision` that takes a sole component.
* Added more parameters to `OutputPanel.AddMessage` & overloads.

### Other

* `ILocalizationManager.GetString` now logs a warning when failing to find a string. In cases where you expect this to happen use `TryGetString` instead.
* `run_server.bat` in published servers now `cd`s to the correct directory.
* `IRobustRandom.GetRandom()` is now obsolete. This API should've never existed.
* Started work on macOS support for WebView. This is not complete yet and will not work out of the box.
* Re-enable GPU compositing as the proper solution to the resizing bug has been found.
* `RichTextLabel.Text` sets all tags as allowed again, unlike `SetMessage()`.
* `EntProtoId<T>.TryGet` no longer throws if the prototype ID is invalid.


## 270.0.0

### Breaking changes

* Fixed `IClydeWindowInternal` erroneously being public.
* Added a new `[NotContentImplementable]` attribute and made many interfaces in the engine have it. This attribute marks that we may add members to these interfaces in the future, so content should not implement them.
* Removed unused `IRenderableComponent`, `IRand`, and `IPlayerInput` interfaces.

### New features

* Added `IsUiOpen` and `IsAnyUiOpen` to `SharedUserInterfaceSystem`. (was in previous engine release, missed in changelog)
* Added `game.time_scale` CVar.

### Bugfixes

* Fix a fake error being logged every time when setting the clipboard.
* Fixed audio loading by reverting dependency update to `VorbisPizza`.

### Other

* The size of the serializer string map is now logged.


## 269.0.1

### Bugfixes

* Fixed transitive project dependencies in content triggering "no direct project reference" detection.


## 269.0.0

### Breaking changes

* The project now targets .NET 10. You will have to install the new runtime on game servers when updating.
* We have adopted a new "solution management" system for games.
  * This enables us to add new projects to RT (e.g. split stuff up) without causing breaking changes.
  * Games must move to `.slnx` solutions and run `dotnet run --project ./RobustToolbox/Tools/Robust.SolutionGen/ -- update` after updating RT. This should be done after *every* RT feature update.
* Games may no longer directly reference RT projects. To depend on these, import the various `.props` files in the `Imports/` folder.
* We've tidied up all the transitive dependencies RT projects used to expose, meaning packages used by *Robust* aren't automatically visible to content projects anymore. You will likely have both accidental usages that are now erroring, or valid usages that you will need to add a `<PackageReference>` for.
* `OutputPanel` and `RichTextLabel` now set a default set of "safe" markup tags when using overloads that don't take in a `Type[]? allowedTags`. These tags are formatting only, so dangerous stuff like `[cmdlink]` is blocked by default.
* The constructor of `EntityQuery<TComp1>` has been made internal.

### New features

* Added `ExtensionMarkerAttribute`, used by the new C# 14 extension members, for the sandbox.
* Added `CommandWhenUIFocused` property to `Command` keybinds, to make them not fire when a UI control is focused.
* Startup logging now lists total memory and AVX10 intrinsics.
* Added new `FormattedString` type that represents a plain `string` that has markup formatting.
* Added an analyzer to detect redundant `[Prototype("foobar")]` strings.
* Added an analyzer to detect `DirtyField()` calls with incorrect field names.

### Bugfixes

* Fixed `FormattedMessage` not escaping plain text content properly with `.ToMarkup()`.
* Fixed wrapping on inline rich text controls like links.
* Fixed some native libs getting packaged for Linux clients when they shouldn't.
* Fixed `TilesEnumerator` being able to stack overflow due to the recursive implementation.
* Fixed some typos in `EntityDeserializer` log messages.
* Fixed WebView control resizing being fucky.
* Fixed `DataDefinitionAnalyzer` to recognize `[MeansDataDefinition]` attributes.

### Other

* Updated NuGet package dependencies.
* Prototype loading now tries to do some basic interning to avoid duplicate string objects being stored. This saves some memory.
* Avoid redundant texture uploads on WebView controls.
* Updated and added a lot of documentation to various parts of the engine.
* Moved to `.slnx`, and changed the default marker filename for hot reload to `.slnx` too.
* Removed GLFW windowing implementation.
* `EntityQuery.Resolve` now logs more info on error.
* Disabled some unnecessary .NET SDK source generators that slowed down build.
* Removed kdialog/nfd file dialog implementation.

### Internal

* Added a prototype `AspectRatioPanel` control. Not stabilized yet.
* Added gay colors to uitest.
* "Test content master" RT workflow now replaces `global.json` in SS14.
* Updated `Robust.LoaderApi` and `NetSerializer` to .NET 10.
* Fixed all the configurations in `RobustToolbox.sln`.
* Split up `Robust.UnitTesting` into many more projects.
* Internal warning fixes.


## 268.1.0

### New features

* Added `IReplayFileWriter.WriteYaml()`, for writing yaml documents to a replay zip file.
* Added Caps Lock as a proper bindable key.
* Added `IParallelBulkRobustJob` as an alternative to `IParallelRobustJob`, taking ranges instead of indices.
* Allow content to override `ProcessStream` and `GetOcclusion` in `AudioSystem`

### Bugfixes

* `ActorComponent` now has the `UnsavedComponentAttribute`
  * Previously it was unintentionally get serialized to yaml, which could result in NREs when deserializing.
* Don't spam error messages on startup trying to draw splash logos for projects that don't have one.
* Fix `SpriteSystem.LayerExists` saying that layer 0 is invalid.
* Fix `ButtonGroup`s unpressing buttons in an edge case with UI rebuilding.
* Added `CreatedTime` to `NetUserData`.
* Fix loading of `WebView`.

### Other

* Reverted undocumented change from 268.0.0 which obsoleted many `IoCManager` methods.
* Fix .NET 10 serializer compatibility of `BitArray`. (backported to older engines).
* Revert performance change to physics due to issues (double-buffered contact events).
* Audio entities are marked as `HideSpawnMenu` now.
* Make `SharedAudioSystem.Stop` not do nothing when the current tick has already been predicted.
* Warning cleanup.

### Internal

* Consolidated and updated physics benchmarks.


## 268.0.0

### Breaking changes

* Events that are raised via `IEventBus.RaiseComponentEvent()` now **must** be annotated with  the `ComponentEventAttribute`.
  * By default, events annotated with this attribute can **only** be raised via `IEventBus.RaiseComponentEvent()`. This can be configured via `ComponentEventAttribute.Exclusive`
* StartCollide and EndCollide events are now buffered until the end of physics substeps instead of being raised during the CollideContacts step. EndCollide events are double-buffered and any new ones raised while the events are being dispatched will now go out on the next tick / substep.

### New features

* Added `IUserInterfaceManager.ControlSawmill` and `Control.Log` properties so that controls can easily use logging without using static methods.


## 267.4.0

### New features

* Added two new custom yaml serializers `CustomListSerializer` and `CustomArraySerializer`.
* CVars defined in `[CVarDefs]` can now be private or internal.
* Added config rollback system to `IConfigurationManager`. This enables CVars to be snapshot and rolled back, even in the event of client crash.
* `OptionButton` now has a `Filterable` property that gives it a text box to filter options.
* Added `FontTagHijackHolder` to replace fonts resolved by `FontTag`.
* Sandbox:
  * Exposed `System.Reflection.Metadata.MetadataUpdateHandlerAttribute`.
  * Exposed more overloads on `StringBuilder`.
* The engine can now load system fonts.
  * At the moment only available on Windows.
  * See `ISystemFontManager` for API.
* The client now display a loading screen during startup.

### Bugfixes

* Fix `Menu` and `NumpadDecimal` key codes on SDL3.
* client-side predicted entity deletion ( `EntityManager.PredictedQueueDeleteEntity`) now behaves more like it does on the server. In particular, entities will be deleted on the same tick after all system have been updated. Previously, it would process deletions at the beginning of the next tick.
* Fix modifying `Label.FontOverride` not causing a layout update.
* Controls created by rich-text tags now get arranged to a proper size.
* Fix `OutputPanel` scrollbar breaking if a style update changes the font size.

### Other

* ComponentNameSerializer will now ignore any components that have been ignored via `IComponentFactory.RegisterIgnore`.
* Add pure to some SharedTransformSystem methods.
* Significantly optimised collision detection in SharedBroadphaseSystem.
* `Control.Stylesheet` does not do any work if assigning the value it already has.
* XAML hot reload now JITs UIs when first opened rather than doing every single one at client startup. This reduces dev startup overhead significantly and probably helps with memory usage too.

### Internal

* The `dmetamem` command now sorts its output, and doesn't output to log anymore to avoid output interleaving.


## 267.3.0

### New features

* Sandbox:
  * Added `System.DateOnly` and `System.TimeOnly`.
* `MapId`, `MapCoordinates`, and `EntityCoordinates` are now yaml serialisable
* The base component tree lookup system has new methods including several new `QueryAabb()` overloads that take in a collection and various new `IntersectRay()` overloads that should replace `IntersectRayWithPredicate`.
 * Added `OccluderSystem.InRangeUnoccluded()` for checking for occluders that lie between two points.
* `LocalizedCommands` now pass the command name as an argument to the localized help text.

### Bugfixes

* Fixed `MapLoaderSystem.SerializeEntitiesRecursive()` not properly serialising when given multiple root entities (e.g., multiple maps)
* Fixed yaml hot reloading throwing invalid path exceptions.
* The `EntityManager.CreateEntityUninitialized` overload that uses MapCoordinates now actually attaches entities to a grid if one is present at those coordinates, as was stated in it's documentation.
* Fixed physics joint relays not being properly updated when an entity is removed from a container.

### Other

* Updated natives again to attempt to fix issues caused by the previous update.


## 267.2.1


## 267.2.0

### New features

* Sprites and Sprite layers have a new `Loop` data field that can be set to false to automatically pause animations once they have finished.

### Bugfixes

* Fixed `CollectionExtensions.TryGetValue` throwing an exception when given a negative list index.
* Fixed `EntityManager.PredictedQueueDeleteEntity()` not deferring changes for networked entities until the end of the tick.
* Fixed `EntityManager.IsQueuedForDeletion` not returning true foe entities getting deleted via `PredictedQueueDeleteEntity()`

### Other

* `IResourceManager.GetContentRoots()` has been obsoleted and returns no more results.

### Internal

* `IResourceManager.GetContentRoots()` has been replaced with a similar method on `IResourceManagerInternal`. This new method returns `string`s instead of `ResPath`s, and usage code has been updated to use these paths correctly.


## 267.1.0

### New features

* Animation:
  * `AnimationTrackProperty.KeyFrame` can now have easings functions applied.
* Graphics:
  * `PointLightComponent` now has two fields, `falloff` and `curveFactor`, for controlling light falloff and the shape of the light attenuation curve.
  * `IClydeViewport` now has an `Id` and `ClearCachedResources` event. Together, these allow you to properly cache rendering resources per viewport.
* Miscellaneous:
  * Added `display.max_fps` CVar.
  * Added `IGameTiming.FrameStartTime`.
* Sandbox:
  * Added `System.WeakReference<T>`.
  * Added `SpaceWizards.Sodium.CryptoGenericHashBlake2B.Hash()`.
  * Added `System.Globalization.UnicodeCategory`.
* Serialization:
  * Added a new entity yaml deserialization option (`SerializationOptions.EntityExceptionBehaviour`) that can optionally make deserialization more exception tolerant.
* Tooling:
  * `devwindow` now has a tab listing active `IRenderTarget`s, allowing insight into resource consumption.
  * `loadgrid` now creates a map if passed an invalid map ID.
  * Added game version information to F3 overlay.
  * Added completions to more map commands.
* UI system:
  * `Control.OrderedChildCollection` (gotten from `.Children`) now implements `IReadOnlyList<Control>`, allowing it to be indexed directly.
    * Added `WrapContainer` control. This lays out multiple elements along an axis, wrapping them if there's not enough space. It comes with many options and can handle multiple axes.
  * Popups/modals now work in secondary windows. This entails putting roots for these on each UI root.
  * If you are not using `OSWindow` and are instead creating secondary windows manually, you need to call `WindowRoot.CreateRootControls()` manually for this to work.
  * Added `Axis` enum, `IAxisImplementation` interface and axis implementations. These allow writing general-purpose UI layout code that can work on multiple axis at once.
* WebView:
  * Added `web.remote_debug_port` CVar to change Chromium's remote debug port.

### Bugfixes

* Audio:
  * Fix audio occlusion & velocity being calculated with the audio entity instead of the source entity.
* Bound UI:
  * Try to fix an assert related to `UserInterfaceComponent` delta states.
* Configuration:
  * The client no longer tries to send `CLIENT | REPLICATED` CVars when not connected to a server. This could cause test failures.
* Math:
  * Fixed `Matrix3Helpers.TransformBounds()` returning an incorrect result. Now it effectively behaves like `Matrix3Helpers.TransformBox()` and has been marked as obsolete.
* Physics:
  * Work around an undiagnosed crash processing entities without parents.
* Serialization:
  * Fix `[DataRecord]`s with computed get-only properties.
* Resources:
  * Fix some edge case broken path joining in `DirLoader` and `WritableDirProvider`.
* Tests:
  * Fix `PlacementManager.CurrentMousePosition` in integration tests.
* UI system:
  * Animations for the debug console and scrolling are no longer framerate dependent.
  * Fix `OutputPanel.SetMessage` triggering a scrolling animation when editing messages other than the last one.
  * Fix word wrapping with two-`char` runes in `RichTextLabel` and `OutputPanel`.
* WebView:
  * Multiple clients with WebView can now run at the same time, thanks to better CEF cache management.

### Other

* Audio:
  * Improved error logging for invalid file names in `SharedAudioSystem`.
* Configuration:
  * Fix crash if more than 255 `REPLICATED` CVars exist. Also increased the max size of the CVar replication message.
* Entities:
  * Transform:
    * `AnchorEntity` logs instead of using an assert for invalid arguments.
  * Containers:
    * `SharedContainerSystem.CleanContainer` now uses `PredictedDel()` instead.
* Networking:
  * The client now logs an error when attempting to send a network message without server connection. Previously, it would be silently dropped.
  * `net.interp` and `net.buffer_size` CVars are now `REPLICATED`.
* Graphics:
  * The function used for pointlight attenuation has been modified to be c1 continuous as opposed to simply c0 continuous, resulting in smoother boundary behavior.
  * RSI validator no longer allows empty (`""`) state names.
* Packaging:
  * Server packaging now excludes all files in the `Audio/` directory.
  * Server packaging now excludes engine resources `EngineFonts/` and `Midi/`.
  * ACZ explicitly specifies manifest charset as UTF-8.
* Serialization:
  * `CurTime`-relative `TimeSpan` values that are `MaxValue` now deserialize without overflow.
  * `SpriteSpecifier.Texture` will now fail to validate if the path is inside a `.rsi`. Use RSI sprite specifiers instead.
* Resources:
  * `IWritableDirProvider.RootDir` is now null on clients.
* WebView:
  * CEF cache is no longer in the content-accessible user data directory.

### Internal

* Added some debug commands for debugging viewport resource management: `vp_clear_all_cached` & `vp_test_finalize`
* `uitest` command now supports command argument for tab selection, like `uitest2`.
* Rewrote `BoxContainer` implementation to make use of new axis system.
* Moved `uitest2` and `devwindow` to use the `OSWindow` control.
* SDL3 binding has been moved to `SpaceWizards.Sdl` NuGet package.
* `dmetamem` command has been moved from `DEBUG` to `TOOLS`.
* Consolidate `AttachToGridOrMap` with `TryGetMapOrGridCoordinates`.
* Secondary window render targets have clear names specified.
* Updated `SpaceWizards.NFluidsynth` to `0.2.2`.
* `Robust.Client.WebView.Cef.Program` is now internal.
* `download_manifest_file.py` script in repo now always decodes as UTF-8 correctly.
* Added a new debug assert to game state processing.

## 267.0.0

### Breaking changes

* When a player disconnects, the relevant callbacks are now fired *after* removing the channel from `INetManager`.

### New features

* Engine builds are now published for ARM64 & FreeBSD.
* CPU model names are now detected on Windows & Linux ARM64.
* Toolshed's `spawn:in` command now works on entities without `Physics` component.

### Bugfixes

* SDL3 windowing backend fixes:
  * Avoid macOS freezes with multiple windows.
  * Fix macOS rendering breaking when closing secondary windows.
  * File dialogs properly associate parent windows.
  * Fix IME positions not working with UI scaling properly.
  * Properly specify library names for loading native library.

* WinBit threads don't permanently stay stuck when their window closes.
* Checking for the "`null`" literal in serialization is now culture invariant.

### Other

* Compat mode on the client now defaults to on for Windows Snapdragon devices, to work around driver bugs.
* Update various libraries & natives. This enables out-of-the-box ARM64 support on all platforms and is a long-overdue modernization.
* Key name displays now use proper Unicode symbols for macOS ⌥ and ⌘.
* Automated CI for RobustToolbox runs on macOS again.
* Autocompletions for `ProtoId<T>` in Toolshed now use `PrototypeIdsLimited` instead of arbitrarily cutting out if more than 256 of a prototype exists.


## 266.0.0

### Breaking changes

* A new analyzer has been added that will error if you attempt to subscribe to `AfterAutoHandleStateEvent` on a
  component that doesn't have the `AutoGenerateComponentState` attribute, or doesn't have the first argument of that
  attribute set to `true`. In most cases you will want to set said argument to `true`.
* The fields on `AutoGenerateComponentStateAttribute` are now `readonly`. Setting these directly (instead of using the constructor arguments) never worked in the first place, so this change only catches existing programming errors.
* When a player disconnects, `ISharedPlayerManager.PlayerStatusChanged` is now fired *after* removing the session from the `Sessions` list.
* `.rsi` files are now compacted into individual `.rsic` files on packaging. This should significantly reduce file count & improve performance all over release builds, but breaks the ability to access `.png` files into RSIs directly. To avoid this, `"rsic": false` can be specified in the RSI's JSON metadata.
* The `scale` command has been removed, with the intent of it being moved to content instead.

### New features

* ViewVariables editors for `ProtoId` fields now have a Select button which opens a window listing all available prototypes of the appropriate type.
* added **IConfigurationManager**.*SubscribeMultiple* ext. method to provide simpler way to unsubscribe from multiple cvar at once
* Added `SharedMapSystem.QueueDeleteMap`, which deletes a map with the specified MapId in the next tick.
* Added generic version of `ComponentRegistry.TryGetComponent`.
* `AttributeHelper.HasAttribute` has had an overload's type signature loosened from `INamedTypeSymbol` to `ITypeSymbol`.
* Errors are now logged when sending messages to disconnected `INetChannel`s.
* Warnings are now logged if sending a message via Lidgren failed for some reason.
* `.yml` and `.ftl` files in the same directory are now concatenated onto each other, to reduce file count in packaged builds. This is done through the new `AssetPassMergeTextDirectories` pass.
* Added `System.Linq.ImmutableArrayExtensions` to sandbox.
* `ImmutableDictionary<TKey, TValue>` and `ImmutableHashSet<T>` can now be network serialized.
* `[AutoPausedField]` now works on fields of type `Dictionary<TKey, TimeSpan>`.
* `[NotYamlSerializable]` analyzer now detects nullable fields of the not-serializable type.
* `ItemList` items can now have a scale applied for the icon.
* Added new OS mouse cursor shapes for the SDL3 backend. These are not available on the GLFW backend.
* Added `IMidiRenderer.MinVolume` to scale the volume of MIDI notes.
* Added `SharedPhysicsSystem.ScaleFixtures`, to apply the physics-only changes of the prior `scale` command.

### Bugfixes

* `LayoutContainer.SetMarginsPreset` and `SetAnchorAndMarginPreset` now correctly use the provided control's top anchor when calculating the margins for its presets; it previously used the bottom anchor instead. This may result in a few UI differences, by a few pixels at most.
* `IConfigurationManager` no longer logs a warning when saving configuration in an integration test.
* Fixed impossible-to-source `ChannelClosedException`s when sending some net messages to disconnected `INetChannel`s.
* Fixed an edge case causing some color values to throw an error in `ColorNaming`.
* Fresh builds from specific projects should no longer cause errors related to `Robust.Client.Injectors` not being found.
* Stopped errors getting logged about `NoteOff` and `NoteOn` operations failing in MIDI.
* Fixed MIDI players not resuming properly when re-entering PVS range.

### Other

* Updated ImageSharp to 3.1.11 to stop the warning about a DoS vulnerability.
* Prototype YAML documents that are completely empty are now skipped by the prototype loader. Previously they would cause a load error for the whole file.
* `TileSpawnWindow` can now be localized.
* `BaseWindow` uses the new mouse cursor shapes for diagonal resizing.
* `NFluidsynth` has been updated to 0.2.0

### Internal

* Added `uitest` tab for standard mouse cursor shapes.


## 265.0.0

### Breaking changes

* More members in `IntegrationInstance` now enforce that the instance is idle before accessing it.
* `Prototype.ValidateDirectory` now requires that prototype IDs have no spaces or periods in them.
* `IPrototypeManager.TryIndex` no longer logs errors unless using the overload with an optional parameter. Use `Resolve()` instead if error logging is desired.
* `LocalizedCommands` now has a `Loc` property that refers to `LocalizationManager`. This can cause compile failures if you have static methods in child types that referenced static `Loc`.
* `[AutoGenerateComponentState]` now works on parent members for inherited classes. This can cause compile failures in certain formerly silently broken cases with overriden properties.
* `Vector3`, `Vector4`, `Quaternion`, and `Matrix4` have been removed from `Robust.Shared.Maths`. Use the `System.Numerics` types instead.

### New features

* `RobustClientPackaging.WriteClientResources()` and `RobustServerPackaging.WriteServerResources()` now have an overload taking in a set of things to ignore in the content resources directory.
* Added `IPrototypeManager.Resolve()`, which logs an error if the resolved prototype does not exist. This is effectively the previous (but not original) default behavior of `IPrototypeManager.TryIndex`.
* There's now a ViewVariables property editor for tuples.
* Added `ColorNaming` helper functions for getting textual descriptions of color values.
* Added Oklab/Oklch conversion functions for `Color`.
* `ColorSelectorSliders` now displays textual descriptions of color values.
* Added `TimeSpanExt.TryTimeSpan` to parse `TimeSpan`s with the `1.5h` format available in YAML.
* Added `ITestContextLike` and related classes to allow controlling pooled integration instances better.
* `EntProtoId` VV prop editors now don't allow setting invalid prototype IDs, inline with `ProtoId<T>`.
* Custom VV controls can now be registered using `IViewVariableControlFactory`.
* The entity spawn window now shows all placement modes registered with `IPlacementManager`.
* Added `VectorHelpers.InterpolateCubic` for `System.Numerics` `Vector3` and `Vector4`.
* Added deconstruct helpers for `System.Numerics` `Vector3` and `Vector4`.

### Bugfixes

* Pooled integration instances returned by `RobustIntegrationTest` are now treated as non-idle, for consistency with non-pooled startups.
* `SharedAudioSystem.SetState` no longer calls `DirtyField` on `PlaybackPosition`, an unnetworked field.
* Fix loading texture files from the root directory.
* Fix integration test pooling leaking non-reusable instances.
* Fix multiple bugs where VV displayed the wrong property editor for remote values.
* VV displays group headings again in member list.
* Fix a stack overflow that could occur with `ColorSelectorSliders`.
* `MidiRenderer` now properly handles `NoteOn` events with 0 velocity (which should actually be treated as `NoteOff` events).

### Other

* The debug assert for `RobustRandom.Next(TimeSpan, TimeSpan)` now allows for the two arguments to be equal.
* The configuration system will now report an error instead of warning if it fails to load the config file.
* Members in `IntegrationInstance` that enforce the instance is idle now always allow access from the instance's thread (e.g. from a callback).
* `IPrototypeManager` methods now have `[ForbidLiteral]` where appropriate.
* Performance improvements to physics system.
* `[ValidatePrototypeIdAttribute]` has been marked as obsolete.
* `ParallelManager` no longer cuts out exception information for caught job exceptions.
* Improved logging for PVS uninitialized/deleted entity errors.

### Internal

* General code & warning cleanup.
* Fix `VisibilityTest` being unreliable.
* `ColorSelectorSliders` has been internally refactored.
* Added CI workflows that test all RT build configurations.

## 264.0.0

### Breaking changes

* `IPrototypeManager.Index(Type kind, string id)` now throws `UnknownPrototypeException` instead of `KeyNotFoundException`, for consistency with `IPrototypeManager.Index<T>`.

### New features

* Types can now implement the new interface `IRobustCloneable<T>` to be cloned by the component state source generator.
* Added extra Roslyn Analyzers to detect some misuse of prototypes:
  * Network serializing prototypes (tagging them with `[Serializable, NetSerializable]`).
  * Constructing new instances of prototypes directly.
* Add `PrototypeManagerExt.Index` helper function that takes a nullable `ProtoId<T>`, returning null if the ID is null.
* Added an `AlwaysActive` field to `WebViewControl` to make a browser window active even when not in the UI tree.
* Made some common dependencies accessible through `IPlacementManager`.
* Added a new `GENITIVE()` localization helper function, which is useful for certain languages.

### Bugfixes

* Sprite scale is now correctly applied to sprite boundaries in `SpriteSystem.GetLocalBounds`.
* Fixed documentation for `IPrototypeManager.Index<T>` stating that `KeyNotFoundException` gets thrown, when in actuality `UnknownPrototypeException` gets thrown.

### Other

* More tiny optimizations to `DataDefinitionAnalyzer`.
* NetSerializer has been updated. On debug, it will now report *where* a type that can't be serialized is referenced from.

### Internal

* Minor internal code cleanup.


## 263.0.0

### Breaking changes

* Fully removed some non-`Entity<T>` container methods.

### New features

* `IMidiRenderer.LoadSoundfont` has been split into `LoadSoundfontResource` and `LoadSoundfontUser`, the original now being deprecated.
* Client command execution now properly catches errors instead of letting them bubble up through the input stack.
* Added `CompletionHelper.PrototypeIdsLimited` API to allow commands to autocomplete entity prototype IDs.
* Added `spawn:in` Toolshed command.
* Added `MapLoaderSystem.TryLoadGeneric` overload to load from a `Stream`.
* Added `OutputPanel.GetMessage()` and `OutputPanel.SetMessage()` to allow replacing individual messages.

### Bugfixes

* Fixed debug asserts when using MIDI on Windows.
* Fixed an error getting logged on startup on macOS related to window icons.
* `CC-BY-NC-ND-4.0` is now a valid license for the RGA validator.
* Fixed `TabContainer.CurrentTab` clamping against the wrong value.
* Fix culture-based parsing in `TimespanSerializer`.
* Fixed grid rendering blowing up on tile IDs that aren't registered.
* Fixed debug assert when loading MIDI soundfonts on Windows.
* Make `ColorSelectorSliders` properly update the dropdown when changing `SelectorType`.
* Fixed `tpto` allowing teleports to oneself, thereby causing them to be deleted.
* Fix OpenAL extensions being requested incorrectly, causing an error on macOS.
* Fixed horizontal measuring of markup controls in rich text.

### Other

* Improved logging for some audio entity errors.
* Avoided more server stutters when using `csci`.
* Improved physics performance.
* Made various localization functions like `GENDER()` not throw if passed a string instead of an `EntityUid`.
* The generic clause on `EntitySystem.AddComp<T>` has been changed to `IComponent` (from `Component`) for consistency with `IEntityManager.AddComponent<T>`.
* `DataDefinitionAnalyzer` has been optimized somewhat.
* Improved assert logging error message when static data fields are encountered.

### Internal

* Warning cleanup.
* Added more tests for `DataDefinitionAnalyzer`.
* Consistently use `EntitySystem` proxy methods in engine.


## 262.0.0

### Breaking changes

* Toolshed commands will now validate that each non-generic command argument is parseable (i.e., has a corresponding type parser). This check can be disabled by explicitly marking the argument as unparseable via `CommandArgumentAttribute.Unparseable`.

### New features

* `ToolshedManager.TryParse` now also supports nullable value types.
* Add an ignoredComponents arg to IsDefault.

### Bugfixes

* Fix `SpriteComponent.Layer.Visible` setter not marking a sprite's bounding box as dirty.
* The audio params in the passed SoundSpecifier for PlayStatic(SoundSpecifier, Filter, ...) will now be used as a default like other PlayStatic overrides.
* Fix windows not saving their positions correctly when their x position is <= 0.
* Fix transform state handling overriding PVS detachment.


## 261.2.0

### New features

* Implement IEquatable for ResolvedPathSpecifier & ResolvedCollectionSpecifier.
* Add NearestChunkEnumerator.

### Bugfixes

* Fix static entities not having the center of mass updated.
* Fix TryQueueDelete.
* Fix tpto potentially parenting grids to non-map entities.

### Other

* TileChangedEvent is now raised once in clientside grid state handling rather than per tile.
* Removed ITileDefinition.ID as it was redundant.
* Change the lifestage checks on predicted entity deletion to check for terminating.

### Internal

* Update some `GetComponentName<T>` uses to generic.


## 261.1.0

### New features

* Automatically create logger sawmills for `UIController`s similar to `EntitySystem`s.

### Bugfixes

* Fix physics forces not auto-clearing / respecting the cvar.

### Internal

* Cleanup more compiler warnings in unit tests.


## 261.0.0

### Breaking changes

* Remove unused TryGetContainingContainer override.
* Stop recursive FrameUpdates for controls that are not visible.
* Initialize LocMgr earlier in the callstack for GameController.
* Fix FastNoiseLise fractal bounding and remove its DataField property as it should be derived on other properties updating.
* Make RaiseMoveEvent internal.
* MovedGridsComponent and PhysicsMapComponent are now purged and properties on `SharedPhysicsSystem`. Additionally the TransformComponent for Awake entities is stored alongside the PhysicsComponent for them.
* TransformComponent is now stored on physics contacts.
* Gravity2DComponent and Gravity2DController were moved to SharedPhysicsSystem.

### New features

* `IFileDialogManager` now allows specifying `FileAccess` and `FileShare` modes.
* Add Intersects and Enlarged to Box2i in line with Box2.
* Make `KeyFrame`s on `AnimationTrackProperty` public settable.
* Add the spawned entities to a returned array from `SpawnEntitiesAttachedTo`.

### Bugfixes

* Fixed SDL3 file dialog implementation having a memory leak and not opening files read-write.
* Fix GetMapLinearVelocity.

### Other

* `uploadfile` and `loadprototype` commands now only open files with read access.
* Optimize `ToMapCoordinates`.

### Internal

* Cleanup on internals of `IFileDialogManager`, removing duplicate code.
* Fix Contacts not correctly being marked as `Touching` while contact is ongoing.


## 260.2.0

### New features

* Add `StringBuilder.Insert(int, string)` to sandbox.
* Add the WorldNormal to the StartCollideEvent.


## 260.1.0

### New features

* `ComponentFactory` is now exposed to `EntitySystem` as `Factory`

### Other

* Cleanup warnings in PLacementManager
* Cleanup warnings in Clide.Sprite

## 260.0.0

### Breaking changes

* Fix / change `StartCollideEvent.WorldPoint` to return all points for the collision which may be up to 2 instead of 1.

### New features

* Add SpriteSystem dependency to VisualizerSystem.
* Add Vertical property to progress bars
* Add some `EntProtoId` overloads for group entity spawn methods.


## 259.0.0

### Breaking changes

* TileChangedEvent now has an array of tile changed entries rather than raising an individual event for every single tile changed.

### Other

* `Entity<T>` methods were marked as `readonly` as appropriate.


## 258.0.1

### Bugfixes

* Fix static physics bodies not generating contacts if they spawn onto sleeping bodies.


## 258.0.0

### Breaking changes

* `IMarkupTag` and related methods in `MarkupTagManager` have been obsoleted and should be replaced with the new `IMarkupTagHandler` interface. Various engine tags (e.g., `BoldTag`, `ColorTag`, etc) no longer implement the old interface.

### New features

* Add IsValidPath to ResPath and make some minor performance improvements.

### Bugfixes

* OutputPanel and RichTextLabel now remove controls associated with rich text tags when the text is updated.
* Fix `SpriteComponent.Visible` datafield not being read from yaml.
* Fix container state handling not forcing inserts.

### Other

* `SpriteSystem.LayerMapReserve()` no longer throws an exception if the specified layer already exists. This makes it behave like the obsoleted `SpriteComponent.LayerMapReserveBlank()`.


## 257.0.2

### Bugfixes

* Fix unshaded sprite layers not rendering correctly.


## 257.0.1

### Bugfixes

* Fix sprite layer bounding box calculations. This was causing various sprite rendering & render-tree lookup issues.


## 257.0.0

### Breaking changes

* The client will now automatically pause any entities that leave their PVS range.
* Contacts for terminating entities no longer raise wake events.

### New features

* Added `IPrototypeManager.IsIgnored()` for checking whether a given prototype kind has been marked as ignored via `RegisterIgnore()`.
* Added `PoolManager` & `TestPair` classes to `Robust.UnitTesting`. These classes make it easier to create & use pooled server/client instance pairs in integration tests.
* Catch NotYamlSerializable DataFields with an analyzer.
* Optimized RSI preloading and texture atlas creation.

### Bugfixes

* Fix clients unintentionally un-pausing paused entities that re-enter pvs range

### Other

* The yaml prototype id serialiser now provides better feedback when trying to validate an id for a prototype kind that has been ignored via `IPrototypeManager.RegisterIgnore()`
* Several SpriteComponent methods have been marked as obsolete, and should be replaced with new methods in SpriteSystem.
* Rotation events no longer check for grid traversal.


## 256.0.0

### Breaking changes

* `ITypeReaderWriter<TType, TNode>` has been removed due to being unused. Implement `ITypeSerializer<TType, TNode>` instead
* Moved AsNullable extension methods to the Entity struct.

### New features

* Add DevWindow tab to show all loaded textures.
* Add Vector2i / bitmask converfsion helpers.
* Allow texture preload to be skipped for some textures.
* Check audio file signatures instead of extensions.
* Add CancellationTokenRegistration to sandbox.
* Add the ability to serialize TimeSpan from text.
* Add support for rotated / mirrored tiles.

### Bugfixes

* Fix yaml hot reloading.
* Fix a linear dictionary lookup in PlacementManager.

### Other

* Make ItemList not run deselection callback on all items if they aren't selected.
* Cleanup warnings for CS0649 & CS0414.

### Internal

* Move PointLight component states to shared.


## 255.1.0

### New features

* The client localisation manager now supports hot-reloading ftl files.
* TransformSystem can now raise `GridUidChangedEvent` and `MapUidChangedEvent` when a entity's grid or map changes. This event is only raised if the `ExtraTransformEvents` metadata flag is enabled.

### Bugfixes

* Fixed a server crash due to a `NullReferenceException` in PVS system when a player's local entity is also one of their view subscriptions.
* Fix CompileRobustXamlTask for benchmarks.
* .ftl files will now hot reload.
* Fix placementmanager sometimes not clearing.

### Other

* Container events are now documented.


## 255.0.0

### Breaking changes

* `RobustIntegrationTest` now pools server/client instances by default. If a custom settings class is provided, it will still disable pooling unless explicitly enabled.
  * Server/Client instances that are returned to the pool should be disconnected. This might require you to update some tests.
  * Pooled instances also require you to use `RobustIntegrationTest` methods like `WaitPost()` to ensure the correct thread is used.

### Bugfixes

* Fix `EntityDeserializer` improperly setting entity lifestages when loading a post-mapinit map.
* Fix `EntityManager.PredictedDeleteEntity()` not deleting pure client-side entities.
* Fix grid fixtures using a locale dependent id. This could cause some clients to crash/freeze when connected to a server with a different locale.

### Other

* Add logic to block cycles in master MIDI renderers, which could otherwise cause client freezes.


## 254.1.0

### New features

* Add CC ND licences to the RGA validator.
* Add entity spawn prediction and entity deletion prediction. This is currently limited as you are unable to predict interactions with these entities. These are done via the new methods prefixed with "Predicted". You can also manually flag an entity as a predicted spawn with the `FlagPredicted` method which will clean it up when prediction is reset.

### Bugfixes

* Fix tile edge rendering for neighbor tiles being the same priority.

### Other

* Fix SpawnAttachedTo's system proxy method not the rotation arg like EntityManager.


## 254.0.0

### Breaking changes

* Yaml mappings/dictionaries now only support string keys instead of generic nodes
  * Several MappingDataNode method arguments or return values now use strings instead of a DataNode object
  * The MappingDataNode class has various helper methods that still accept a ValueDataNode, but these methods are marked as obsolete and may be removed in the future.
  * yaml validators should use `MappingDataNode.GetKeyNode()` when validating mapping keys, so that errors can print node start & end information
* ValueTuple yaml serialization has changed
  * Previously they would get serialized into a single mapping with one entry (i.e., `{foo : bar }`)
  * Now they serialize into a sequence (i.e., `[foo, bar]`)
  * The ValueTuple serializer will still try to read mappings, but due to the MappingDataNode this may fail if the previously serialized "key" can't be read as a simple string

### New features

* Add cvar to disable tile edges.
* Add GetContainingContainers method to ContainerSystem to recursively get containers upwards on an entity.

### Internal

* Make component lifecycle methods use generics.


## 253.0.0

### New features

* Add a new `SerializationManager.PushComposition()` overload that takes in a single parent instead of an array of parents.
* `BoundUserInterfaceMessageAttempt` once again gets raised as a broadcast event, in addition to being directed.
  * This effectively reverts the breaking part of the changes made in v252.0.0
* Fix CreateDistanceJoint using an int instead of a float for minimum distance.

### Bugfixes

* Fix deferred component removal not setting the component's life stage to `ComponentLifeStage.Stopped` if the component has not yet been initialised.
* Fix some `EntitySystem.Resolve()` overloads not respecting the optional `logMissing` argument.
* Fix screen-space overlays not being useable without first initializing/starting entity manager & systems
* ItemList is now significantly optimized. VV's `AddComponent` window in particular should be much faster.
* Fix some more MapValidator fields.
* Fix popup text overflowing the sides of the screen.
* Improve location reporting for non-writeable datafields via analyzer.

### Other

* TestPoint now uses generics rather than IPhysShape directly.


## 252.0.0

### Breaking changes

* BoundUserInterfaceMessageAttempt is raised directed against entities and no longer broadcast.


## 251.0.0

### Breaking changes

* Localization is now separate between client and server and is handled via cvar.
* Contacting entities no longer can be disabled for CollisionWake to avoid destroying the contacts unnecessarily.

### New features

* Added `DirectionExtensions.AllDirections`, which contains a list of all `Direction`s for easy enumeration.
* Add ForbidLiteralAttribute.
* Log late MsgEntity again.
* Show entity name in `physics shapeinfo` output.
* Make SubscribeLocalEvent not require EntityEventArgs.
* Add autocomplete to `tp` command.
* Add button to jump to live chat when scrolled up.
* Add autocomplete to `savemap` and `savegrid`.

### Bugfixes

* Fix velocity not re-applying correctly on re-parenting.
* Fix Equatable on FormattedMessage.
* Fix SharedTransformSystem methods logging errors on resolves.

### Other

* Significantly optimized tile edge rendering.

### Internal

* Remove duplicate GetMassData method.
* Inline manifold points for physics.


## 250.0.0

### Breaking changes

* The default shader now interprets negative color modulation as a flag that indicates that the light map should be ignored.
  * This can be used to avoid having to change the light map texture, thus reducing draw batches.
  * Sprite layers that are set to use the "unshaded" shader prototype now use this.
  * Any fragment shaders that previously the `VtxModulate` colour modulation variable should instead use the new `MODULATE` variable, as the former may now contain negative values.

### New features

* Add OtherBody API to contacts.
* Make FormattedMessages Equatable.
* AnimationCompletionEvent now has the AnimationPlayerComponent.
* Add entity description as a tooltip on the entity spawn panel.

### Bugfixes

* Fix serialization source generator breaking if a class has two partial locations.
* Fix map saving throwing a `DirectoryNotFoundException` when given a path with a non-existent directory. Now it once again creates any missing directories.
* Fix map loading taking a significant time due to MappingDataNode.Equals calls being slow.

### Other

* Add Pure to some Angle methods.

### Internal

* Cleanup some warnings in classes.


## 249.0.0

### Breaking changes

* Layer is now read-only on VisibilityComponent and isn't serialized.

### New features

* Added a debug overlay for the linear and angular velocity of all entities on the screen. Use the `showvel` and `showangvel` commands to toggle it.
* Add a GetWorldManifold overload that doesn't require a span of points.
* Added a GetVisMaskEvent. Calling `RefreshVisibilityMask` will raise it and subscribers can update the vismask via the event rather than subscribers having to each manually try and handle the vismask directly.

### Bugfixes

* `BoxContainer` no longer causes stretching children to go below their minimum size.
* Fix lights on other grids getting clipped due to ignoring the light range cvar.
* Fix the `showvelocities` command.
* Fix the DirtyFields overload not being sandbox safe for content.

### Internal

* Polygon vertices are now inlined with FixedArray8 and a separate SlimPolygon using FixedArray4 for hot paths rather than using pooled arrays.


## 248.0.2

### Bugfixes

* Don't throw in overlay rendering if MapUid not found.

### Internal

* Reduce EntityManager.IsDefault allocations.


## 248.0.1

### Bugfixes

* Bump ImageSharp version.
* Fix instances of NaN gain for audio where a negative-infinity value is being used for volume.


## 248.0.0

### Breaking changes

* Use `Entity<MapGridComponent>` for TileChangedEvent instead of EntityUid.
* Audio files are no longer tempo perfect when being played if the offset is small. At some point in the future an AudioParams bool is likely to be added to enforce this.
* MoveProxy method args got changed in the B2DynamicTree update.
* ResPath will now assert in debug if you pass in an invalid path containing the non-standardized directory separator.

### New features

* Added a new `MapLoaderSystem.TryLoadGrid()` override that loads a grid onto a newly created map.
* Added a CVar for the endbuffer for audio. If an audio file will play below this length (for PVS reasons) it will be ignored.
* Added Regex.Count + StringBuilder.Chars setter to the sandbox.
* Added a public API for PhysicsHull.
* Made MapLoader log more helpful.
* Add TryLoadGrid override that also creates a map at the same time.
* Updated B2Dynamictree to the latest Box2D V3 version.
* Added SetItems to ItemList control to set items without removing the existing ones.
* Shaders, textures, and audio will now hot reload automatically to varying degrees. Also added IReloadManager to handle watching for file-system changes and relaying events.
* Wrap BUI disposes in a try-catch in case of exceptions.


### Bugfixes

* Fix some instances of invalid PlaybackPositions being set.
* Play audio from the start of a file if it's only just come into PVS range / had its state handled.
* Fix TryCopyComponents.
* Use shell.WriteError if TryLoad fails for mapping commands.
* Fix UI control position saving causing exceptions where the entity is cleaned-up alongside a state change.
* Fix Map NetId completions.
* Fix some ResPath calls using the wrong paths.

### Internal

* Remove some unused local variables and the associated warnings.


## 247.2.0

### New features

* Added functions for copying components to `IEntityManager` and `EntitySystem`.
* Sound played from sound collections is now sent as "collection ID + index" over the network instead of the final filename.
  * This enables integration of future accessibility systems.
  * Added a new `ResolvedSoundSpecifier` to represent played sounds. Methods that previously took a filename now take a `ResolvedSoundSpecifier`, with an implicit cast from string being interpreted as a raw filename.
* `VisibilitySystem` has been made accessible to shared as `SharedVisibilitySystem`.
* `ScrollContainer` now has properties exposing `Value` and `ValueTarget` on its internal scroll bars.

### Bugfixes

* Fix prototype hot reload crashing when adding a new component already exists on an entity.
* Fix maps failing to save in some cases related to tilemap IDs.
* Fix `Regex.Escape(string)` not being available in sandbox.
* Prototypes that parent themselves directly won't cause the game to hang on an infinite loop anymore.
* Fixed disconnecting during a connection attempt leaving the client stuck in a phantom state.

### Internal

* More warning cleanup.

## 247.1.0

### New features

* Added support for `Color[]` shader uniforms
* Added optional minimumDistance parameter to `SharedJointSystem.CreateDistanceJoint()`

### Bugfixes

* Fixed `EntitySystem.DirtyFields()` not actually marking fields as dirty.

### Other

* Updated the Yamale map file format validator to support v7 map/grid files.


## 247.0.0

### Breaking changes

* `ITileDefinitionManager.AssignAlias` and general tile alias functionality has been removed. `TileAliasPrototype` still exist, but are only used during entity deserialization.
* `IMapManager.AddUninitializedMap` has been removed. Use the map-init options on `CreateMap()` instead.
* Re-using a MapId will now log a warning. This may cause some integration tests to fail if they are configured to fail
  when warnings are logged.
* The minimum supported map format / version has been increased from 2 to 3.
* The server-side `MapLoaderSystem` and associated classes & structs has been moved to `Robust.Shared`, and has been significantly modified.
  * The `TryLoad` and `Save` methods have been replaced with grid, map, generic entity variants. I.e, `SaveGrid`, `SaveMap`, and `SaveEntities`.
  * Most of the serialization logic and methods have been moved out of `MapLoaderSystem` and into new `EntitySerializer`
    and `EntityDeserializer` classes, which also replace the old `MapSerializationContext`.
  * The `MapLoadOptions` class has been split into `MapLoadOptions`, `SerializationOptions`, and `DeserializationOptions`
    structs.
* The interaction between PVS overrides and visibility masks / layers have changed:
  * Any forced entities (i.e., `PvsOverrideSystem.AddForceSend()`) now ignore visibility masks.
  * Any global & session overrides (`PvsOverrideSystem.AddGlobalOverride()` & `PvsOverrideSystem.AddSessionOverride()`) now respect visibility masks.
  * Entities added via the `ExpandPvsEvent` respect visibility masks.
  * The mask used for any global/session overrides can be modified via `ExpandPvsEvent.Mask`.
* Toolshed Changes:
  * The signature of Toolshed type parsers have changed. Instead of taking in an optional command argument name string, they now take in a `CommandArgument` struct.
  * Toolshed commands can no longer contain a '|', as this symbol is now used for explicitly piping the output of one command to another. command pipes. The existing `|` and '|~' commands have been renamed to `bitor` and `bitnotor`.
  * Semicolon terminated command blocks in toolshed commands no longer return anything. I.e., `i { i 2 ; }` is no longer a valid command, as the block has no return value.

### New features

* The current map format/version has increased from 6 to 7 and now contains more information to try support serialization of maps with null-space entities and full game saves.
* `IEntitySystemManager` now provides access to the system `IDependencyCollection`.
* Toolshed commands now support optional and `params T[]` arguments. optional / variable length commands can be terminated using ';' or '|'.

### Bugfixes

* Fixed entity deserialization for components with a data fields that have a AlwaysPushInheritance Attribute
* Audio entities attached to invisible / masked entities should no longer be able to temporarily make those entities visible to all players.
* The map-like Toolshed commands now work when a collection is piped in.
* Fixed a bug in toolshed that could cause it to preferentially use the incorrect command implementation.
  * E.g., passing a concrete enumerable type would previously use the command implementation that takes in an unconstrained generic parameter `T` instead of a dedicated `IEnumeerable<T>` implementation.

### Other

* `MapChangedEvent` has been marked as obsolete, and should be replaced with `MapCreatedEvent` and `MapRemovedEvent.
* The default auto-completion hint for Toolshed commands have been changed and somewhat standardized. Most parsers should now generate a hint of the form:
  * `<name (Type)>` for mandatory arguments
  * `[name (Type)]` for optional arguments
  * `[name (Type)]...` for variable length arguments (i.e., for `params T[]`)


## 246.0.0

### Breaking changes

* The fixes to renderer state may have inadvertantly broken some rendering code that relied upon the old behavior.
* TileRenderFlag has been removed and now it's just a byte flag on the tile for content usage.

### New features

* Add BeforeLighting overlay draw space for overlays that need to draw directly to lighting and want to do it immediately beforehand.
* Change BlurLights to BlurRenderTarget and make it public for content usage.
* Add ContentFlag to tiles for content-flag usage.
* Add a basic mix shader for doing canvas blends.
* Add GetClearColorEvent for content to override the clear color behavior.

### Bugfixes

* Fix pushing renderer state not restoring stencil status, blend status, queued shader instance scissor state.


## 245.1.0

### New features

* Add more info to the AnchorEntity debug message.
* Make ParseObject public where it will parse a supplied Type and string into the specified object.

### Bugfixes

* Fix EntityPrototypeView not always updating the entity correctly.
* Tweak BUI shutdown to potentially avoid skipping closing.

### Other

* Increase Audio entity despawn buffer to avoid clipping.


## 245.0.0

### Breaking changes

* `BoundUserInterface.Open()` now has the `MustCallBase` attribute

### Bugfixes

* Fixed an error in `MappingDataNode.TryAddCopy()`, which was causing yaml inheritance/deserialization bugs.


## 244.0.0

### Breaking changes

* Increase physics speedcap default from 35m/s to 400m/s in-line with box2d v3.

### New features

* Add EntityManager overloads for ComponentRegistration that's faster than the generic methods.
* Add CreateWindowCenteredRight for BUIs.

### Bugfixes

* Avoid calling UpdateState before opening a BUI.


## 243.0.1

### Bugfixes

* Fixed `BaseWindow` sometimes not properly updating the mouse cursor shape.
* Revert `BaseWindow` OnClose ordering due to prior reliance upon the ordering.


## 243.0.0

### Breaking changes

* RemoveChild is called after OnClose for BaseWindow.

### New features

* BUIs now have their positions saved when closed and re-used when opened when using the `CreateWindow<T>` helper or via manually registering it via RegisterControl.

### Other

* Ensure grid fixtures get updated in client state handling even if exceptions occur.


## 242.0.1

### Bugfixes

* Fixed prototype reloading/hotloading not properly handling data-fields with the `AlwaysPushInheritanceAttribute`
* Fix the pooled polygons using incorrect vertices for EntityLookup and MapManager.

### Internal

* Avoid normalizing angles constructed from vectors.


## 242.0.0

### Breaking changes

* The order in which the client initialises networked entities has changed. It will now always apply component states, initialise, and start an entity's parent before processing any children. This might break anything that was relying on the old behaviour where all component states were applied before any entities were initialised & started.
* `IClydeViewport` overlay rendering methods now take in an `IRenderHandle` instead of a world/screen handle.
* The `OverlayDrawArgs` struct now has an internal constructor.

### New features

* Controls can now be manually restyled via `Control.InvalidateStyleSheet()` and `Control.DoStyleUpdate()`
* Added `IUserInterfaceManager.RenderControl()` for manually drawing controls.
* `OverlayDrawArgs` struct now has an `IRenderHandle` field such that overlays can use the new `RenderControl()` methods.
* TileSpawnWindow will now take focus when opened.

### Bugfixes

* Fixed a client-side bug where `TransformComponent.GridUid` does not get set properly when an existing entity is attached to a new entity outside of the player's PVS range.
* EntityPrototypeView will only create entities when it's on the UI tree and not when the prototype is set.
* Make CollisionWake not log errors if it can't resolve.

### Other

* Replace IPhysShape API with generics on IMapManager and EntityLookupSystem.

### Internal

* Significantly reduce allocations for Box2 / Box2Rotated queries.


## 241.0.0

### Breaking changes

* Remove DeferredClose from BUIs.

### New features

* Added `EntityManager.DirtyFields()`, which allows components with delta states to simultaneously mark several fields as dirty at the same time.
* Add `CloserUserUIs<T>` to close keys of a specific key.

### Bugfixes

* Fixed `RaisePredictiveEvent()` not properly re-raising events during prediction for event handlers that did not take an `EntitySessionEventArgs` argument.
* BUI openings are now deferred to avoid having slight desync between deferred closes and opens occurring in the same tick.


## 240.1.2


## 240.1.1

### Bugfixes

* Fixed one of the `IOverlayManager.RemoveOverlay` overrides not fully removing the overlay.


## 240.1.0

### New features

* Added an `AsNullable` extension method for converting an `Entity<T>` into an `Entity<T?>`

### Bugfixes

* Fixed an exception in `PhysicsSystem.DestroyContacts()` that could result in entities getting stuck with broken physics.

### Other

* `GamePrototypeLoadManager` will now send all uploaded prototypes to connecting players in a single `GamePrototypeLoadMessage`, as opposed to one message per upload.


## 240.0.1

### Bugfixes

* Fixed `SharedBroadphaseSystem.GetBroadphases()` not returning the map itself, which was causing physics to not work properly off-grid.


## 240.0.0

### Breaking changes

* `ComponentRegistry` no longer implements `ISerializationContext`
* Tickrate values are now `ushort`, allowing them to go up to 65535.

### New features

* Console completion options now have new flags for preventing suggestions from being escaped or quoted.
* Added `ILocalizationManager.HasCulture()`.
* Static `EntProtoId<T>` fields are now validated to exist.

### Bugfixes

* Fixed a state handling bug in replays, which was causing exceptions to be thrown when applying delta states.

### Other

* Reduced amount of `DynamicMethod`s used by serialization system. This should improve performance somewhat.

### Internal

* Avoided sorting overlays every render frame.
* Various clean up to grid fixture code/adding asserts.

## Older versions

Release notes for older versions have been culled due to file size, see [here](https://github.com/space-wizards/RobustToolbox/blob/dc1464b462911afc84992d0858575fc23e611c3f/RELEASE-NOTES.md) for them.
