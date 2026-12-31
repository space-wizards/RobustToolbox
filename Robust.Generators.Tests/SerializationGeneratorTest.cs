extern alias SerializationGenerator;

using System;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting.Server;

namespace Robust.Generators.Tests;

public sealed class SerializationGeneratorTest
{
    private static readonly string TestNamespace = "Test";
    private static readonly string DataDefTypeName = "TestDataDef";
    private static readonly string DataDefMetadataName = $"{TestNamespace}.{DataDefTypeName}";
    private static readonly string DataDefStringFieldName = "StringField";
    private static readonly string StringValue = "Twenty-five wives in the lake tonight";

    private static readonly string TestDataDef = $$"""
        using Robust.Shared.GameObjects;
        using Robust.Shared.Serialization.Manager.Attributes;

        namespace {{TestNamespace}};

        [DataDefinition]
        public sealed partial class {{DataDefTypeName}}
        {
            [DataField]
            public string {{DataDefStringFieldName}} = "Foo";
        }
    """;

    [Test]
    [Description("Tests that the serialization generator generates functional code for a [DataDefinition] class.")]
    public async Task GenerateAndSerialize_DataDef()
    {
        var test = new RobustSourceGeneratorTest<SerializationGenerator::Robust.Serialization.Generator.Generator>(TestDataDef)
        {
            InspectAssembly = (alc, assembly) =>
            {
                // Find our datadef type in the compiled assembly.
                var dataDefType = assembly.GetType(DataDefMetadataName);
                Assert.That(dataDefType, Is.Not.Null, $"Failed to find type {DataDefMetadataName} in the compiled assembly.");

                // Create an instance of the datadef.
                var instance = Activator.CreateInstance(dataDefType);
                Assert.That(instance, Is.Not.Null);

                var stringField = dataDefType.GetField(DataDefStringFieldName);
                Assert.That(stringField, Is.Not.Null);

                stringField.SetValue(instance, StringValue);

                // Set up a server simulation and load our datadef in as a serializable type.
                var sim = RobustServerSimulation.NewSimulation()
                    .RegisterReflection(refl => refl.LoadAssemblies(assembly))
                    .InitializeInstance();

                // Serialize our datadef to a DataNode.
                var serialization = sim.Resolve<ISerializationManager>();
                var node = serialization.WriteValue(dataDefType, instance);

                // Deserialize the DataNode into a copy of the datadef.
                var roundTrip = serialization.Read(dataDefType, node);
                Assert.That(ReferenceEquals(roundTrip, instance), Is.False);

                var roundTripValue = stringField.GetValue(roundTrip);
                Assert.That(roundTripValue, Is.EqualTo(StringValue));
            }
        };

        await test.RunAsync();
    }

    private static readonly string ComponentTypeName = "TestComponent";
    private static readonly string ComponentMetadataName = $"{TestNamespace}.{ComponentTypeName}";
    private static readonly string IntFieldName = "IntField";
    private static readonly string ComponentDef = $$"""
        using Robust.Shared.GameObjects;
        using Robust.Shared.Serialization.Manager.Attributes;

        namespace {{TestNamespace}};

        [RegisterComponent]
        public sealed partial class {{ComponentTypeName}} : Component
        {
            [DataField]
            public int {{IntFieldName}} = 5;

            [DataField]
            public string[] StringArrayField = [];
        }
    """;

    [Test]
    [Description("Tests that the serialization generator generates functional code for a component class.")]
    public async Task GenerateAndSerialize_Component()
    {
        var test = new RobustSourceGeneratorTest<SerializationGenerator::Robust.Serialization.Generator.Generator>(ComponentDef)
        {
            InspectAssembly = (alc, assembly) =>
            {
                // Find our component type in the compiled assembly.
                var testComponentType = assembly.GetType(ComponentMetadataName);
                Assert.That(testComponentType, Is.Not.Null, $"Failed to find type {ComponentMetadataName} in the compiled assembly.");

                // Create an instance of the component.
                var instance = Activator.CreateInstance(testComponentType);
                Assert.That(instance, Is.Not.Null);

                // Set something to a non-default value.
                var intField = testComponentType.GetField(IntFieldName);
                Assert.That(intField, Is.Not.Null);
                intField.SetValue(instance, 256);

                // Set up a server simulation and load our component in as a serializable type.
                var sim = RobustServerSimulation.NewSimulation()
                    .RegisterReflection(refl => refl.LoadAssemblies(assembly))
                    .RegisterComponents(factory => factory.RegisterTypes(testComponentType))
                    .InitializeInstance();

                // Serialize our component to a DataNode.
                var serialization = sim.Resolve<ISerializationManager>();
                var node = serialization.WriteValue(testComponentType, instance);

                // Deserialize the DataNode into a copy of the component.
                var roundTrip = serialization.Read(testComponentType, node);

                // Make sure that our component data survived the round trip.
                using (Assert.EnterMultipleScope())
                {
                    // Make sure all fields have matching values.
                    foreach (var field in testComponentType.GetFields())
                    {
                        Assert.That(field.GetValue(instance), Is.EqualTo(field.GetValue(roundTrip)), $"Different values for field '{field.Name}'");
                    }
                    // Sanity check: they are different objects, right?
                    Assert.That(ReferenceEquals(roundTrip, instance), Is.False);
                }
            }
        };

        await test.RunAsync();
    }
}
