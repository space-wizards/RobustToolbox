#nullable enable
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Robust.Roslyn.Shared;

namespace Robust.Analyzers;

/// <summary>
/// Errors if something networked has an abstract class that isn't NetSerializable.
/// </summary>
/// <remarks>Without this it would only fail when the server goes to network it to a client.</remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NetSerializableFieldAnalyzer : DiagnosticAnalyzer
{
    private const string AutoNetworkedFieldAttributeType = "Robust.Shared.Analyzers.AutoNetworkedFieldAttribute";
    private const string NetSerializableAttributeType = "Robust.Shared.Serialization.NetSerializableAttribute";
    private const string NonSerializedAttributeType = "System.NonSerializedAttribute";

    private static readonly DiagnosticDescriptor Rule = new(
        Diagnostics.IdNetworkedFieldNotNetSerializable,
        "Networked type is not NetSerializable",
        "'{0}' is networked but '{1}' is not marked as [NetSerializable]",
        DiagnosticCategories.Usage,
        DiagnosticSeverity.Error,
        true,
        "Mark the type and everything inheriting from it as [Serializable, NetSerializable], or don't network it.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(static ctx =>
        {
            var autoNetworked = ctx.Compilation.GetTypeByMetadataName(AutoNetworkedFieldAttributeType);
            var netSerializable = ctx.Compilation.GetTypeByMetadataName(NetSerializableAttributeType);
            var nonSerialized = ctx.Compilation.GetTypeByMetadataName(NonSerializedAttributeType);
            if (autoNetworked == null || netSerializable == null || nonSerialized == null)
                return;

            ctx.RegisterSymbolAction(c => Check(c, autoNetworked, netSerializable, nonSerialized), SymbolKind.NamedType);
        });
    }

    private static void Check(
        SymbolAnalysisContext ctx,
        INamedTypeSymbol autoNetworked,
        INamedTypeSymbol netSerializable,
        INamedTypeSymbol nonSerialized)
    {
        if (ctx.Symbol is not INamedTypeSymbol type)
            return;

        var typeNetworked = AttributeHelper.HasAttribute(type, netSerializable, out _);

        foreach (var member in type.GetMembers())
        {
            if (member is not IFieldSymbol { IsStatic: false } field)
                continue;

            // Properties are networked through their backing field.
            var symbol = field.AssociatedSymbol ?? field;
            var networked = typeNetworked && !AttributeHelper.HasAttribute(field, nonSerialized, out _) ||
                            AttributeHelper.HasAttribute(symbol, autoNetworked, out _);
            if (!networked || FindInvalid(field.Type, netSerializable) is not { } invalid)
                continue;

            ctx.ReportDiagnostic(Diagnostic.Create(Rule,
                symbol.Locations[0],
                symbol.Name,
                invalid.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }
    }

    /// <summary>
    /// Finds an abstract class that isn't NetSerializable.
    /// </summary>
    private static ITypeSymbol? FindInvalid(ITypeSymbol type, INamedTypeSymbol netSerializable)
    {
        if (type is IArrayTypeSymbol array)
            return FindInvalid(array.ElementType, netSerializable);

        if (type is not INamedTypeSymbol named)
            return null;

        if (named.IsGenericType)
            return named.TypeArguments.Select(x => FindInvalid(x, netSerializable)).FirstOrDefault(x => x != null);

        // Interfaces can't be marked as NetSerializable and types like Enum can contain anything.
        if (named.TypeKind != TypeKind.Class || !named.IsAbstract || named.ContainingNamespace.ToDisplayString().StartsWith("System"))
            return null;

        return AttributeHelper.HasAttribute(named, netSerializable, out _) ? null : named;
    }
}
