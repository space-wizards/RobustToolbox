using NUnit.Framework;
using Robust.Xaml;

namespace Robust.Xaml.Tests;

[TestFixture]
public sealed class XamlAotCompilerDiagnosticTests
{
    static readonly string FixtureProjectDir =
        Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "Fixtures", "UnresolvedNamespace"));

    static readonly string FixtureAssemblyPath =
        Path.Combine(FixtureProjectDir, "bin", "Debug", "net10.0", "UnresolvedNamespace.dll");

    static readonly string ReferencesListPath =
        Path.Combine(FixtureProjectDir, "obj", "Debug", "net10.0", "test-references.txt");

    [OneTimeSetUp]
    public void BuildFixture()
    {
        if (File.Exists(FixtureAssemblyPath) && File.Exists(ReferencesListPath))
            return;

        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"build \"{Path.Combine(FixtureProjectDir, "UnresolvedNamespace.csproj")}\" -c Debug",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var process = System.Diagnostics.Process.Start(startInfo)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.That(process.ExitCode, Is.EqualTo(0), $"Fixture build failed:\n{stdout}\n{stderr}");
        Assert.That(File.Exists(FixtureAssemblyPath), Is.True, "Fixture assembly was not built.");
        Assert.That(File.Exists(ReferencesListPath), Is.True, "Fixture reference list was not written.");
    }

    [Test]
    public void UnresolvedNamespaceDiagnostic_IncludesXamlFilePath()
    {
        var references = File.ReadAllLines(ReferencesListPath)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();

        var outputPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "UnresolvedNamespace.compiled.dll");
        var engine = new RecordingBuildEngine();

        XamlAotCompiler.Compile(engine, FixtureAssemblyPath, references, outputPath, null);

        var transformError = engine.Errors.FirstOrDefault(e => e.Code == "RXN0007");
        Assert.That(transformError, Is.Not.Null,
            () => "Expected an RXN0007 transform diagnostic. Errors: " +
                  string.Join("; ", engine.Errors.Select(e => $"[{e.Code}] {e.File} {e.Message}")));
        Assert.That(transformError!.File, Does.EndWith("UnresolvedXamlControl.xaml"),
            "Transform diagnostics should identify the .xaml file being compiled.");
        Assert.That(transformError.Message, Does.Contain("Unable to resolve namespace"));
    }
}