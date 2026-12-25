using System.Reflection;
using Moq;
using NUnit.Framework;
using Robust.Shared.ContentPack;

namespace Robust.Shared.Tests.ContentPack;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[TestOf(typeof(ModLoaderExt))]
internal sealed class ModLoaderExtTest
{
    private delegate void ContentDelegate();

    [Test]
    [TestCase(typeof(ModLoaderExtTest), true)]
    [TestCase(typeof(ContentDelegate), false)]
    [TestCase(typeof(Action), false)]
    public void TestContentTypeAccess(Type type, bool allowed)
    {
        var modLoader = new Mock<IModLoader>();
        modLoader.Setup(m => m.IsContentAssembly(It.IsAny<Assembly>())).Returns(true);

        Assert.That(modLoader.Object.IsContentTypeAccessAllowed(type), Is.EqualTo(allowed));
    }
}
