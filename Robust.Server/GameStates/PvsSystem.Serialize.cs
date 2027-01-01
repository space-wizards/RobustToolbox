using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Prometheus;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Player;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Robust.Server.GameStates;

internal sealed partial class PvsSystem
{
    [Dependency] private IRobustSerializer _serializer = default!;

    /// <summary>
    /// Get and serialize <see cref="GameState"/> objects for each player. Compressing & sending the states is done later.
    /// </summary>
    private void SerializeStates()
    {
        using var _ = Histogram.WithLabels("Serialize States").NewTimer();
        var opts = new ParallelOptions {MaxDegreeOfParallelism = _parallelMgr.ParallelProcessCount};
        _oldestAck = GameTick.MaxValue.Value;
        Parallel.For(-1, _sessions.Length, opts, SerializeState);
    }

    /// <summary>
    /// Get and serialize a <see cref="GameState"/> for a single session (or update the current replay).
    /// </summary>
    private void SerializeState(int i)
    {
        try
        {
            var guid = i >= 0 ? _sessions[i].Session.UserId.UserId : default;
            ServerGameStateManager.PvsEventSource.Log.WorkStart(_gameTiming.CurTick.Value, i, guid);

            if (i >= 0)
                SerializeSessionState(_sessions[i]);
            else
                _replay.Update();

            ServerGameStateManager.PvsEventSource.Log.WorkStop(_gameTiming.CurTick.Value, i, guid);
        }
        catch (Exception e) // Catch EVERY exception
        {
            var source = i >= 0 ? _sessions[i].Session.ToString() : "replays";
            Log.Log(LogLevel.Error, e, $"Caught exception while serializing game state for {source}.");
#if !EXCEPTION_TOLERANCE
            throw;
#endif
        }
    }

    /// <summary>
    /// Get and serialize a <see cref="GameState"/> for a single session.
    /// </summary>
    private void SerializeSessionState(PvsSession data)
    {
        try
        {
            var state = ComputeSessionState(data);
            InterlockedHelper.Min(ref _oldestAck, data.FromTick.Value);
            DebugTools.AssertEqual(data.StateStream, null);

            // PVS benchmarks use dummy sessions.
            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            if (data.Session.Channel is not DummyChannel)
            {
                // Only set StateStream on success so we never send a partial state.
                var stream = data.GetStateBuffer();
                try
                {
                    _serializer.SerializeDirect(stream, state);
                }
                catch (Exception)
                {
                    if (!RemoveFailedComponents(data))
                        throw;

                    stream.SetLength(0);
                    _serializer.SerializeDirect(stream, state);
                }

                data.StateStream = stream;
            }
        }
        finally
        {
            ClearSessionState(data);
        }
    }

    /// <summary>
    /// Slow path for when a state fails to serialize. Removes the component states responsible so the rest can still be sent.
    /// </summary>
    private bool RemoveFailedComponents(PvsSession data)
    {
        var removed = false;
        foreach (var state in data.States)
        {
            if (state.ComponentChanges.Value is not List<ComponentChange> changes)
                continue;

            for (var i = changes.Count - 1; i >= 0; i--)
            {
                var change = changes[i];
                if (change.State == null)
                    continue;

                try
                {
                    _serializer.Serialize(Stream.Null, change.State);
                }
                catch (Exception e)
                {
                    var name = EntityManager.ComponentFactory.GetComponentName(change.NetID);
                    Log.Log(LogLevel.Error, e, $"Failed to serialize {name} on {ToPrettyString(GetEntity(state.NetEntity))} for {data.Session}, skipping it.");
                    changes.RemoveAt(i);
                    removed = true;
                }
            }
        }

        return removed;
    }
}
