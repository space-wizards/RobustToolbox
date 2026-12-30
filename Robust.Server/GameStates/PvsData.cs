using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Robust.Shared.Collections;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Robust.Server.GameStates;

/// <summary>
/// Class for storing session specific PVS data.
/// </summary>
internal sealed class PvsSession(ICommonSession session, ResizableMemoryRegion<PvsData> memoryRegion, int sentHistorySize)
{
#if DEBUG
    public HashSet<NetEntity> ToSendSet = new();
#endif

    public readonly ICommonSession Session = session;

    public readonly ResizableMemoryRegion<PvsData> DataMemory = memoryRegion;

    public INetChannel Channel => Session.Channel;

    /// <summary>
    /// All entities that this session saw during the last <see cref="PvsSystem.SentHistorySize"/> ticks.
    /// </summary>
    public OverflowDictionary<GameTick, List<PvsIndex>> PreviouslySent = new(sentHistorySize);

    /// <summary>
    /// <see cref="PreviouslySent"/> overflow in case a player's last ack is more than
    /// <see cref="PvsSystem.SentHistorySize"/> ticks behind the current tick.
    /// </summary>
    public (GameTick Tick, List<PvsIndex> SentEnts)? Overflow;

    /// <summary>
    /// The client's current visibility mask.
    /// </summary>
    public int VisMask;

    /// <summary>
    /// The list that is currently being prepared for sending.
    /// </summary>
    public List<PvsIndex>? ToSend;

    /// <summary>
    /// The <see cref="ToSend"/> list from the previous tick. Also caches the current tick that the PVS leave message
    /// should belong to, in case the processing is ever run asynchronously with normal system/game ticking.
    /// </summary>
    public (GameTick ToTick, List<PvsIndex> PreviouslySent)? LastSent;

    /// <summary>
    /// Visible chunks, sorted by proximity to the client's viewers.
    /// </summary>
    public readonly List<(PvsChunk Chunk, float ChebyshevDistance)> Chunks = new();

    /// <summary>
    /// Unsorted set of visible chunks. Used to construct the <see cref="Chunks"/> list.
    /// </summary>
    public readonly HashSet<PvsChunk> ChunkSet = new();

    /// <summary>
    /// Squared distance ta all of the visible chunks.
    /// </summary>
    public readonly List<float> ChunkDistanceSq = new();

    /// <summary>
    /// The client's current eyes/viewers.
    /// </summary>
    public Entity<TransformComponent, EyeComponent?>[] Viewers
        = Array.Empty<Entity<TransformComponent, EyeComponent?>>();

    /// <summary>
    /// If true, the client has explicitly requested a full state. Unlike the first state, we will send them all data,
    /// not just data that cannot be implicitly inferred from entity prototypes.
    /// </summary>
    public bool RequestedFull = false;

    /// <summary>
    /// The earliest time the client may request another full state.
    /// </summary>
    public TimeSpan FullStateRequestCooldownEnd;

    /// <summary>
    /// List of entity states to send to the client.
    /// </summary>
    public readonly List<EntityState> States = new();

    /// <summary>
    /// Information about the current number of entities that are being sent to the player this tick. Used to enforce
    /// pvs budgets.
    /// </summary>
    public PvsBudget Budget;

    /// <summary>
    /// <see cref="PvsBudget.EnteringSent"/> from the last state sent to this player.
    /// </summary>
    public int LastEnteringSent;

    /// <summary>
    /// The tick of the last acknowledged game state.
    /// </summary>
    public GameTick LastReceivedAck;

    /// <summary>
    /// Start tick for the time window of data that has to be sent to this player.
    /// </summary>
    public GameTick FromTick;

    // TODO PVS support this properly. I.e., add a command, and remove from _seenAllEnts
    public bool DisableCulling;

    /// <summary>
    /// List of entities that have left the player's view this tick.
    /// </summary>
    public readonly List<NetEntity> LeftView = new();

    /// <summary>
    /// List of chunk entities that have left the player's view this tick.
    /// </summary>
    public readonly List<NetEntity> LeftViewChunkEntities = new();

    public readonly List<SessionState> PlayerStates = new();

    /// <summary>
    /// Entities deleted since <see cref="FromTick"/> sent with the current game state.
    /// </summary>
    public readonly List<NetEntity> Deletions = new();

    /// <summary>
    /// Deleted entities that this session was sent, with the tick they were deleted on. Entries are removed once the
    /// session acks a later tick.
    /// </summary>
    public readonly List<(GameTick Tick, NetEntity Entity)> DeletionHistory = new();

    /// <summary>
    /// Whether this session was sent states with culling disabled since its PVS data was last cleared.
    /// </summary>
    /// <remarks>
    /// Those states don't record which entities were sent so every deletion has to be treated as one the session saw.
    /// </remarks>
    public bool SentUnculled;
    public uint LastMessage;
    public uint LastInput;

    /// <summary>
    /// The serialized game state object. Null if there is no state waiting to be sent.
    /// </summary>
    public MemoryStream? StateStream;

    /// <summary>
    /// <see cref="_stateBuffer"/> gets replaced once states fit in this many bytes again. This is to stop temporary large states inflating memory forever.
    /// </summary>
    internal const int MaxIdleStateBuffer = 256 * 1024;

