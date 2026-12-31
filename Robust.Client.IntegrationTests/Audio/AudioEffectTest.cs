using Moq;
using NUnit.Framework;
using Robust.Client.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Effects;
using Robust.Shared.Audio.Sources;
using Robust.Shared.Audio.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Player;
using Robust.Shared.Utility;
using Robust.UnitTesting;

namespace Robust.Client.IntegrationTests.Audio;

[TestFixture]
[TestOf(typeof(AudioSystem))]
public sealed class AudioEffectTest : RobustIntegrationTest
{
    private static readonly ResPath TestSound = new("/Audio/effect_test.wav");

    /// <summary>
    /// Checks that headless clients use dummy effects instead of calling into OpenAL.
    /// </summary>
    [Test]
    public async Task HeadlessEffects()
    {
        var client = StartClient();
        await client.WaitIdleAsync();
        await client.WaitPost(() => client.ResolveDependency<IBaseClient>().StartSinglePlayer());

        await client.WaitAssertion(() =>
        {
            var audio = client.System<SharedAudioSystem>();
            var effect = audio.CreateEffect();
            var auxiliary = audio.CreateAuxiliary();

            Assert.That(effect.Component.Effect, Is.TypeOf<DummyAudioEffect>());
            Assert.That(auxiliary.Component.Auxiliary, Is.TypeOf<DummyAuxiliaryAudio>());

            audio.SetEffectPreset(effect.Entity, effect.Component, ReverbPresets.Hangar);
            audio.SetEffect(auxiliary.Entity, auxiliary.Component, effect.Entity);

            client.EntMan.DeleteEntity(auxiliary.Entity);
            client.EntMan.DeleteEntity(effect.Entity);
        });
    }

    /// <summary>
    /// Checks that an effect set by the server ends up on the client's audio source with the right properties,
    /// no matter what order the entities get networked in, and that the slot gets cleaned up afterwards.
    /// </summary>
    [Test]
    public async Task NetworkedEffects([Values] bool audioFirst)
    {
        IAuxiliaryAudio? sourceAuxiliary = null;
        float? slotDecayTime = null;

        var source = new Mock<IAudioSource>();
        source.SetupAllProperties();
        source.Setup(x => x.SetAuxiliary(It.IsAny<IAuxiliaryAudio?>()))
            .Callback<IAuxiliaryAudio?>(x => sourceAuxiliary = x);

        // OpenAL copies the effect's properties when it's set, so do the same here
        var slot = new Mock<IAuxiliaryAudio>();
        slot.Setup(x => x.SetEffect(It.IsAny<IAudioEffect?>()))
            .Callback<IAudioEffect?>(x => slotDecayTime = x?.DecayTime);

        var manager = new Mock<IAudioInternal>();
        manager.Setup(x => x.CreateAudioSource(It.IsAny<AudioStream>())).Returns(source.Object);
        manager.Setup(x => x.CreateAuxiliaryAudio()).Returns(slot.Object);
        manager.Setup(x => x.CreateAudioEffect()).Returns(() =>
        {
            var effect = new Mock<IAudioEffect>();
            effect.SetupAllProperties();
            return effect.Object;
        });
        manager.Setup(x => x.LoadAudioWav(It.IsAny<Stream>(), It.IsAny<string?>()))
            .Returns(() => new AudioStream(manager.Object, 0, null, TimeSpan.FromSeconds(10), 1));

        var server = StartServer(new ServerIntegrationOptions { Pool = false });
        var client = StartClient(new ClientIntegrationOptions
        {
            Pool = false,
            InitIoC = () =>
            {
                IoCManager.RegisterInstance<IAudioManager>(manager.Object, overwrite: true);
                IoCManager.RegisterInstance<IAudioInternal>(manager.Object, overwrite: true);
            },
        });

        await Task.WhenAll(client.WaitIdleAsync(), server.WaitIdleAsync());

        using var content = new MemoryContentRoot();
        content.AddOrUpdateFile(TestSound.ToRelativePath(), CreateWav(TimeSpan.FromSeconds(10)));
        server.ResolveDependency<IResourceManager>().AddRoot(ResPath.Root, content);
        client.ResolveDependency<IResourceManager>().AddRoot(ResPath.Root, content);

        await client.Connect(server);
        await RunTicksSync(server, client, 10);
        await server.WaitPost(() => server.PlayerMan.JoinGame(server.PlayerMan.Sessions.Single()));
        await RunTicksSync(server, client, 10);

        var audio = server.System<SharedAudioSystem>();
        EntityUid effect = default;
        EntityUid auxiliary = default;

        await server.WaitPost(() =>
        {
            var sound = audioFirst ? PlaySound() : null;

            var (auxiliaryUid, auxiliaryComp) = audio.CreateAuxiliary();
            var (effectUid, effectComp) = audio.CreateEffect();
            auxiliary = auxiliaryUid;
            effect = effectUid;

            audio.SetEffectPreset(effect, effectComp, ReverbPresets.Hangar);
            audio.SetEffect(auxiliary, auxiliaryComp, effect);

            sound ??= PlaySound();
            Assert.That(sound, Is.Not.Null);
            audio.SetAuxiliary(sound!.Value.Entity, sound.Value.Component, auxiliary);
        });

        await RunTicksSync(server, client, 10);

        Assert.That(sourceAuxiliary, Is.SameAs(slot.Object));
        Assert.That(slotDecayTime, Is.EqualTo(ReverbPresets.Hangar.DecayTime));

        // Changing the effect should update slots that are already using it
        await server.WaitPost(() =>
        {
            var effectComp = server.EntMan.GetComponent<AudioEffectComponent>(effect);
            audio.SetEffectPreset(effect, effectComp, ReverbPresets.Bathroom);
        });

        await RunTicksSync(server, client, 10);

        Assert.That(slotDecayTime, Is.EqualTo(ReverbPresets.Bathroom.DecayTime));

        // Slots copy the effect, so deleting it needs to clear them
        await server.WaitPost(() => server.EntMan.DeleteEntity(effect));
        await RunTicksSync(server, client, 10);

        Assert.That(slotDecayTime, Is.Null);
        slot.Verify(x => x.Dispose(), Times.Never);

        await server.WaitPost(() => server.EntMan.DeleteEntity(auxiliary));
        await RunTicksSync(server, client, 10);

        slot.Verify(x => x.Dispose(), Times.Once);

        (EntityUid Entity, AudioComponent Component)? PlaySound()
        {
            var sound = audio.PlayGlobal(new ResolvedPathSpecifier(TestSound), Filter.Broadcast(), false);

            // Slots use global overrides, which get sent in the order they were added and before anything else
            // The sound needs one too, otherwise the client would always receive it last
            audio.SetMapAudio(sound);
            return sound;
        }
    }

    private static byte[] CreateWav(TimeSpan length)
    {
        const int sampleRate = 8000;
        var samples = (int) (length.TotalSeconds * sampleRate);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        writer.Write("RIFF"u8);
        writer.Write(36 + samples);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short) 1);
        writer.Write((short) 1);
        writer.Write(sampleRate);
        writer.Write(sampleRate);
        writer.Write((short) 1);
        writer.Write((short) 8);
        writer.Write("data"u8);
        writer.Write(samples);

        for (var i = 0; i < samples; i++)
        {
            writer.Write((byte) 128);
        }

        return stream.ToArray();
    }
}
