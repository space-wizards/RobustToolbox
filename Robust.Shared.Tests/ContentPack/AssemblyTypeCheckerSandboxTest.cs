using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using Moq;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.Log;

namespace Robust.Shared.Tests.ContentPack;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[TestOf(typeof(AssemblyTypeChecker))]
internal sealed class AssemblyTypeCheckerSandboxTest
{
    [TestCase("Robust", "Robust", ExpectedResult = true)]
    [TestCase("Robust.Shared", "Robust", ExpectedResult = true)]
    [TestCase("Robust.Shared.IoC", "Robust", ExpectedResult = true)]
    [TestCase("Content", "Content", ExpectedResult = true)]
    [TestCase("Content.Client", "Content", ExpectedResult = true)]
    [TestCase("RobustBats", "Robust", ExpectedResult = false)]
    [TestCase("RobustBats.Test", "Robust", ExpectedResult = false)]
    [TestCase("ContentFarm", "Content", ExpectedResult = false)]
    [TestCase("ContentFarm.Test", "Content", ExpectedResult = false)]
    [TestCase("", "Content", ExpectedResult = false)]
    public bool TestMatchesNamespacePrefix(string ns, string prefix)
    {
        return AssemblyTypeChecker.MatchesNamespacePrefix(ns, prefix);
    }

    [Test]
    public void TestCheckAssemblyRejectsDisallowedNamespacePrefix()
    {
        using var stream = BuildTestAssembly("ContentTestNsPrefix", module =>
        {
            var type = module.DefineType("ContentFarm.BadType", TypeAttributes.Public | TypeAttributes.Class);
            type.CreateType();
        });

        var (ok, errors) = RunCheck(stream);
        Assert.That(ok, Is.False);
        Assert.That(errors, Has.Some.Contains("ContentFarm.BadType"));
    }

    [Test]
    public void TestCheckAssemblyRejectsDisallowedInterfaceOnLocalSubclass()
    {
        using var stream = BuildTestAssembly("ContentTestLocalSubclass", module =>
        {
            var baseType = module.DefineType("Content.LocalBase", TypeAttributes.Public | TypeAttributes.Class);
            var createdBase = baseType.CreateType();

            var derived = module.DefineType(
                "Content.LocalDerived",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Abstract,
                createdBase,
                new[] { typeof(IAsyncResult) });
            derived.CreateType();
        });

        var (ok, errors) = RunCheck(stream);
        Assert.That(ok, Is.False);
        Assert.That(errors, Has.Some.Contains("Implementing of interface not allowed"));
    }

    [Test]
    public void TestCheckAssemblyRejectsDisallowedGenericBaseType()
    {
        using var stream = BuildTestAssembly("ContentTestGenericBase", module =>
        {
            var type = module.DefineType(
                "Content.BadGenericDerived",
                TypeAttributes.Public | TypeAttributes.Class,
                typeof(Collection<int>));
            type.CreateType();
        });

        var (ok, errors) = RunCheck(stream);
        Assert.That(ok, Is.False);
        Assert.That(errors, Has.Some.Contains("Inheriting of type not allowed"));
    }

    [Test]
    public void TestCheckAssemblyAllowsEquatableImplementation()
    {
        using var stream = BuildTestAssembly("ContentTestEquatable", module =>
        {
            var type = module.DefineType(
                "Content.GoodEquatable",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Abstract);
            type.AddInterfaceImplementation(typeof(IEquatable<>).MakeGenericType(type));
            type.CreateType();
        });

        var (ok, errors) = RunCheck(stream);
        Assert.That(ok, Is.True, () => string.Join("\n", errors));
    }

    [Test]
    public void TestCheckAssemblyRejectsNotContentImplementableContentRoot()
    {
        using var stream = BuildTestAssembly("ContentTestContentRoot", module =>
        {
            var type = module.DefineType(
                "Content.BadRoot",
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Abstract,
                typeof(object),
                new[] { typeof(IContentRoot) });
            type.CreateType();
        });

        var (ok, errors) = RunCheck(stream);
        Assert.That(ok, Is.False);
        Assert.That(errors, Has.Some.Contains("IContentRoot"));
    }

    private static MemoryStream BuildTestAssembly(string name, Action<ModuleBuilder> define)
    {
        var ab = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var module = ab.DefineDynamicModule(name);
        define(module);

        var stream = new MemoryStream();
        ab.Save(stream);
        stream.Position = 0;
        return stream;
    }

    private static (bool Ok, List<string> Errors) RunCheck(Stream stream)
    {
        var messages = new List<string>();
        var sawmill = new Mock<ISawmill>();
        sawmill.Setup(s => s.Error(It.IsAny<string>())).Callback<string>(m => messages.Add(m));

        var checker = new AssemblyTypeChecker(sawmill.Object)
        {
            VerifyIL = false
        };

        var ok = checker.CheckAssembly(stream);
        return (ok, messages);
    }
}
