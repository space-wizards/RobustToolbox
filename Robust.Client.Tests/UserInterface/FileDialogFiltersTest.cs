using System;
using System.IO;
using NUnit.Framework;
using Robust.Client.UserInterface;

namespace Robust.Client.Tests.UserInterface;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[TestOf(typeof(FileDialogFilters))]
public sealed class FileDialogFiltersTest
{
    [TestCase("txt")]
    [TestCase("yml")]
    [TestCase("png")]
    [TestCase("tar-gz")]
    [TestCase("c_1")]
    [TestCase("*")]
    [TestCase("")]
    public void TestGroupAcceptsValidExtensions(string ext)
    {
        var group = new FileDialogFilters.Group(ext);
        Assert.That(group.Extensions, Is.EqualTo(new[] { ext }));
    }

    [TestCase("../exe")]
    [TestCase("a/b")]
    [TestCase("a\\b")]
    [TestCase("a.b")]
    [TestCase("a:b")]
    [TestCase(".exe")]
    [TestCase("txt ")]
    [TestCase("txt\n")]
    [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void TestGroupRejectsInvalidExtensions(string ext)
    {
        Assert.That(() => new FileDialogFilters.Group(ext), Throws.ArgumentException);
    }

    [Test]
    public void TestGroupRejectsNullExtension()
    {
        Assert.That(() => new FileDialogFilters.Group(new string[] { null! }), Throws.ArgumentNullException);
    }

    [Test]
    public void TestAppendExtensionUsesValidDefaultAndSkipsEmpty()
    {
        var baseName = Path.Combine(Path.GetTempPath(), $"rt_fd_test_{Guid.NewGuid():N}");

        var ymlFilters = new FileDialogFilters(new FileDialogFilters.Group("yml"));
        Assert.That(FileDialogManager.AppendExtension(baseName, ymlFilters, 0), Is.EqualTo($"{baseName}.yml"));

        var emptyFilters = new FileDialogFilters(new FileDialogFilters.Group(""));
        Assert.That(FileDialogManager.AppendExtension(baseName, emptyFilters, 0), Is.EqualTo(baseName));
    }
}
