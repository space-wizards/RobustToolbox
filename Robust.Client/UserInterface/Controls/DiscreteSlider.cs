using System;
using System.Collections.Generic;
using System.Linq;

namespace Robust.Client.UserInterface.Controls;

/// <summary>
/// A <see cref="Slider"/> that selects one of a list of <see cref="Values"/>.
/// </summary>
[Virtual]
public class DiscreteSlider : Slider
{
    private float[] _values = [];

    public DiscreteSlider()
    {
        MinValue = 0;
        MaxValue = 0;
        Step = 1;
    }

    /// <summary>
    /// The values that can be selected.
    /// </summary>
    public IReadOnlyList<float> Values
    {
        get => _values;
        set
        {
            _values = value.ToArray();
            MaxValue = Math.Max(0, _values.Length - 1);
        }
    }

    /// <summary>
    /// The index of the selected value in <see cref="Values"/>.
    /// -1 if there are no values.
    /// </summary>
    public int SelectedIndex => _values.Length == 0 ? -1 : (int) MathF.Round(Value);

    /// <summary>
    /// The selected value.
    /// null if there are no values.
    /// </summary>
    public float? SelectedValue => SelectedIndex < 0 ? null : _values[SelectedIndex];

    /// <summary>
    /// Selects the value closest to the given one without raising <see cref="Range.OnValueChanged"/>.
    /// </summary>
    public void SelectClosestWithoutEvent(float value)
    {
        if (_values.Length == 0)
            return;

        var closest = 0;
        for (var i = 1; i < _values.Length; i++)
        {
            if (MathF.Abs(_values[i] - value) < MathF.Abs(_values[closest] - value))
                closest = i;
        }

        SetValueWithoutEvent(closest);
    }
}
