using System;
using System.IO;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Robust.Shared.Tests.ContentPack;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[TestOf(typeof(WritableDirProvider))]
internal sealed class WritableDirProviderTest
{
    [Test]
    public void TestFindRejectsTraversalAndRootedPatterns()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"rt_wdp_test_{Guid.NewGuid():N}");
        var dirInfo = Directory.CreateDirectory(tempPath);

        try
        {
            Directory.CreateDirectory(Path.Combine(tempPath, "sub"));
            File.WriteAllText(Path.Combine(tempPath, "a.txt"), "a");
            File.WriteAllText(Path.Combine(tempPath, "sub", "b.txt"), "b");

            var provider = new WritableDirProvider(dirInfo, hideRootDir: true);

            Assert.That(() => provider.Find("../*"), Throws.InvalidOperationException);
            Assert.That(() => provider.Find("sub/../a.txt"), Throws.InvalidOperationException);
            Assert.That(() => provider.Find(Path.GetTempPath()), Throws.InvalidOperationException);
            Assert.That(() => provider.Find(Path.Combine(tempPath, "*")), Throws.InvalidOperationException);

            var (files, _) = provider.Find("sub/*");
            Assert.That(files, Is.EquivalentTo(new[] { new ResPath("/sub/b.txt") }));
        }
        finally
        {
            Directory.Delete(tempPath, recursive: true);
        }
    }
}
