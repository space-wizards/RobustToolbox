using System.Runtime.CompilerServices;
using Robust.Shared.Toolshed.Errors;
using Robust.Shared.Utility;

namespace Robust.Shared.Toolshed.Syntax;

public sealed partial class ParserContext
{
    /// <summary>
    /// The maximum nesting depth of recursive parsing (commands inside blocks inside commands, generic type arguments,
    /// etc.) before parsing is aborted.
    /// </summary>
    public const int MaxNestingDepth = 64;

    /// <summary>
    /// The maximum number of recursive parse operations (command and type parses, including re-parses performed by
    /// parsers that need to look ahead) a single input may perform before parsing is aborted.
    /// </summary>
    /// <remarks>
    /// Some parsers parse a section of the input more than once. When nested, this can lead to exponential parsing
    /// time, which the depth limit alone does not bound sufficiently.
    /// </remarks>
    public const int MaxParseOperations = 2_000;

    /// <summary>
    /// Shared between a context and any sliced contexts derived from it, so that slicing can't be used to reset limits.
    /// </summary>
    private sealed class ParseLimitState
    {
        public int Depth;
        public int Operations;
    }

    private readonly ParseLimitState _limits;

    /// <summary>
    /// Attempts to enter a nested parse. If this returns true, the caller must call <see cref="ExitNested"/> once it is
    /// done. If this returns false, parsing must be aborted; <see cref="Error"/> will have been set unless generating completions.
    /// </summary>
    public bool TryEnterNested()
    {
        IConError? error = null;

        if (_limits.Depth >= MaxNestingDepth)
            error = new ParseNestingTooDeepError();
        else if (_limits.Operations >= MaxParseOperations)
            error = new ParseTooComplexError();
        else if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            error = new ParseNestingTooDeepError();

        if (error != null)
        {
            if (!GenerateCompletions)
            {
                Error ??= error;
                Error.Contextualize(Input, (Index, Index + 1));
            }

            return false;
        }

        _limits.Depth++;
        _limits.Operations++;
        return true;
    }

    public void ExitNested()
    {
        DebugTools.Assert(_limits.Depth > 0);
        _limits.Depth--;
    }
}

public sealed class ParseNestingTooDeepError : ConError
{
    public override FormattedMessage DescribeInner()
    {
        return FormattedMessage.FromUnformatted(
            $"Expression is nested too deeply. The maximum nesting depth is {ParserContext.MaxNestingDepth}.");
    }
}

public sealed class ParseTooComplexError : ConError
{
    public override FormattedMessage DescribeInner()
    {
        return FormattedMessage.FromUnformatted("Expression is too complex to parse.");
    }
}
