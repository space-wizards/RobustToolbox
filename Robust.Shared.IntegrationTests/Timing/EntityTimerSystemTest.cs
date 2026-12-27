using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Reflection;
using Robust.Shared.Timing;

namespace Robust.UnitTesting.Shared.Timing;

[TestFixture]
[TestOf(typeof(EntityTimerSystem))]
internal sealed partial class EntityEntityTimerSystemTest : RobustIntegrationTest
{
    private ServerIntegrationInstance StartTimerServer()
    {
        var options = new ServerIntegrationOptions { Pool = false };
        options.BeforeRegisterComponents += () =>
        {
            var fact = IoCManager.Resolve<IComponentFactory>();
            fact.RegisterClass<TimerAlphaComponent>();
            fact.RegisterClass<TimerBetaComponent>();
            fact.RegisterClass<TimerUnpauseOverrideComponent>();
        };
        options.BeforeStart += () =>
        {
            var sysMan = IoCManager.Resolve<IEntitySystemManager>();
            sysMan.LoadExtraSystemType<TimerTestHelperSystem>();
        };

        return StartServer(options);
    }

    [Test]
    public async Task TestOrderScheduleHelpersAndCancel()
    {
        var server = StartTimerServer();
        await server.WaitIdleAsync();

        var entMan = server.ResolveDependency<IEntityManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var mapSys = entMan.System<SharedMapSystem>();
        var timer = entMan.System<EntityTimerSystem>();
        var helper = entMan.System<TimerTestHelperSystem>();

        EntityUid entA = default, entB = default, entC = default, entCancel = default, entMulti = default;

        await server.WaitAssertion(() =>
        {
            mapSys.CreateMap(out var mapId);
            var coords = new MapCoordinates(0, 0, mapId);
            var now = timing.CurTime;

            entA = entMan.Spawn(null, coords);
            entB = entMan.Spawn(null, coords);
            entC = entMan.Spawn(null, coords);
            entCancel = entMan.Spawn(null, coords);
            entMulti = entMan.Spawn(null, coords);

            Entity<TimerAlphaComponent> alphaEntA = (entA, entMan.AddComponent<TimerAlphaComponent>(entA));
            Entity<TimerAlphaComponent> alphaEntB = (entB, entMan.AddComponent<TimerAlphaComponent>(entB));
            entMan.AddComponent<TimerAlphaComponent>(entC);
            entMan.AddComponent<TimerAlphaComponent>(entCancel);
            entMan.AddComponent<TimerAlphaComponent>(entMulti);
            entMan.AddComponent<TimerBetaComponent>(entMulti);

            Assert.That(timer.TryReschedule<TimerAlphaComponent>(entA, now + TimeSpan.FromSeconds(1)), Is.False);
            Assert.That(timer.Delay<TimerAlphaComponent>(entA, TimeSpan.FromSeconds(1)), Is.False);

            timer.Schedule<TimerAlphaComponent>(entC, now + TimeSpan.FromSeconds(1.0));
            timer.Schedule(alphaEntA, now + TimeSpan.FromSeconds(0.8));
            Assert.That(timer.ScheduleEarliest(alphaEntA, now + TimeSpan.FromSeconds(1.5)), Is.False);
            Assert.That(timer.ScheduleEarliest(alphaEntA, now + TimeSpan.FromSeconds(0.2)), Is.True);

            timer.ScheduleAfter(alphaEntB, TimeSpan.FromSeconds(0.2));
            Assert.That(timer.TryReschedule(alphaEntB, now + TimeSpan.FromSeconds(0.4)), Is.True);
            Assert.That(timer.Delay(alphaEntB, TimeSpan.FromSeconds(0.2)), Is.True);

            Assert.That(timer.TryGetScheduledTime(alphaEntB, out var wakeB), Is.True);
            Assert.That(wakeB, Is.EqualTo(now + TimeSpan.FromSeconds(0.6)));
            Assert.That(timer.TryGetRemainingTime(alphaEntB, out var remB), Is.True);
            Assert.That(remB, Is.EqualTo(TimeSpan.FromSeconds(0.6)));

            timer.ScheduleAfter<TimerAlphaComponent>(entCancel, TimeSpan.FromSeconds(0.2));
            Assert.That(timer.Cancel<TimerAlphaComponent>(entCancel), Is.True);
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entCancel), Is.False);

            timer.ScheduleAfter<TimerAlphaComponent>(entMulti, TimeSpan.FromSeconds(0.2));
            timer.ScheduleAfter<TimerBetaComponent>(entMulti, TimeSpan.FromSeconds(0.2));
            Assert.That(timer.HasAnyScheduled(entMulti), Is.True);
            Assert.That(timer.CancelAll(entMulti), Is.EqualTo(2));
            Assert.That(timer.HasAnyScheduled(entMulti), Is.False);

            Assert.That(timer.GetScheduledCount<TimerAlphaComponent>(), Is.EqualTo(3));
        });

        await server.WaitRunTicks(10); // ~0.33s

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Has.Count.EqualTo(1));
            Assert.That(helper.AlphaEvents[0].Uid, Is.EqualTo(entA));
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entA), Is.False);
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entB), Is.True);
            Assert.That(timer.GetScheduledCount<TimerAlphaComponent>(), Is.EqualTo(2));
        });

        await server.WaitRunTicks(12); // ~0.73s total

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Has.Count.EqualTo(2));
            Assert.That(helper.AlphaEvents[1].Uid, Is.EqualTo(entB));
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entC), Is.True);
        });

        await server.WaitRunTicks(12); // ~1.13s total

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Has.Count.EqualTo(3));
            Assert.That(helper.AlphaEvents[2].Uid, Is.EqualTo(entC));
            Assert.That(timer.GetScheduledCount<TimerAlphaComponent>(), Is.EqualTo(0));
            Assert.That(helper.BetaEvents, Is.Empty);
        });
    }

    [Test]
    public async Task TestRepeatingTimersAndElapsedCount()
    {
        var server = StartTimerServer();
        await server.WaitIdleAsync();

        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = entMan.System<SharedMapSystem>();
        var timer = entMan.System<EntityTimerSystem>();
        var helper = entMan.System<TimerTestHelperSystem>();

        EntityUid entRepeat = default, entFast = default;

        await server.WaitAssertion(() =>
        {
            mapSys.CreateMap(out var mapId);
            var coords = new MapCoordinates(0, 0, mapId);

            entRepeat = entMan.Spawn(null, coords);
            Entity<TimerAlphaComponent> repeatEnt = (entRepeat, entMan.AddComponent<TimerAlphaComponent>(entRepeat));
            repeatEnt.Comp.CancelAfterFires = 3;

            entFast = entMan.Spawn(null, coords);
            Entity<TimerBetaComponent> fastEnt = (entFast, entMan.AddComponent<TimerBetaComponent>(entFast));
            fastEnt.Comp.CancelAfterFirst = true;

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                timer.ScheduleRepeating<TimerAlphaComponent>(entRepeat, TimeSpan.Zero));

            timer.ScheduleRepeating(repeatEnt, TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.1));
            Assert.That(timer.TryGetInterval(repeatEnt, out var interval), Is.True);
            Assert.That(interval, Is.EqualTo(TimeSpan.FromSeconds(0.1)));

            timer.ScheduleRepeating(fastEnt, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(5));
        });

        await server.WaitRunTicks(15); // ~0.5s

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Has.Count.EqualTo(3));
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entRepeat), Is.False);

            Assert.That(helper.BetaEvents, Has.Count.EqualTo(1));
            Assert.That(helper.BetaEvents[0].ElapsedCount, Is.GreaterThanOrEqualTo(2u));
            Assert.That(timer.IsScheduled<TimerBetaComponent>(entFast), Is.False);
        });
    }

    [Test]
    public async Task TestPauseUnpauseAndIgnorePause()
    {
        var server = StartTimerServer();
        await server.WaitIdleAsync();

        var entMan = server.ResolveDependency<IEntityManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var mapSys = entMan.System<SharedMapSystem>();
        var metaSys = entMan.System<MetaDataSystem>();
        var timer = entMan.System<EntityTimerSystem>();
        var helper = entMan.System<TimerTestHelperSystem>();

        EntityUid entPauseAfter = default, entPauseBefore = default, entIgnorePause = default, entOverride = default;

        await server.WaitAssertion(() =>
        {
            mapSys.CreateMap(out var mapId);
            var coords = new MapCoordinates(0, 0, mapId);

            entPauseAfter = entMan.Spawn(null, coords);
            entPauseBefore = entMan.Spawn(null, coords);
            entIgnorePause = entMan.Spawn(null, coords);
            entOverride = entMan.Spawn(null, coords);

            entMan.AddComponent<TimerAlphaComponent>(entPauseAfter);
            entMan.AddComponent<TimerAlphaComponent>(entPauseBefore);
            entMan.AddComponent<TimerBetaComponent>(entIgnorePause);
            entMan.AddComponent<TimerUnpauseOverrideComponent>(entOverride);

            timer.ScheduleAfter<TimerAlphaComponent>(entPauseAfter, TimeSpan.FromSeconds(0.3));
            metaSys.SetEntityPaused(entPauseAfter, true);

            metaSys.SetEntityPaused(entPauseBefore, true);
            timer.ScheduleAfter<TimerAlphaComponent>(entPauseBefore, TimeSpan.FromSeconds(0.3));

            metaSys.SetEntityPaused(entIgnorePause, true);
            timer.ScheduleAfter<TimerBetaComponent>(entIgnorePause, TimeSpan.FromSeconds(0.15), flags: EntityTimerFlags.IgnorePause);

            timer.ScheduleAfter<TimerUnpauseOverrideComponent>(entOverride, TimeSpan.FromSeconds(0.3));
            metaSys.SetEntityPaused(entOverride, true);
        });

        await server.WaitRunTicks(15); // ~0.5s (past all original deadlines)

        TimeSpan overrideExpected = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Is.Empty);
            Assert.That(helper.BetaEvents, Has.Count.EqualTo(1));
            Assert.That(helper.BetaEvents[0].Uid, Is.EqualTo(entIgnorePause));

            Assert.That(timer.TryGetRemainingTime<TimerAlphaComponent>(entPauseAfter, out var rem), Is.True);
            Assert.That(rem, Is.EqualTo(TimeSpan.FromSeconds(0.3)));

            overrideExpected = timing.CurTime + TimeSpan.FromSeconds(0.2);
            metaSys.SetEntityPaused(entPauseAfter, false);
            metaSys.SetEntityPaused(entPauseBefore, false);
            metaSys.SetEntityPaused(entOverride, false);

            Assert.That(timer.TryGetScheduledTime<TimerUnpauseOverrideComponent>(entOverride, out var overrideWake), Is.True);
            Assert.That(overrideWake, Is.EqualTo(overrideExpected));
        });

        await server.WaitRunTicks(4); // ~0.13s after unpause

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Is.Empty);
        });

        await server.WaitRunTicks(10); // ~0.47s after unpause

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Has.Count.EqualTo(2));
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entPauseAfter), Is.False);
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entPauseBefore), Is.False);
        });
    }

    [Test]
    public async Task TestAutoCleanupOnComponentRemoveDeleteAndFlush()
    {
        var server = StartTimerServer();
        await server.WaitIdleAsync();

        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = entMan.System<SharedMapSystem>();
        var timer = entMan.System<EntityTimerSystem>();
        var helper = entMan.System<TimerTestHelperSystem>();

        EntityUid entRemComp = default, entDeleted = default, entFlushed = default;

        await server.WaitAssertion(() =>
        {
            mapSys.CreateMap(out var mapId);
            var coords = new MapCoordinates(0, 0, mapId);

            entRemComp = entMan.Spawn(null, coords);
            entMan.AddComponent<TimerAlphaComponent>(entRemComp);
            entMan.AddComponent<TimerBetaComponent>(entRemComp);
            timer.ScheduleAfter<TimerAlphaComponent>(entRemComp, TimeSpan.FromSeconds(0.15));
            timer.ScheduleAfter<TimerBetaComponent>(entRemComp, TimeSpan.FromSeconds(0.15));

            entMan.RemoveComponent<TimerAlphaComponent>(entRemComp);
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entRemComp), Is.False);
            Assert.That(timer.IsScheduled<TimerBetaComponent>(entRemComp), Is.True);

            entDeleted = entMan.Spawn(null, coords);
            entMan.AddComponent<TimerAlphaComponent>(entDeleted);
            timer.ScheduleAfter<TimerAlphaComponent>(entDeleted, TimeSpan.FromSeconds(0.15));
            entMan.DeleteEntity(entDeleted);
            Assert.That(timer.HasAnyScheduled(entDeleted), Is.False);
        });

        await server.WaitRunTicks(8); // ~0.27s

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Is.Empty);
            Assert.That(helper.BetaEvents, Has.Count.EqualTo(1));
            Assert.That(helper.BetaEvents[0].Uid, Is.EqualTo(entRemComp));

            mapSys.CreateMap(out var mapId2);
            entFlushed = entMan.Spawn(null, new MapCoordinates(0, 0, mapId2));
            entMan.AddComponent<TimerAlphaComponent>(entFlushed);
            timer.ScheduleAfter<TimerAlphaComponent>(entFlushed, TimeSpan.FromSeconds(1.0));
            Assert.That(timer.GetScheduledCount<TimerAlphaComponent>(), Is.EqualTo(1));

            entMan.FlushEntities();
            Assert.That(timer.GetScheduledCount<TimerAlphaComponent>(), Is.EqualTo(0));
            Assert.That(timer.HasAnyScheduled(entFlushed), Is.False);
        });
    }

    [Test]
    public async Task TestSameTickReentrancyAndSelfReschedule()
    {
        var server = StartTimerServer();
        await server.WaitIdleAsync();

        var entMan = server.ResolveDependency<IEntityManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var mapSys = entMan.System<SharedMapSystem>();
        var timer = entMan.System<EntityTimerSystem>();
        var helper = entMan.System<TimerTestHelperSystem>();

        EntityUid entFirst = default, entSecond = default, entSelfZero = default, entBetaTrigger = default, entAlphaFuture = default;

        await server.WaitAssertion(() =>
        {
            mapSys.CreateMap(out var mapId);
            var coords = new MapCoordinates(0, 0, mapId);
            var now = timing.CurTime;

            entFirst = entMan.Spawn(null, coords);
            entSecond = entMan.Spawn(null, coords);
            entSelfZero = entMan.Spawn(null, coords);
            entBetaTrigger = entMan.Spawn(null, coords);
            entAlphaFuture = entMan.Spawn(null, coords);

            var firstComp = entMan.AddComponent<TimerAlphaComponent>(entFirst);
            entMan.AddComponent<TimerAlphaComponent>(entSecond);
            var selfComp = entMan.AddComponent<TimerAlphaComponent>(entSelfZero);
            var betaComp = entMan.AddComponent<TimerBetaComponent>(entBetaTrigger);
            entMan.AddComponent<TimerAlphaComponent>(entAlphaFuture);

            firstComp.RescheduleTarget = entSecond;
            firstComp.RescheduleDelay = TimeSpan.FromSeconds(1.0);
            selfComp.RescheduleZeroCount = 1;
            betaComp.ScheduleAlphaZeroTarget = entAlphaFuture;

            timer.Schedule<TimerAlphaComponent>(entFirst, now + TimeSpan.FromMilliseconds(10));
            timer.Schedule<TimerAlphaComponent>(entSecond, now + TimeSpan.FromMilliseconds(20));
            timer.Schedule<TimerAlphaComponent>(entSelfZero, now + TimeSpan.FromMilliseconds(10));
            timer.Schedule<TimerAlphaComponent>(entAlphaFuture, now + TimeSpan.FromSeconds(10));
            timer.Schedule<TimerBetaComponent>(entBetaTrigger, now + TimeSpan.FromMilliseconds(10));
        });

        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Has.Count.EqualTo(2));
            Assert.That(helper.AlphaEvents, Has.None.Matches<(EntityUid Uid, uint)>(e => e.Uid == entSecond));
            Assert.That(helper.BetaEvents, Has.Count.EqualTo(1));
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entSecond), Is.True);
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entSelfZero), Is.True);
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entAlphaFuture), Is.True);
        });

        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            Assert.That(helper.AlphaEvents, Has.Count.EqualTo(4));
            Assert.That(helper.AlphaEvents, Has.Some.Matches<(EntityUid Uid, uint)>(e => e.Uid == entSelfZero));
            Assert.That(helper.AlphaEvents, Has.Some.Matches<(EntityUid Uid, uint)>(e => e.Uid == entAlphaFuture));
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entSelfZero), Is.False);
            Assert.That(timer.IsScheduled<TimerAlphaComponent>(entAlphaFuture), Is.False);
        });
    }

    [Reflect(false)]
    private sealed partial class TimerAlphaComponent : Component
    {
        public int CancelAfterFires;
        public int FireCount;
        public EntityUid? RescheduleTarget;
        public TimeSpan RescheduleDelay;
        public int RescheduleZeroCount;
    }

    [Reflect(false)]
    private sealed partial class TimerBetaComponent : Component
    {
        public bool CancelAfterFirst;
        public EntityUid? ScheduleAlphaZeroTarget;
    }

    [Reflect(false)]
    private sealed partial class TimerUnpauseOverrideComponent : Component;

    [Reflect(false)]
    private sealed partial class TimerTestHelperSystem : EntitySystem
    {
        [Dependency] private IGameTiming _timing = default!;
        [Dependency] private EntityTimerSystem _timer = default!;

        public readonly List<(EntityUid Uid, uint ElapsedCount)> AlphaEvents = new();
        public readonly List<(EntityUid Uid, uint ElapsedCount)> BetaEvents = new();

        public override void Initialize()
        {
            base.Initialize();

            SubscribeLocalEvent<TimerAlphaComponent, EntityTimerEvent<TimerAlphaComponent>>(OnAlpha);
            SubscribeLocalEvent<TimerBetaComponent, EntityTimerEvent<TimerBetaComponent>>(OnBeta);
            SubscribeLocalEvent<TimerUnpauseOverrideComponent, EntityUnpausedEvent>(
                OnOverrideUnpaused,
                before: [typeof(EntityTimerSystem)]);
        }

        private void OnAlpha(Entity<TimerAlphaComponent> ent, ref EntityTimerEvent<TimerAlphaComponent> args)
        {
            AlphaEvents.Add((ent.Owner, args.ElapsedCount));
            ent.Comp.FireCount++;

            if (ent.Comp.CancelAfterFires > 0 && ent.Comp.FireCount >= ent.Comp.CancelAfterFires)
                _timer.Cancel(ent);

            if (ent.Comp.RescheduleTarget is { } target)
                _timer.ScheduleAfter<TimerAlphaComponent>(target, ent.Comp.RescheduleDelay);

            if (ent.Comp.RescheduleZeroCount > 0)
            {
                ent.Comp.RescheduleZeroCount--;
                _timer.Schedule(ent, TimeSpan.Zero, args.Meta);
            }
        }

        private void OnBeta(Entity<TimerBetaComponent> ent, ref EntityTimerEvent<TimerBetaComponent> args)
        {
            BetaEvents.Add((ent.Owner, args.ElapsedCount));
            if (ent.Comp.CancelAfterFirst)
                _timer.Cancel(ent);

            if (ent.Comp.ScheduleAlphaZeroTarget is { } target)
                _timer.Schedule<TimerAlphaComponent>(target, TimeSpan.Zero);
        }

        private void OnOverrideUnpaused(Entity<TimerUnpauseOverrideComponent> ent, ref EntityUnpausedEvent args)
        {
            _timer.Schedule(ent, _timing.CurTime + TimeSpan.FromSeconds(0.2));
        }
    }
}
