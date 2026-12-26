using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.XAML;

// DO NOT change the namespace, it is used by XAML engine to resolve {Binding} markup extension.
namespace Avalonia.Data;

/// <summary>
/// Binds a control property to its DataContext or a named control.
/// </summary>
[UsedImplicitly]
public sealed partial class Binding
{
    private static readonly ConditionalWeakTable<Control, List<BindingExpression>> Expressions = new();

    /// <summary>
    /// Creates binding without a path.
    /// This is useful for binding to the DataContext itself.
    /// </summary>
    public Binding()
    {
    }

    /// <summary>
    /// Creates binding with provided path.
    /// </summary>
    /// <paramref name="path">
    /// Path is a '.'-separated list of public instance property or field names to traverse
    /// (starting from the DataContext or named control) to the source value.
    /// </paramref>
    public Binding(string? path)
    {
        Path = path;
    }

    /// <summary>
    /// Creates binding with provided path to specified named control.
    /// </summary>
    /// <paramref name="path">
    /// Path is a '.'-separated list of public instance property or field names to traverse
    /// (starting from the DataContext or named control) to the source value.
    /// </paramref>
    /// <paramref name="elementName">
    /// Value of 'Name' attribute on control inside same XAML name scope (file) as the binding target.
    /// </paramref>
    public Binding(string? path, string? elementName) : this(path)
    {
        ElementName = elementName;
    }

    /// <summary>
    /// Path to public instance properties or fields on the DataContext or named control.
    /// Properties take precedence over fields with the same name. An empty path binds the source itself.
    /// Field changes require their owner to raise PropertyChanged to update immediately;
    /// otherwise they are observed when the path is refreshed.
    /// </summary>
    public string? Path { get; set; } = string.Empty;

    /// <summary>
    /// Name of the control to use as the source instead of the DataContext.
    /// </summary>
    public string? ElementName { get; set; }

    /// <summary>
    /// Contention-based method for providing value for a binding target property.
    /// It will be called by the XAML engine when the binding is being applied to a target property.
    /// </summary>
    public object? ProvideValue(IServiceProvider serviceProvider)
    {
        var rootObjProvider = serviceProvider.GetService(typeof(ITestRootObjectProvider));
        if (rootObjProvider is not ITestRootObjectProvider { RootObject: Control })
            throw new InvalidOperationException("A binding requires a Control as XAML root.");

        var targetProvider = serviceProvider.GetService(typeof(ITestProvideValueTarget)) as ITestProvideValueTarget;
        if (targetProvider?.TargetObject is not Control target
            || targetProvider.TargetProperty is not string propertyName)
        {
            var targetType = targetProvider?.TargetObject?.GetType().FullName ?? "null";
            throw new InvalidOperationException(
                "A binding target must be a property of type, derived from Robust.Client.UserInterface.Control;"
                + $" got {targetType}.{targetProvider?.TargetProperty}."
            );
        }

        // TODO: method gets run for each {Binding} instance,
        // maybe it would be good idea to cache the thing for pairs of [target + property name]?
        var targetProperty = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
        if (targetProperty?.GetSetMethod() == null || targetProperty.GetIndexParameters().Length != 0)
        {
            throw new InvalidOperationException(
                $"Binding target {target.GetType().FullName}.{propertyName} must be a public, writable, "
                + "non-indexed instance property."
            );
        }

        // in case we got ElementName set - we need to get named control from the name scope
        NameScope? nameScope = null;
        if (ElementName != null)
        {
            if (string.IsNullOrWhiteSpace(ElementName))
                throw new ArgumentException("ElementName must not be empty.", nameof(ElementName));

            var provider = serviceProvider as IXamlNameScopeProvider
                           ?? serviceProvider.GetService(typeof(IXamlNameScopeProvider)) as IXamlNameScopeProvider;
            nameScope = provider?.NameScope
                        ?? throw new InvalidOperationException("An ElementName binding requires a XAML name scope.");
        }

        var expression = new BindingExpression(target, targetProperty, Path, ElementName, nameScope);
        var resolved = expression.TryAttach(out var initialValue);
        // hook on data context change, even if it is currently null
        Expressions.GetOrCreateValue(target)
                   .Add(expression);
        if (resolved)
            return initialValue;

        // XAML will assign the returned value even when the binding cannot resolve yet.
        if (targetProperty.GetGetMethod() != null)
            return targetProperty.GetValue(target);

        return targetProperty.PropertyType.IsValueType
            ? Activator.CreateInstance(targetProperty.PropertyType)
            : null;
    }
}
