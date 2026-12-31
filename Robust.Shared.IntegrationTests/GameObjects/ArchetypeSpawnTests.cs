using System;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Reflection;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.UnitTesting.Server;

namespace Robust.UnitTesting.Shared.GameObjects;

[TestFixture, TestOf(typeof(Archetype))]
internal sealed partial class ArchetypeSpawnTests
{
    private const string Prototypes = """
        - type: entity
          id: ArchSpawnTest
          components:
          - type: ArchSpawnA
            value: 1
          - type: ArchSpawnB
            value: 2
          - type: ArchSpawnC
            value: 3
        """;

    private static (EntityManager EntMan, ArchSpawnTestSystem Sys, EntityCoordinates Coords) Setup()
    {
        var sim = RobustServerSimulation
            .NewSimulation()
            .RegisterComponents(f =>
            {
                f.RegisterClass<ArchSpawnAComponent>();
                f.RegisterClass<ArchSpawnBComponent>();
                f.RegisterClass<ArchSpawnCComponent>();
            })
            .RegisterEntitySystems(f => f.LoadExtraSystemType<ArchSpawnTestSystem>())
            .RegisterPrototypes(p =>
            {
                p.LoadString(Prototypes);
                p.ResolveResults();
            })
            .InitializeInstance();

        var entMan = (EntityManager) sim.Resolve<IEntityManager>();
        var map = sim.CreateMap().Uid;
        return (entMan, entMan.System<ArchSpawnTestSystem>(), new EntityCoordinates(map, default));
    }

    [Test]
    public void SpawnDoesNotCreateIntermediateArchetypes()
    {
        var (entMan, _, coords) = Setup();

        var first = entMan.SpawnAttachedTo("ArchSpawnTest", coords);
        var count = entMan.ArchetypeCount;
        var archetype = entMan.GetArchetype(entMan.GetArchetypeIndex(first));
        Assert.That(archetype.Has(CompIdx.Index<ArchSpawnAComponent>()));
        Assert.That(archetype.Has(CompIdx.Index<ArchSpawnBComponent>()));
        Assert.That(archetype.Has(CompIdx.Index<ArchSpawnCComponent>()));

        // Adding the same components one at a time does create intermediate archetypes.
        var manual = entMan.SpawnAttachedTo(null, coords);
        entMan.AddComponent<ArchSpawnAComponent>(manual);
        entMan.AddComponent<ArchSpawnBComponent>(manual);
        entMan.AddComponent<ArchSpawnCComponent>(manual);
        Assert.That(entMan.GetArchetypeIndex(manual), Is.EqualTo(entMan.GetArchetypeIndex(first)));
        Assert.That(entMan.ArchetypeCount, Is.GreaterThan(count));

        count = entMan.ArchetypeCount;
        entMan.SpawnAttachedTo("ArchSpawnTest", coords);
        Assert.That(entMan.ArchetypeCount, Is.EqualTo(count));
    }

    /// <summary>
    /// Ensuring one of the prototype's later components while spawning gets the prototype's component.
    /// </summary>
    [Test]
    public void ComponentAddedDuringSpawn()
    {
        var (entMan, sys, coords) = Setup();
        sys.EnsureCOnA = true;

        var uid = entMan.SpawnAttachedTo("ArchSpawnTest", coords);
        Assert.That(entMan.GetComponent<ArchSpawnAComponent>(uid).Value, Is.EqualTo(1));
        Assert.That(entMan.GetComponent<ArchSpawnBComponent>(uid).Value, Is.EqualTo(2));
        Assert.That(entMan.GetComponent<ArchSpawnCComponent>(uid).Value, Is.EqualTo(3));
        Assert.That(sys.AddedC, Is.Not.Null);
        Assert.That(entMan.GetComponent<ArchSpawnCComponent>(uid), Is.SameAs(sys.AddedC));
    }

    [Test]
    public void FailedSpawnRemovesComponents()
    {
        var (entMan, sys, coords) = Setup();
        sys.ThrowOnA = true;

        var count = entMan.EntityCount;
        Assert.Throws<EntityCreationException>(() => entMan.SpawnAttachedTo("ArchSpawnTest", coords));
        Assert.That(entMan.EntityCount, Is.EqualTo(count));
        Assert.That(entMan.Count<ArchSpawnAComponent>(), Is.Zero);
        Assert.That(entMan.Count<ArchSpawnBComponent>(), Is.Zero);
        Assert.That(entMan.Count<ArchSpawnCComponent>(), Is.Zero);
    }

    [Reflect(false)]
    internal sealed class ArchSpawnTestSystem : EntitySystem
    {
        public bool EnsureCOnA;
        public bool ThrowOnA;
        public ArchSpawnCComponent? AddedC;

        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<ArchSpawnAComponent, ComponentAdd>(OnAAdd);
        }

        private void OnAAdd(Entity<ArchSpawnAComponent> ent, ref ComponentAdd args)
        {
            if (ThrowOnA)
                throw new InvalidOperationException();

            if (EnsureCOnA)
                AddedC = EnsureComp<ArchSpawnCComponent>(ent);
        }
    }

    internal sealed partial class ArchSpawnAComponent : Component
    {
        [DataField] public int Value;
    }

    internal sealed partial class ArchSpawnBComponent : Component
    {
        [DataField] public int Value;
    }

    internal sealed partial class ArchSpawnCComponent : Component
    {
        [DataField] public int Value;
    }
}
