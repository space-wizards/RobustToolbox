extern alias EntitySystemSubscriptionsGenerator;
using System.Reflection;
using EntitySystemSubscriptionsGenerator::Robust.Shared.EntitySystemSubscriptionsGenerator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace Robust.Analyzers.Tests;

/// <summary>
/// Tests that EntitySystemSubscriptionsGenerator properly generates
/// nested type combinations and their Cartesian product.
/// </summary>
public sealed class EntitySystemSubscriptionTemplateGeneratorTest
{
    private const string TemplateCode = """"
            #nullable enable
            global using System;
            global using Robust.Shared.Analyzers;
            global using Robust.Shared.GameObjects;

            namespace Robust.Shared.Analyzers
            {
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class SubscribeLocalEventAttribute(Type[]? before = null, Type[]? after = null) : Attribute;

                [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
                public sealed class ByRefEventAttribute : Attribute;
            }

            namespace Robust.Shared.GameObjects
            {
                public readonly struct EntityUid;
                public interface IComponent;
                public readonly struct Entity<T> where T : IComponent?;
                public abstract class EntitySystem;

                public sealed partial class FooSystem : EntitySystem
                {
                    [SubscribeLocalEvent]
                    private void TemplateSubscription<T>(Entity<FooComponent> ent, ref T args) where T : IEventConstraint
                    {
                    }

                    [SubscribeLocalEvent]
                    private void TemplateNestedSubscription<T>(Entity<FooComponent> ent, ref TemplateEvent<T> args) where T : IEventConstraint
                    {
                    }

                    [SubscribeLocalEvent]
                    private void TemplateSuperNestedSubscription<T>(
                        Entity<FooComponent> ent,
                        ref NestedTemplateEvent<NestedTemplateEventNext<T>> args) where T : IEventConstraint
                    {
                    }

                    [SubscribeLocalEvent]
                    private void DoubleTemplateNestedSubscription<T1, T2>(Entity<FooComponent> ent, ref TemplateEvent<T1, T2> args)
                        where T1 : IEventConstraint
                        where T2 : IEventConstraint
                    {
                    }

                    [SubscribeLocalEvent]
                    private void DoubleTemplateSuperNestedSubscription<T1, T2>(
                        Entity<FooComponent> ent,
                        ref NestedTemplateEvent<NestedTemplateEventNext<T1, T2>,
                            NestedTemplateEventOther<T1, T2>> args)
                        where T1 : IEventConstraint
                        where T2 : IEventConstraint
                    {
                    }
                }

                public sealed partial class FooComponent : IComponent;

                public interface IEventConstraint;

                public sealed class ClassEvent : IEventConstraint;

                [ByRefEvent]
                public record struct StructEvent : IEventConstraint;

                [ByRefEvent]
                public record struct StructEvent1 : IEventConstraint;

                [ByRefEvent]
                public record struct StructEvent2 : IEventConstraint;

                [ByRefEvent]
                public record struct StructEvent3 : IEventConstraint;

                [ByRefEvent]
                public record struct TemplateEvent<T>(T Bar) where T : IEventConstraint;

                public interface INestedFoo;

                [ByRefEvent]
                public record struct NestedTemplateEvent<T>(T Bar) where T : INestedFoo;

                [ByRefEvent]
                public record struct NestedTemplateEventNext<T>(T Bar) : INestedFoo where T : IEventConstraint;

                public interface INestedFooMany;

                [ByRefEvent]
                public record struct TemplateEvent<T1, T2>(T1 Bar, T2 Foo) where T1 : IEventConstraint where T2 : IEventConstraint;

                [ByRefEvent]
                public record struct NestedTemplateEvent<T1, T2>(T1 Bar, T2 Foo) where T1 : INestedFooMany where T2 : INestedFooMany;

                [ByRefEvent]
                public record struct NestedTemplateEventNext<T1, T2>(T1 Bar, T2 Foo) : INestedFooMany where T1 : IEventConstraint where T2 : IEventConstraint;

                [ByRefEvent]
                public record struct NestedTemplateEventOther<T1, T2>(T1 Bar, T2 Foo) : INestedFooMany where T1 : IEventConstraint where T2 : IEventConstraint;

            }
            """";

