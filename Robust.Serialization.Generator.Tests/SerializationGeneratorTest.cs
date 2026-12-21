extern alias SerializationGenerator;

using System;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting.Server;

namespace Robust.Serialization.Generator.Tests;

public sealed class SerializationGeneratorTest
{
    private static readonly string ComponentTypeName = "TestComponent";
    private static readonly string ComponentNamespace = "Test";
    private static readonly string ComponentMetadataName = $"{ComponentNamespace}.{ComponentTypeName}";
    private static readonly string ComponentDef = $$"""
        using Robust.Shared.GameObjects;
        using Robust.Shared.Serialization.Manager.Attributes;

        namespace {{ComponentNamespace}};

        [RegisterComponent]
        public sealed partial class {{ComponentTypeName}} : Component
        {
            [DataField]
            public int IntField = 5;

            [DataField]
            public string[] StringArrayField = [];
        }
    """;

    [Test]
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
