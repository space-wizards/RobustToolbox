using System;
using Robust.Shared.Analyzers;

namespace Robust.Client.UserInterface.XAML.Proxy;

/// <summary>
/// Reexport the Populate method of <see cref="IXamlProxyManager"/> and nothing else.
/// </summary>
[NotContentImplementable]
public interface IXamlProxyHelper
{
    bool Populate(Type t, object o);
}
