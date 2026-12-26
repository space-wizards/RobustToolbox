using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Reflection;
using Robust.UnitTesting.Server;

namespace Robust.UnitTesting.Shared.GameObjects
{
    internal sealed partial class EntityEventBusTests
    {

        [Test]
        public void SubscribeCompRefDirectedEvent()
        {
            // Arrange.
            var simulation = RobustServerSimulation
                .NewSimulation()
                .RegisterComponents(factory => factory.RegisterClass<DummyComponent>())
                .RegisterEntitySystems(factory => factory.LoadExtraSystemType<SubscribeCompRefDirectedEventSystem>())
                .InitializeInstance();

            var entMan = simulation.Resolve<IEntityManager>();
            var mapSys = entMan.System<SharedMapSystem>();
            mapSys.CreateMap(out var map);
            var entity = entMan.Spawn(null, new MapCoordinates(0, 0, map));
            entMan.AddComponent<DummyComponent>(entity);

            // Act.
            var testEvent = new TestStructEvent {TestNumber = 5};
            var eventBus = entMan.EventBus;
            eventBus.RaiseLocalEvent(entity, ref testEvent, true);

            // Check that the entity system changed the value correctly
            Assert.That(testEvent.TestNumber, Is.EqualTo(10));
        }

        /// <summary>
        /// Boxed struct events raised through the object overloads should have handlers receive the boxed value NOT the object reference.
        /// </summary>
        [Test]
        public void SubscribeCompRefDirectedEventBoxed()
        {
            var simulation = RobustServerSimulation
                .NewSimulation()
                .RegisterComponents(factory => factory.RegisterClass<DummyComponent>())
                .RegisterEntitySystems(factory => factory.LoadExtraSystemType<SubscribeCompRefDirectedEventSystem>())
                .InitializeInstance();

            var entMan = simulation.Resolve<IEntityManager>();
            var mapSys = entMan.System<SharedMapSystem>();
            mapSys.CreateMap(out var map);
            var entity = entMan.Spawn(null, new MapCoordinates(0, 0, map));
            entMan.AddComponent<DummyComponent>(entity);
            var eventBus = entMan.EventBus;

            object boxed = new TestStructEvent {TestNumber = 5};
            eventBus.RaiseLocalEvent(entity, boxed, true);
            Assert.That(((TestStructEvent) boxed).TestNumber, Is.EqualTo(10));

            object refBoxed = new TestStructEvent {TestNumber = 5};
            eventBus.RaiseLocalEvent(entity, ref refBoxed, true);
            Assert.That(((TestStructEvent) refBoxed).TestNumber, Is.EqualTo(10));
        }

        /// <summary>
        /// Handlers must not be able to swap out the event for one of a different type while it is being raised.
        /// </summary>
        [Test]
        public void RefObjectEventCannotBeSwapped()
        {
            var simulation = RobustServerSimulation
                .NewSimulation()
                .RegisterComponents(factory => factory.RegisterClass<DummyComponent>())
                .RegisterEntitySystems(factory => factory.LoadExtraSystemType<SwapEventSystem>())
                .InitializeInstance();

            var entMan = simulation.Resolve<IEntityManager>();
            var mapSys = entMan.System<SharedMapSystem>();
            mapSys.CreateMap(out var map);
            var entity = entMan.Spawn(null, new MapCoordinates(0, 0, map));
            entMan.AddComponent<DummyComponent>(entity);

            var ev = new SwapEvent();
            var system = entMan.System<SwapEventSystem>();
            system.Slot = ev;
            entMan.EventBus.RaiseLocalEvent(entity, ref system.Slot);

            Assert.That(system.Received, Is.SameAs(ev));
        }

        private sealed class SwapEvent;

        [Reflect(false)]
        private sealed class SwapEventSystem : EntitySystem
        {
            public object Slot = default!;
            public object? Received;

            public override void Initialize()
            {
                SubscribeLocalEvent<DummyComponent, SwapEvent>(OnSwap);
            }

            private void OnSwap(EntityUid uid, DummyComponent component, ref SwapEvent args)
            {
                Slot = "not a SwapEvent";
                Received = args;
            }
        }

