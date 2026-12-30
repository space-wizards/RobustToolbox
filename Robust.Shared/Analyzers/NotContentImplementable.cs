using System;

namespace Robust.Shared.Analyzers;

/// <summary>
///     Marker attribute specifying that content <b>must not</b> implement this interface itself.
/// </summary>
/// <remarks>
/// <para>
///     Interfaces with this attribute may have members added by the engine at any time,
///     so implementing them yourself would not be API-stable.
/// </para>
/// <para>
///     Content assemblies are rejected by the sandbox if they implement or inherit from an interface marked with this
///     attribute with <c>enforce</c> set to true. When <c>enforce</c> is
///     false, the attribute is only a hint and content implementations are allowed. The restriction
///     does not apply when the interface is implemented solely by a base class.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Interface)]
public sealed class NotContentImplementableAttribute(bool enforce = true) : Attribute
{
    public bool Enforce { get; } = enforce;
}
