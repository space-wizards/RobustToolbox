using NUnit.Framework;
using Robust.Client.Audio;
using Robust.Client.Audio.Effects;
using Robust.Shared;
using Robust.Shared.IoC;
using Robust.UnitTesting;

namespace Robust.Client.IntegrationTests.Audio;

[TestFixture]
[TestOf(typeof(AudioManager))]
[Explicit("Server test-runners don't typically have the means of running OpenAL.")]
public sealed class AudioManagerTest : RobustIntegrationTest
{
    [Test]
    public async Task SwitchesAudioDevice()
    {
        var client = StartClient(new ClientIntegrationOptions
        {
            Pool = false,
            InitIoC = () =>
            {
                IoCManager.Register<IAudioManager, AudioManager>(overwrite: true);
                IoCManager.Register<IAudioInternal, AudioManager>(overwrite: true);
            },
        });

        await client.WaitIdleAsync();

        var audio = client.ResolveDependency<IAudioManager>();
        Assert.That(audio, Is.TypeOf<AudioManager>());

        var defaultDevice = audio.GetDefaultAudioDevice();
        var devices = audio.GetAudioDevices();
        var testDevice = devices.FirstOrDefault(device => device != defaultDevice) ?? defaultDevice;

        if (testDevice == null)
            Assert.Ignore("OpenAL did not expose any audio output devices.");

        await client.WaitAssertion(() =>
        {
            client.CfgMan.SetCVar(CVars.AudioDevice, testDevice);
            Assert.That(client.CfgMan.GetCVar(CVars.AudioDevice), Is.EqualTo(testDevice));

            client.CfgMan.SetCVar(CVars.AudioDevice, string.Empty);
            Assert.That(client.CfgMan.GetCVar(CVars.AudioDevice), Is.Empty);
        });
    }

    /// <summary>
    /// OpenAL only has a limited amount of effect slots and won't delete ones that are still in use,
    /// so check that disposing them actually frees them.
    /// </summary>
    [Test]
    public async Task AuxiliarySlotsAreFreed([Values] bool buffered)
    {
        var client = StartClient(new ClientIntegrationOptions
        {
            Pool = false,
            InitIoC = () =>
            {
                IoCManager.Register<IAudioManager, AudioManager>(overwrite: true);
                IoCManager.Register<IAudioInternal, AudioManager>(overwrite: true);
            },
        });

        await client.WaitIdleAsync();

        await client.WaitAssertion(() =>
        {
            var audio = (AudioManager) client.ResolveDependency<IAudioInternal>();

            if (!audio.IsEfxSupported)
                Assert.Ignore("OpenAL does not support EFX.");

            var stream = audio.LoadAudioRaw(new short[100], 1, 44100);
            using var source = buffered
                ? ((IAudioInternal) audio).CreateBufferedAudioSource(2)
                : audio.CreateAudioSource(stream);
            Assert.That(source, Is.Not.Null);

            for (var i = 0; i < 200; i++)
            {
                using var slot = audio.CreateAuxiliaryAudio();
                Assert.That(slot, Is.TypeOf<AuxiliaryAudio>(), $"Ran out of slots after {i}");
                source!.SetAuxiliary(slot);
            }
        });
    }
}
