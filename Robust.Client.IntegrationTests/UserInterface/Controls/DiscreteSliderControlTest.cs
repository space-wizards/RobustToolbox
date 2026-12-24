using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;

namespace Robust.UnitTesting.Client.UserInterface.Controls;

[TestFixture]
[TestOf(typeof(DiscreteSlider))]
public sealed class DiscreteSliderControlTest : RobustUnitTest
{
    public override UnitTestProject Project => UnitTestProject.Client;

    [OneTimeSetUp]
    public void Setup()
    {
        IoCManager.Resolve<IUserInterfaceManagerInternal>().InitializeTesting();
    }

    [Test]
    public void TestSelect()
    {
        var slider = new DiscreteSlider { Values = [0.25f, 0.5f, 1f, 2f, 4f] };
        Assert.That(slider.MaxValue, Is.EqualTo(4f));

        // Moving the slider snaps to the closest value's position.
        slider.Value = 2.6f;
        Assert.That(slider.SelectedIndex, Is.EqualTo(3));
        Assert.That(slider.SelectedValue, Is.EqualTo(2f));

        // Positions are evenly spaced, even though the values aren't.
        slider.SetAsRatio(1f);
        Assert.That(slider.SelectedValue, Is.EqualTo(4f));

        slider.SelectClosestWithoutEvent(1.4f);
        Assert.That(slider.SelectedValue, Is.EqualTo(1f));
        slider.SelectClosestWithoutEvent(100f);
        Assert.That(slider.SelectedValue, Is.EqualTo(4f));
    }

    [Test]
    public void TestChangeValues()
    {
        var slider = new DiscreteSlider { Values = [1f, 2f, 3f] };
        slider.Value = 2;

        // Fewer values clamp the selection.
        slider.Values = [5f, 6f];
        Assert.That(slider.SelectedValue, Is.EqualTo(6f));

        slider.Values = [];
        Assert.That(slider.SelectedIndex, Is.EqualTo(-1));
        Assert.That(slider.SelectedValue, Is.Null);
    }
}