    /// <summary>
    /// Backing stream for <see cref="StateStream"/>, reused for every state sent to this player.
    /// </summary>
    private MemoryStream _stateBuffer = new();

    /// <summary>
    /// Get an empty stream to serialize the next state into. The previous state must have been sent already.
    /// </summary>
    public MemoryStream GetStateBuffer()
    {
        // Get a new one so we don't inflate memory forever.
        if (_stateBuffer.Capacity > MaxIdleStateBuffer && _stateBuffer.Length <= MaxIdleStateBuffer)
            _stateBuffer = new MemoryStream();

        _stateBuffer.SetLength(0);
        return _stateBuffer;
    }

    /// <summary>
    /// Whether we should force reliable sending of the <see cref="MsgState"/>.
    /// </summary>
    public bool ForceSendReliably { get; set; }

    /// <summary>
    /// Clears all stored game state data. This should only be used after the game state has been serialized.
    /// </summary>
    public void ClearState()
    {
        PlayerStates.Clear();
        Deletions.Clear();
        Chunks.Clear();
        ChunkSet.Clear();
        States.Clear();
    }
}

/// <summary>
/// Class for storing session-specific information about when an entity was last sent to a player.
/// </summary>
/// <remarks>
/// Size is padded to 16 bytes so
/// </remarks>
[StructLayout(LayoutKind.Sequential, Size = 16)]
internal struct PvsData
{
    /// <summary>
    /// Tick at which this entity was last sent to a player.
    /// </summary>
    public GameTick LastSeen;

    /// <summary>
    /// Tick at which an entity last left a player's PVS view.
    /// </summary>
    public GameTick LastLeftView;

    /// <summary>
    /// Stores the last tick at which a given entity was acked by a player. Used to avoid re-sending the whole entity
    /// state when an item re-enters PVS. This is only the same as the player's last acked tick if the entity was
    /// present in that state.
    /// </summary>
    public GameTick EntityLastAcked;
}

/// <summary>
/// Specialized struct with the same size as <see cref="PvsData"/> that is used to store metadata in the pinned PVsData array
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 16)]
internal struct PvsMetadata
{
    /// <summary>
    /// Tick at which this entity was last sent to a player.
    /// </summary>
    public NetEntity NetEntity;

    public GameTick LastModifiedTick;

    // TODO PVS maybe store as int?
    // Theres extra space anyways, and the mask checks always need to convert to an int first, so it'd probably be faster too.
    public ushort VisMask;
    private byte _flags;

    /// <summary>
    /// Flag for whether this entity is a chunk entity and should we special-case its detachment.
    /// </summary>
    public bool IsChunkEntity
    {
        get => (_flags & 0x80) != 0;
        set => _flags = value ? (byte) (_flags | 0x80) : (byte) (_flags & ~0x80);
    }

    public EntityLifeStage LifeStage
    {
        get => (EntityLifeStage) (_flags & 0x7F);
        set => _flags = (byte) (((byte) value & 0x7F) | (_flags & 0x80));
    }

#if DEBUG
    // This struct is padded to a size of 16 so it's aligned to cache boundaries nicely.
    // We have this extra space that isn't being used,
    // so I'm opting to use them to make debugging the free list easier.
    // "Marker" overlaps with the field used by the free list (which occupies the unused memory of PvsMetadata).
    // So we set it to a bogus value and BAM! Errors are obvious!
    private byte Pad0;
    public uint Marker;
#endif

    [Conditional("DEBUG")]
    public void Validate(MetaDataComponent comp)
    {
        DebugTools.AssertEqual(NetEntity, comp.NetEntity);
        DebugTools.AssertEqual(VisMask, comp.VisibilityMask);
        DebugTools.Assert(LifeStage == comp.EntityLifeStage);
        DebugTools.Assert(LastModifiedTick == comp.EntityLastModifiedTick || LastModifiedTick.Value == 0);
    }
}

[StructLayout(LayoutKind.Sequential, Size = 16)]
internal struct PvsMetadataFreeLink
{
#if DEBUG
    static unsafe PvsMetadataFreeLink()
    {
        DebugTools.Assert(sizeof(PvsMetadataFreeLink) == sizeof(PvsMetadata));
    }
#endif

    public int Pad0;
    public int Pad1;
    public int Pad2;
    // We offset the NextFree to be at the end of the struct.
    // This is so that it overlaps with the debug Marker field of PvsMetadata instead of real data.
    public PvsIndex NextFree;
}

/// <summary>
/// Struct for storing information about the current number of entities that are being sent to the player this tick.
/// Used to enforce pvs budgets.
/// </summary>
internal struct PvsBudget
{
    public int NewLimit;
    public int EnterLimit;
    public int DirtyCount;
    public int EnterCount;
    public int NewCount;

    /// <summary>
    /// Most entering entities the client can have unacknowledged at once. Entering entities are resent in every state
    /// until the client acks one containing them, so without this a burst of them grows states with the client's ping.
    /// </summary>
    public int UnackedEnterLimit;

    /// <summary>
    /// Entering entities sent in the previous state. Those that are still unacknowledged get resent this tick.
    /// </summary>
    public int UnackedEnterCarried;

    /// <summary>
    /// Entering entities sent so far this tick, including resends.
    /// </summary>
    public int EnteringSent;
}
