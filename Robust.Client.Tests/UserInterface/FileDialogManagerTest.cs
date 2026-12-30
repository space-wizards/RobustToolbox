using Moq;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Robust.Client.Tests.UserInterface;

[TestFixture]
[TestOf(typeof(FileDialogManager))]
internal sealed class FileDialogManagerTest
{
    private string _root = default!;
    private string _picked = default!;

    [SetUp]
    public void Setup()
    {
        _root = Directory.CreateTempSubdirectory("rt_file_dialog_").FullName;
        Directory.CreateDirectory(Path.Combine(_root, "picked"));
        Directory.CreateDirectory(Path.Combine(_root, "other"));
        // Unix only resolves ".." through folders that exist.
        if (!OperatingSystem.IsWindows())
            Directory.CreateDirectory(Path.Combine(_root, "picked", "save."));

        _picked = Path.Combine(_root, "picked", "save");
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(_root, true);
    }

    [Test]
    [TestCase("yml", "save.yml")]
    [TestCase("tar.gz", "save.tar.gz")]
    [TestCase("", "save")]
    [TestCase("*", "save")]
    [TestCase("/../../other/file.bat", "save")]
    [TestCase("\\..\\..\\other\\file.bat", "save")]
    [TestCase("yml:stream", "save")]
    public async Task TestAppendExtension(string extension, string expected)
    {
        await Save([extension]);

        AssertOnlyFile(expected);
    }

    [Test]
    public async Task TestChangeExtensionWhileOpen()
    {
        var extensions = new List<string> { "yml" };

        await Save(extensions, () => extensions[0] = "bat");

        AssertOnlyFile("save.yml");
    }

    private async Task Save(IReadOnlyList<string> extensions, Action? whileOpen = null)
    {
        var dialog = new Mock<IFileDialogManagerImplementation>();
        dialog.Setup(d => d.SaveFile(It.IsAny<FileDialogFilters?>()))
            .Callback(() => whileOpen?.Invoke())
            .ReturnsAsync((_picked, 0));

        var clyde = new Mock<IClydeInternal>();
        clyde.Setup(c => c.FileDialogImpl).Returns(dialog.Object);

        var filters = new FileDialogFilters(new FileDialogFilters.Group(extensions));
        var result = await new FileDialogManager(clyde.Object).SaveFile(filters, appendExtension: true);

        Assert.That(result, Is.Not.Null);
        await result!.Value.Item1.DisposeAsync();
    }

    private void AssertOnlyFile(string name)
    {
        var files = Directory.GetFiles(_root, "*", SearchOption.AllDirectories);
        Assert.That(files, Is.EqualTo(new[] { Path.Combine(_root, "picked", name) }));
    }
}
