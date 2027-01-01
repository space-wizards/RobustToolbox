using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Moq;
using NUnit.Framework;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.ContentPack;
using Robust.Shared.IoC;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Utility;

namespace Robust.UnitTesting.Shared.Serialization.SerializationTests;

[TestFixture]
[NonParallelizable]
internal sealed class SandboxInstantiationTest : OurSerializationTest
{
    protected override void OverrideIoC()
    {
        base.OverrideIoC();

        var modLoader = new Mock<IModLoaderInternal>();
        modLoader.Setup(m => m.SandboxingEnabled).Returns(true);
        IoCManager.RegisterInstance<IModLoaderInternal>(modLoader.Object, true);
    }

    [Test]
    [TestCase(typeof(DependencyCollection))]
    [TestCase(typeof(ModLoader))]
    [TestCase(typeof(NetManager))]
    [TestCase(typeof(HttpClientHolder))]
    [TestCase(typeof(System.Net.Http.HttpClientHandler))]
    public void ReadBlocked(Type type)
    {
        Assert.That(() => Serialization.Read(type, new ValueDataNode("")),
            Throws.InstanceOf<SandboxArgumentException>()
                .Or.InnerException.InstanceOf<SandboxArgumentException>());
    }

    [Test]
    public void CopyBlocked()
    {
        Assert.Throws<SandboxArgumentException>(() =>
            Serialization.CreateCopy(new DependencyCollection(), notNullableOverride: true));
    }

    [Test]
    public void CopyAllowed()
    {
        Assert.That(Serialization.CreateCopy(new List<int> { 1 }, notNullableOverride: true), Is.EqualTo(new[] { 1 }));
        Assert.That(Serialization.CreateCopy(new HashSet<int> { 1 }, notNullableOverride: true), Is.EqualTo(new[] { 1 }));
        Assert.That(Serialization.CreateCopy(new Dictionary<int, int> { { 1, 2 } }, notNullableOverride: true), Has.Count.EqualTo(1));
        Assert.That(Serialization.CreateCopy(new ComponentRegistry(), notNullableOverride: true), Is.Empty);
        Assert.That(Serialization.CreateCopy(FormattedMessage.FromUnformatted("a"), notNullableOverride: true).ToString(), Is.EqualTo("a"));
        Assert.That(Serialization.CreateCopy(new Regex("a"), notNullableOverride: true).ToString(), Is.EqualTo("a"));
    }

    [Test]
    public void ReadAllowed()
    {
        var node = new ValueDataNode("a");
        Assert.That(Serialization.Read<FormattedMessage>(node, notNullableOverride: true).ToString(), Is.EqualTo("a"));
        Assert.That(Serialization.Read<Regex>(node, notNullableOverride: true).ToString(), Is.EqualTo("a"));
    }

    [Test]
    public void DataDefinitionAllowed()
    {
        var node = new MappingDataNode { { "path", new ValueDataNode("/Audio/test.ogg") } };
        var sound = Serialization.Read<SoundPathSpecifier>(node, notNullableOverride: true);
        Assert.That(sound.Path.ToString(), Is.EqualTo("/Audio/test.ogg"));
    }
}
