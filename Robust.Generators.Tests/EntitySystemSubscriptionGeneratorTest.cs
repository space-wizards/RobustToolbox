extern alias EntitySystemSubscriptionsGenerator;

using System.Threading.Tasks;
using NUnit.Framework;

namespace Robust.Generators.Tests;

public sealed class EntitySystemSubscriptionGeneratorTest
{
    private static readonly string Source = """
        using Robust.Shared.Analyzers;
        using Robust.Shared.GameObjects;

        [RegisterComponent]
        public sealed class TestComponent : Component;
        public readonly record struct TestEvent;

        public sealed class TestSystem : EntitySystem
        {
            [SubscribeLocalEvent]
            private void MyMethod(Entity<IComponent> ent, ref TestEvent args)
            {
                //
            }
        }
    """;

    [Test]
    [Description("Tests that an EntitySystem method with a [SubscribeLocalEvent] attribute generates an AutoSubscriptions method.")]
    public async Task SubscribeLocalEventAttribute_AddsAutoSubscriptionsMethod()
    {
        var test = new RobustSourceGeneratorTest<EntitySystemSubscriptionsGenerator.Robust.Shared.EntitySystemSubscriptionsGenerator.EntitySystemSubscriptionGenerator>(Source)
        {
            InspectAssembly = (alc, assembly) =>
            {
                var testSystemType = assembly.GetType("TestSystem");
                Assert.That(testSystemType, Is.Not.Null);

                var autoSubscriptionsMethod = testSystemType.GetMethod("AutoSubscriptions");
                Assert.That(autoSubscriptionsMethod, Is.Not.Null);
            }
        };

        await test.RunAsync();
    }
}
