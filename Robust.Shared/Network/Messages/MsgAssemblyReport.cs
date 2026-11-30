using System;
using Lidgren.Network;
using Robust.Shared.Serialization;

namespace Robust.Shared.Network.Messages;

/// <summary>
/// Sent by the server to ask a client which assemblies are loaded in its process.
/// </summary>
public sealed class MsgAssemblyReportRequest : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Core;

    /// <summary>
    /// Echoed back by the client, so a reply can be matched to the request it answers.
    /// </summary>
    public int Nonce;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Nonce = buffer.ReadInt32();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Nonce);
    }
}

/// <summary>
/// A client's answer to <see cref="MsgAssemblyReportRequest"/>: the simple names of the assemblies loaded in its process.
/// </summary>
public sealed class MsgAssemblyReport : NetMessage
{
    /// <summary>
    /// The most names a report may carry; anything longer is rejected as malformed.
    /// </summary>
    public const int MaxAssemblies = 4096;

    public override MsgGroups MsgGroup => MsgGroups.Core;

    public int Nonce;

    public string[] Assemblies = Array.Empty<string>();

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Nonce = buffer.ReadInt32();
        var count = buffer.ReadVariableInt32();
        if (count < 0 || count > MaxAssemblies)
            throw new InvalidOperationException($"Assembly report has {count} entries, more than the allowed {MaxAssemblies}.");

        Assemblies = new string[count];
        for (var i = 0; i < count; i++)
        {
            Assemblies[i] = buffer.ReadString();
        }
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Nonce);
        buffer.WriteVariableInt32(Assemblies.Length);
        foreach (var name in Assemblies)
        {
            buffer.Write(name);
        }
    }
}
