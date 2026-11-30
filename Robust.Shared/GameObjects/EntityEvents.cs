using System;
using Robust.Shared.Player;
using Robust.Shared.Serialization;

namespace Robust.Shared.GameObjects;

public interface IEntityEventSubscriber;

public delegate void EntityEventHandler<in T>(T ev);
public delegate void EntityEventRefHandler<T>(ref T ev);
public delegate void EntitySessionEventHandler<in T>(T msg, EntitySessionEventArgs args);

[Obsolete("Add [Serializable, NetSerializable] attribute to the message manually instead in case if serialization is required")]
[Serializable, NetSerializable]
public abstract class EntityEventArgs;

[Obsolete("Use IHandleableEvent instead")]
[Serializable, NetSerializable]
public abstract class HandledEntityEventArgs : EntityEventArgs
{
    /// <summary>
    ///     If this message has already been "handled" by a previous system.
    /// </summary>
    public bool Handled { get; set; }
}

[Obsolete("Use ICancellableEvent instead")]
[Serializable, NetSerializable]
public abstract class CancellableEntityEventArgs : EntityEventArgs
{
    /// <summary>
    ///     Whether this even has been canceled.
    /// </summary>
    public bool Cancelled { get; private set; }

    /// <summary>
    ///     Cancels the event.
    /// </summary>
    public void Cancel() => Cancelled = true;

    /// <summary>
    ///     Uncancels the event. Don't call this unless you know what you're doing.
    /// </summary>
    public void Uncancel() => Cancelled = false;
}

/// <summary>
///     An event that should be handled only once by a certain system.
/// </summary>
public interface IHandleableEvent
{
    /// <summary>
    ///     If this event has already been "handled" by a previous system.
    /// </summary>
    public bool Handled { get; set; }
}

/// <summary>
///     An event that can be canceled to prevent something from being executed.
/// </summary>
public interface ICancellableEvent
{
    /// <summary>
    ///     Whether this event has been canceled.
    /// </summary>
    public bool Cancelled { get; set; }

    /// <summary>
    ///     Cancels the event.
    /// </summary>
    public void Cancel() => Cancelled = true;

    /// <summary>
    ///     Uncancels the event.
    /// </summary>
    public void Uncancel() => Cancelled = false;
}

public readonly record struct EntitySessionEventArgs(ICommonSession SenderSession);

internal readonly record struct EntitySessionMessage<T>(EntitySessionEventArgs EventArgs, T Message);
