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
using Robust.Shared.ContentPack;

namespace Robust.Serialization.Generator.Tests;

/// <summary>
/// An extended version of <see cref="CSharpSourceGeneratorTest{TGenerator, TVerifier}"/> that compiles
/// the generated code and enables further testing of the compiled code.
/// </summary>
/// <typeparam name="TGenerator">The source generator to be run by the test.</typeparam>
public sealed class RobustSourceGeneratorTest<TGenerator> : CSharpSourceGeneratorTest<TGenerator, DefaultVerifier>
    where TGenerator : IIncrementalGenerator, new()
{
    /// <summary>
    /// A delegate that can be used to perform additional checks on the compiled assembly.
    /// </summary>
    public Action<AssemblyLoadContext, Assembly>? InspectAssembly;

    /// <summary>
    /// Constructs a runnable test of <typeparamref name="TGenerator"/> using the specified input.
    /// </summary>
    /// <param name="source">CSharp code to use as input to the source generator.</param>
    public RobustSourceGeneratorTest([StringSyntax("C#")] string source, (string Filename, string Code)? result = null)
    {
        // TODO - This should just use ReferenceAssemblies.Net.Net100
        // but first we need to update the Microsoft.CodeAnalysis.Testing package.
        // For now, just manually define it.
        ReferenceAssemblies = new ReferenceAssemblies(
            targetFramework: "net10.0",
            referenceAssemblyPackage: new PackageIdentity("Microsoft.NETCore.App.Ref", "10.0.0"),
            referenceAssemblyPath: Path.Combine("ref", "net10.0")
        );

        TestCode = source;

        // Add a reference to Robust.Shared so we can use Components, serialization, etc.
        TestState.AdditionalReferences.Add(AppDomain.CurrentDomain.GetAssemblyByName("Robust.Shared"));

        // Add the expected result source text, if specified.
        if (result.HasValue)
            TestState.GeneratedSources.Add(result.Value);
    }

    /// <inheritdoc/>
    protected override async Task RunImplAsync(CancellationToken cancellationToken)
    {
        // We may not care about verifying the actual generated source text - it's arguably an implementation detail.
        // So we make it optional.
        // If the user does care though, we can let the base test class handle verification.
        if (TestState.GeneratedSources.Count > 0)
        {
            await base.RunImplAsync(cancellationToken);
        }
        await Run(this, InspectAssembly, cancellationToken);
    }

    private static async Task Run(
        RobustSourceGeneratorTest<TGenerator> test,
        Action<AssemblyLoadContext, Assembly>? inspectAction,
        CancellationToken cancellationToken)
    {
        using var assemblyStream = await CompileAssembly(test, cancellationToken);

        // Create a temporary ALC to contain our compiled assembly and its dependencies.
        var alc = new AssemblyLoadContext("RobustSourceGeneratorTestALC", isCollectible: true);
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
            // Load our compiled assembly into our test ALC.
            var assembly = alc.LoadFromStream(assemblyStream);

            // Run additional checks on the compiled assembly.
            if (inspectAction is not null)
                inspectAction(alc, assembly);
        }
        finally
        {
            // Dispose of our ALC and free up memory.
            alc.Unload();
        }
    }

    private static async Task<MemoryStream> CompileAssembly(
        RobustSourceGeneratorTest<TGenerator> test,
        CancellationToken cancellationToken)
    {
        // Construct the project definition for our test assembly.
        var primaryProject = new EvaluatedProjectState(test.TestState, test.ReferenceAssemblies);
        var additionalProjects = test.TestState.AdditionalProjects.Values
            .Select(additionalProject => new EvaluatedProjectState(additionalProject, test.ReferenceAssemblies))
            .ToImmutableArray();

        var project = await test.CreateProjectImplAsync(primaryProject, additionalProjects, cancellationToken);
        var compilation = await project.GetCompilationAsync(cancellationToken);
        Assert.That(compilation, Is.Not.Null);

        // Construct an instance of our source generator.
        var generator = new TGenerator().AsSourceGenerator();
        var driver = (GeneratorDriver)CSharpGeneratorDriver.Create(generator);
        // Run the source generator and add the results into our test compilation.
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var newCompilation, out var diagnostic, cancellationToken);

        // Emit our compiled assembly as IL into a readable stream.
        var outputStream = new MemoryStream();
        var result = newCompilation.Emit(outputStream, cancellationToken: cancellationToken);
        // Make sure compilation succeeded; report any errors.
        Assert.That(result.Success, $"Compilation failed: {string.Join(Environment.NewLine, result.Diagnostics)}");

        outputStream.Seek(0, SeekOrigin.Begin);
        return outputStream;
    }
}
