using System.Diagnostics;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Robust.Shared.Toolshed.Errors;

/// <summary>
/// A player-owned invocation context had no live session. A null session means it's ran from the server console,
/// so for obvious reasons we don't want this to be true for a client context.
/// </summary>
public record DetachedSessionError : IConError
{
    public FormattedMessage DescribeInner()
    {
        return FormattedMessage.FromUnformatted("Your session is not ready to run commands.");
    }

    public string? Expression { get; set; }
    public Vector2i? IssueSpan { get; set; }
    public StackTrace? Trace { get; set; }
}
