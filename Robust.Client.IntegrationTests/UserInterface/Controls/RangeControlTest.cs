using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;

namespace Robust.UnitTesting.Client.UserInterface.Controls;

[TestFixture]
[TestOf(typeof(Robust.Client.UserInterface.Controls.Range))]
public sealed class RangeControlTest : RobustUnitTest
{
    public override UnitTestProject Project => UnitTestProject.Client;

    [OneTimeSetUp]
    public void Setup()
    {
        IoCManager.Resolve<IUserInterfaceManagerInternal>().InitializeTesting();
    }

    [Test]
    public void TestStep()
    {
        var slider = new Slider { MinValue = 0.5f, MaxValue = 4f, Step = 0.5f };
        var changes = 0;
        slider.OnValueChanged += _ => changes++;

        slider.Value = 2.3f;
        Assert.That(slider.Value, Is.EqualTo(2.5f));
        Assert.That(changes, Is.EqualTo(1));

        // Snaps to the same step, so it doesn't change.
        slider.Value = 2.6f;
        Assert.That(slider.Value, Is.EqualTo(2.5f));
        Assert.That(changes, Is.EqualTo(1));

        slider.SetValueWithoutEvent(1.2f);
        Assert.That(slider.Value, Is.EqualTo(1f));

        // Ratio 0.4 is 1.9, which snaps to 2.
        slider.SetAsRatio(0.4f);
        Assert.That(slider.Value, Is.EqualTo(2f));

        // Still clamped to the range.
        slider.Value = 10f;
        Assert.That(slider.Value, Is.EqualTo(4f));

        // Changing the step snaps the current value.
        slider.Value = 1f;
        slider.Step = 1.5f;
        Assert.That(slider.Value, Is.EqualTo(0.5f));
    }

    /// <summary>
    /// Steps are counted from the MinValue.
    /// </summary>
    [Test]
    public void TestStepFromMin()
    {
        var slider = new Slider { MinValue = 0.25f, MaxValue = 3f, Step = 1f };
        slider.Value = 1.5f;
        Assert.That(slider.Value, Is.EqualTo(1.25f));
    }

    [Test]
    public void TestNoStep()
    {
        var slider = new Slider { MinValue = 0f, MaxValue = 4f };
        slider.Value = 2.3f;
        Assert.That(slider.Value, Is.EqualTo(2.3f));
    }
}
