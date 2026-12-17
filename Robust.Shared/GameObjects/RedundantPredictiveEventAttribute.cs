using System;

namespace Robust.Shared.GameObjects;

/// <summary>
/// Marks a predictive event (see <see cref="IEntityManager.RaisePredictiveEvent{T}"/>) that the client raises every tick,
/// like an input command. Instead of going over the reliable channel once, it is sent unreliably together with the
/// input commands, and repeated until the server acknowledges it.
/// </summary>
/// <remarks>
/// Only has an effect while <see cref="CVars.NetInputRedundant"/> is enabled on the client. You should ideally only use this for timing-sensitive inputs like movement.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RedundantPredictiveEventAttribute : Attribute;
