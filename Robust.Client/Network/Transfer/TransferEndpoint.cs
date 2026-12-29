using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using Robust.Shared.Network.Transfer;

namespace Robust.Client.Network.Transfer;

/// <summary>
/// Validates the endpoint that a server tells us to connect to for the transfer channel.
/// </summary>
/// <remarks>
/// The endpoint can be on a different host than the game server, e.g. due to a reverse proxy.
/// But a server shouldn't be able to make us connect to arbitrary services on our own machine or network.
/// </remarks>
internal static class TransferEndpoint
{
    public static bool TryParse(string url, [NotNullWhen(true)] out Uri? uri)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out uri)
               && uri.Scheme is "ws" or "wss"
               && uri.UserInfo == ""
               && uri.Query == ""
               && uri.Fragment == ""
               && uri.AbsolutePath.EndsWith(TransferImplWebSocket.ApiPath, StringComparison.Ordinal);
    }

    /// <summary>
    /// Check that an address isn't less public than the address of the game server.
    /// </summary>
    public static bool IsAddressAllowed(IPAddress address, IPAddress server)
    {
        address = Unmap(address);
        server = Unmap(server);

        return address.Equals(server) || GetScope(address) <= GetScope(server);
    }

    private static IPAddress Unmap(IPAddress address)
    {
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    private static Scope GetScope(IPAddress address)
    {
        // Connecting to the "any" address connects to loopback on some platforms.
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6Any))
            return Scope.Loopback;

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal || address.IsIPv6Multicast
                ? Scope.Private
                : Scope.Public;
        }

        var bytes = address.GetAddressBytes();
        return (bytes[0], bytes[1]) switch
        {
            (0, _) => Scope.Loopback,
            (10, _) => Scope.Private,
            (100, >= 64 and < 128) => Scope.Private,
            (169, 254) => Scope.Private,
            (172, >= 16 and < 32) => Scope.Private,
            (192, 168) => Scope.Private,
            (>= 224, _) => Scope.Private,
            _ => Scope.Public
        };
    }

    private enum Scope : byte
    {
        Public,
        Private,
        Loopback
    }
}