        [Reflect(false)]
        private sealed partial class SubscribeCompRefDirectedEventSystem : EntitySystem
        {
            public override void Initialize()
            {
                SubscribeLocalEvent<DummyComponent, TestStructEvent>(MyRefHandler);
            }

            private void MyRefHandler(EntityUid uid, DummyComponent component, ref TestStructEvent args)
            {
                Assert.That(args.TestNumber, Is.EqualTo(5));
                args.TestNumber = 10;
            }
        }

        [Reflect(false)]
        private sealed partial class SubscriptionNoMixedRefValueDirectedEventSystem : EntitySystem
        {
            public override void Initialize()
            {
                // The below is not allowed, as you're subscribing by-ref and by-value to the same event...
                SubscribeLocalEvent<DummyComponent, TestStructEvent>(MyRefHandler);
#pragma warning disable RA0013
                SubscribeLocalEvent<DummyTwoComponent, TestStructEvent>(MyValueHandler);
#pragma warning restore RA0013
            }

            private void MyValueHandler(EntityUid uid, DummyTwoComponent component, TestStructEvent args) { }
            private void MyRefHandler(EntityUid uid, DummyComponent component, ref TestStructEvent args) { }
        }

        [Test]
        public void SortedDirectedRefEvents()
        {
            // Arrange.
            var simulation = RobustServerSimulation
                .NewSimulation()
                .RegisterComponents(factory =>
                {
                    factory.RegisterClass<OrderAComponent>();
                    factory.RegisterClass<OrderBComponent>();
                    factory.RegisterClass<OrderCComponent>();
                })
                .RegisterEntitySystems(factory =>
                {
                    factory.LoadExtraSystemType<OrderASystem>();
                    factory.LoadExtraSystemType<OrderBSystem>();
                    factory.LoadExtraSystemType<OrderCSystem>();
                })
                .InitializeInstance();

            var entMan = simulation.Resolve<IEntityManager>();
            var mapSys = entMan.System<SharedMapSystem>();
            mapSys.CreateMap(out var map);
            var entity = entMan.Spawn(null, new MapCoordinates(0, 0, map));
            entMan.AddComponent<OrderAComponent>(entity);
            entMan.AddComponent<OrderBComponent>(entity);
            entMan.AddComponent<OrderCComponent>(entity);

            // Act.
            var testEvent = new TestStructEvent {TestNumber = 5};
            var eventBus = entMan.EventBus;
            eventBus.RaiseLocalEvent(entity, ref testEvent, true);

            // Check that the entity systems changed the value correctly
            Assert.That(testEvent.TestNumber, Is.EqualTo(15));
        }

        [Reflect(false)]
        private sealed partial class OrderASystem : EntitySystem
        {
            public override void Initialize()
            {
                base.Initialize();

                SubscribeLocalEvent<OrderAComponent, TestStructEvent>(OnA, new[]{typeof(OrderBSystem)}, new[]{typeof(OrderCSystem)});
            }

            private static void OnA(EntityUid uid, OrderAComponent component, ref TestStructEvent args)
            {
                // Second handler being ran.
                Assert.That(args.TestNumber, Is.EqualTo(0));
                args.TestNumber = 10;
            }
        }

        [Reflect(false)]
        private sealed partial class OrderBSystem : EntitySystem
        {
            public override void Initialize()
            {
                base.Initialize();

                SubscribeLocalEvent<OrderBComponent, TestStructEvent>(OnB, null, new []{typeof(OrderASystem)});
            }

            private static void OnB(EntityUid uid, OrderBComponent component, ref TestStructEvent args)
            {
                // Last handler being ran.
                Assert.That(args.TestNumber, Is.EqualTo(10));
                args.TestNumber = 15;
            }
        }

        [Reflect(false)]
        private sealed partial class OrderCSystem : EntitySystem
        {
            public override void Initialize()
            {
                base.Initialize();

                SubscribeLocalEvent<OrderCComponent, TestStructEvent>(OnC);
            }

            private static void OnC(EntityUid uid, OrderCComponent component, ref TestStructEvent args)
            {
                // First handler being ran.
                Assert.That(args.TestNumber, Is.EqualTo(5));
                args.TestNumber = 0;
            }
        }

        private sealed partial class DummyTwoComponent : Component;

        [ByRefEvent]
        private struct TestStructEvent
        {
            public int TestNumber;
        }
    }
}