    // The string below demonstrates why exactly this feature had to be added.
    // The Great Wall Of Subscriptions incoming!
    private const string TemplateCodeResult =
@"
// <auto-generated />

using Robust.Shared.GameObjects;
using JetBrains.Annotations;

#pragma warning disable CS0618 // Type or member is obsolete: event handlers will have their own obsoletion warnings, dont need to dupe them

namespace Robust.Shared.GameObjects;

public partial class FooSystem
{
    /// <inheritdoc />
    [MustCallBase]
    public override void AutoSubscriptions()
    {
        base.AutoSubscriptions();

        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.ClassEvent>(TemplateSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.StructEvent>(TemplateSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.StructEvent1>(TemplateSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.StructEvent2>(TemplateSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.StructEvent3>(TemplateSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.ClassEvent>>(TemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent>>(TemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent1>>(TemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent2>>(TemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent3>>(TemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.ClassEvent>>>(TemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent>>>(TemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent1>>>(TemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent2>>>(TemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent3>>>(TemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.ClassEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent1>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent2>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent3>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.ClassEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent1>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent2>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent3>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.ClassEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent1>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent2>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent3>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.ClassEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent1>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent2>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent3>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.ClassEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent1>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent2>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.TemplateEvent<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent3>>(DoubleTemplateNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.ClassEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.ClassEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent1>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent1>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent2>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent2>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent3>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.ClassEvent, Robust.Shared.GameObjects.StructEvent3>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.ClassEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.ClassEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent1>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent1>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent2>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent2>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent3>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent, Robust.Shared.GameObjects.StructEvent3>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.ClassEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.ClassEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent1>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent1>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent2>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent2>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent3>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent1, Robust.Shared.GameObjects.StructEvent3>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.ClassEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.ClassEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent1>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent1>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent2>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent2>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent3>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent2, Robust.Shared.GameObjects.StructEvent3>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.ClassEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.ClassEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent1>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent1>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent2>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent2>>>(DoubleTemplateSuperNestedSubscription, null, null);
        SubscribeLocalEvent<Robust.Shared.GameObjects.FooComponent, Robust.Shared.GameObjects.NestedTemplateEvent<Robust.Shared.GameObjects.NestedTemplateEventNext<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent3>, Robust.Shared.GameObjects.NestedTemplateEventOther<Robust.Shared.GameObjects.StructEvent3, Robust.Shared.GameObjects.StructEvent3>>>(DoubleTemplateSuperNestedSubscription, null, null);

    }
}

";

    [Test]
    public void TestTemplate()
    {
        var result = RunGenerator(TemplateCode);
        ExpectNoDiagnostics(result);
        ExpectSource(result, TemplateCodeResult);
    }

    private static void ExpectNoDiagnostics(GeneratorRunResult result)
    {
        Assert.That(result.Diagnostics, Is.Empty);
    }

    private static void ExpectSource(GeneratorRunResult result, string expected)
    {
        Assert.That(result.GeneratedSources, Has.Length.EqualTo(1));

        var source = result.GeneratedSources[0];

        // CRLF line endings have beat me to death.
        Assert.That(source.SourceText.ToString().Replace("\r", ""), Is.EqualTo(expected.Replace("\r", "")));
    }

    private static GeneratorRunResult RunGenerator(string source)
    {
        var compilation = (Compilation)CSharpCompilation.Create("compilation",
            [
                CSharpSyntaxTree.ParseText(source, path: "Source.cs")
            ],
            new[] { MetadataReference.CreateFromFile(typeof(Binder).GetTypeInfo().Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new EntitySystemSubscriptionGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
        var result = driver.GetRunResult();

        return result.Results[0];
    }
}
