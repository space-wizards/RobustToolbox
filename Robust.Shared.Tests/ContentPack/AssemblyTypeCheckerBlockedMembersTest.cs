using Moq;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.IoC;
using Robust.Shared.Log;

namespace Robust.Shared.Tests.ContentPack;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[TestOf(typeof(AssemblyTypeChecker))]
internal sealed class AssemblyTypeCheckerBlockedMembersTest
{
    /// <summary>
    /// Every entry in Sandbox.yml's BlockedMembers must resolve to a real type and member
    /// </summary>
    [Test]
    public void BlockedMembersAllResolve()
    {
        // Referencing a type ensures Robust.Shared is loaded into the app domain.
        Assert.That(typeof(IoCManager).Assembly, Is.Not.Null);

        var unresolved = AssemblyTypeChecker.FindUnresolvedBlockedMembers(Mock.Of<ISawmill>());

        Assert.That(unresolved, Is.Empty);
    }
}
