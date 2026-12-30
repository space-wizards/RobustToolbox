using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Shared.Toolshed.Syntax;
using Robust.Shared.Toolshed.TypeParsers;
using Robust.Shared.Toolshed.TypeParsers.Math;

namespace Robust.UnitTesting.Shared.Toolshed;

// Find a silly little bug or a goof?
// Add a test here to make sure it doesn't come back.
internal sealed partial class ToolshedParserTest
{
    // Memorializing the fact I never fixed this shit in BQL reee
    [Test, TestOf(typeof(Quantity))]
    public async Task Bug_QuantityPercentage_BeforeTime()
    {
        await Server.WaitAssertion(() => AssertResult("val Quantity 50%", new Quantity(null, 0.5f)));
    }

    // Toolshed outputting the wrong error kind here, it should not be an unknown command error.
    [Test, TestOf(typeof(ValueRef<>))]
    public async Task Bug_ValueRefUnknownCommandError_08_22_2023()
    {
        await Server.WaitAssertion(() =>
        {
            ParseError<InvalidColor>("val Color 180deg");
        });
    }

    // Deeply nested generic types recursed without limit
    [Test, TestOf(typeof(TypeTypeParser))]
    public async Task Bug_DeepGenericType_StackOverflow()
    {
        const int depth = 10_000;
        var cmd = $"val {Repeat("List<", depth)}int{Repeat(">", depth)} []";

        await Server.WaitAssertion(() =>
        {
            ParseError<ParseNestingTooDeepError>(cmd);
            Assert.DoesNotThrow(() => GetCompletions(cmd));
        });
    }

    // Deeply nested blocks recursed without limit
    [Test, TestOf(typeof(ParserContext))]
    public async Task Bug_DeepBlocks_StackOverflow()
    {
        const int depth = 10_000;
        var cmd = $"{Repeat("i { ", depth)}i 1{Repeat(" }", depth)}";

        await Server.WaitAssertion(() =>
        {
            ParseError<ParseNestingTooDeepError>(cmd);
            Assert.DoesNotThrow(() => GetCompletions(cmd));
            Assert.DoesNotThrow(() => GetCompletions(Repeat("i { ", depth)));
        });
    }

    [Test, TestOf(typeof(MapBlockOutputParser))]
    public async Task Bug_NestedMaps_ExponentialParse()
    {
        const int depth = 40;
        var cmd = $"i 1 iota{Repeat(" map { iota", depth)}{Repeat(" }", depth)}";

        await Server.WaitAssertion(() =>
        {
            ParseError<ParseTooComplexError>(cmd);
            Assert.DoesNotThrow(() => GetCompletions(cmd));
            Assert.DoesNotThrow(() => GetCompletions($"i 1 iota{Repeat(" map { iota", depth)}"));
        });
    }

    // Reasonable nesting must still parse fine
    [Test, TestOf(typeof(ParserContext))]
    public async Task NestingWithinLimits()
    {
        await Server.WaitAssertion(() =>
        {
            ParseCommand("val List<List<List<int>>> [[[1]]]");
            AssertResult($"{Repeat("i { ", 16)}i 1{Repeat(" }", 16)}", 1);
            ParseCommand($"i 1 iota{Repeat(" map { iota", 6)}{Repeat(" }", 6)}");
        });
    }

    private static string Repeat(string s, int count) => string.Concat(Enumerable.Repeat(s, count));
}
