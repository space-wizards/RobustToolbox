extern alias SerializationGenerator;

using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Testing.Model;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Robust.Serialization.Generator.Tests;

public sealed class SerializationGeneratorTest : CSharpSourceGeneratorTest<SerializationGenerator::Robust.Serialization.Generator.Generator, DefaultVerifier>
{
    /// <summary>
    /// A delegate that can be used to perform additional checks on the compiled assembly.
    /// </summary>
    public Action<AssemblyLoadContext, Assembly>? InspectAssembly;

    public SerializationGeneratorTest([StringSyntax("C#")] string source)
    {
        // This should just use ReferenceAssemblies.Net.Net100
        // but first we need to update the Microsoft.CodeAnalysis.Testing package.
        // For now, just manually define it.
        ReferenceAssemblies = new ReferenceAssemblies(
            targetFramework: "net10.0",
            referenceAssemblyPackage: new PackageIdentity("Microsoft.NETCore.App.Ref", "10.0.0"),
            referenceAssemblyPath: Path.Combine("ref", "net10.0")
        );

        TestCode = source;
        TestState.AdditionalReferences.Add(typeof(Component).Assembly.Location);
    }

    protected override Task RunImplAsync(CancellationToken cancellationToken)
    {
        return Run(this, InspectAssembly);
    }

    private static async Task Run(SerializationGeneratorTest test, Action<AssemblyLoadContext, Assembly>? inspectAction)
    {
        using var assemblyStream = await CompileAssembly(test);
        var alc = new AssemblyLoadContext("dummy", isCollectible: true);
        alc.Resolving += (alc, name) =>
        {
            try
            {
                // We want to use the default ALC's assemblies for Robust.Shared and friends
                // so that we have symbol equality between our compiled code and the test.
                // Otherwise, our attributes and inherited types will be considered different
                // and SerializationManager will complain about (our) Component not
                // implementing (the default) IComponent.
                // So for any unresolved assemblies, fall back to the default ALC.
                return AssemblyLoadContext.Default.LoadFromAssemblyName(name);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        };
        try
        {
            var assembly = alc.LoadFromStream(assemblyStream);

            // Run additional checks on the compiled assembly.
            if (inspectAction is not null)
                inspectAction(alc, assembly);
        }
        finally
        {
            alc.Unload();
        }
    }

    private static async Task<MemoryStream> CompileAssembly(SerializationGeneratorTest test)
    {
        var primaryProject = new EvaluatedProjectState(test.TestState, test.ReferenceAssemblies);
        var additionalProjects = test.TestState.AdditionalProjects.Values
            .Select(additionalProject => new EvaluatedProjectState(additionalProject, test.ReferenceAssemblies))
            .ToImmutableArray();

        var project = await test.CreateProjectImplAsync(primaryProject, additionalProjects, TestContext.CurrentContext.CancellationToken);
        var compilation = await project.GetCompilationAsync();
        Assert.That(compilation, Is.Not.Null);

        var generator = new SerializationGenerator::Robust.Serialization.Generator.Generator().AsSourceGenerator();
        var driver = (GeneratorDriver)CSharpGeneratorDriver.Create(generator);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var newCompilation, out var diagnostics);

        var outputStream = new MemoryStream();
        var result = newCompilation.Emit(outputStream);
        Assert.That(result.Success, $"Compilation failed: {string.Join(Environment.NewLine, result.Diagnostics)}");

        outputStream.Seek(0, SeekOrigin.Begin);
        return outputStream;
    }
}
