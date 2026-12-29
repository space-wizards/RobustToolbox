using System;
using System.Globalization;
using System.Numerics;

namespace Robust.Client.UserInterface.Controls;

/// <summary>
/// Number input LineEdit with increment buttons.
/// </summary>
[Virtual]
public class FloatSpinBox : BoxContainer
{
    private readonly LineEdit _lineEdit;
    private float _value;

    /// <summary>
    /// Determines whether the SpinBox value gets changed by the input text.
    /// </summary>
    public Func<float, bool>? IsValid { get; set; }

    /// <summary>
    /// Raised on value of control being changed.
    /// </summary>
    public event Action<FloatSpinBoxEventArgs>? OnValueChanged;

    /// <summary>
    /// Get or set step size for changing control value.
    /// </summary>
    public float StepSize
    {
        get;
        set => field = Math.Max(value, MathF.Pow(10, -Precision));
    }

    /// <summary>
    /// Get or set precision for control value. Updates <see cref="StepSize"/>.
    /// </summary>
    public byte Precision
    {
        get;
        set
        {
            field = value;
            StepSize = StepSize;

            Value = MathF.Round(Value, Precision);
            OnValueChanged?.Invoke(new FloatSpinBoxEventArgs(this, _value));
        }
    }

    /// <summary>
    /// Current value set on control.
    /// </summary>
    public float Value
    {
        get => _value;
        set
        {
            if (IsValid != null && !IsValid(value))
            {
                return;
            }

            _value = value;
            UpdateTextValue();
        }
    }

    public FloatSpinBox(): this(.1f, 1)
    {
    }

    public FloatSpinBox(float stepSize, byte precision)
    {
        Orientation = LayoutOrientation.Horizontal;
        MouseFilter = MouseFilterMode.Pass;

        _lineEdit = new LineEdit
        {
            MinSize = new Vector2(40, 0),
            HorizontalExpand = true,
        };
        AddChild(_lineEdit);

        Value = 0;

        _lineEdit.OnFocusExit += TextChanged;
        _lineEdit.OnTextEntered += TextChanged;
        // step size can not be lesser than precision
        Precision = precision;
        StepSize = stepSize;
        AddButton("-", 0, SpinBox.LeftButtonStyle, true);
        AddButton("+", ChildCount, SpinBox.RightButtonStyle, false);
    }

    /// <inheritdoc/>
    public override bool HasKeyboardFocus()
    {
        return _lineEdit.HasKeyboardFocus();
    }

    private Button AddButton(string text, int pos, string style, bool inverse)
    {
        var btn = new Button
        {
            Text = text,
            StyleClasses = { style }
        };
        btn.OnPressed += _ =>
        {
            Value += inverse ? -StepSize : StepSize;
            OnValueChanged?.Invoke(new FloatSpinBoxEventArgs(this, _value));
        };
        AddChild(btn);
        btn.SetPositionInParent(pos);
        return btn;
    }

    private void TextChanged(LineEdit.LineEditEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.Text))
        {
            Value = 0;
            OnValueChanged?.Invoke(new FloatSpinBoxEventArgs(this, _value));
            return;
        }

        if (float.TryParse(args.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var res))
        {
            if (IsValid == null || IsValid(res))
            {
                Value = MathF.Round(res, Precision);
                OnValueChanged?.Invoke(new FloatSpinBoxEventArgs(this, _value));
                return;
            }
        }

        UpdateTextValue();
    }

    private void UpdateTextValue()
    {
        var cursorPos = _lineEdit.CursorPosition;
        _lineEdit.Text = _value.ToString("F" +  Precision, CultureInfo.InvariantCulture);
        _lineEdit.CursorPosition = cursorPos;
    }

    protected internal override void MouseWheel(GUIMouseWheelEventArgs args)
    {
        base.MouseWheel(args);

        if (!_lineEdit.HasKeyboardFocus())
            return;

        Value += StepSize * (args.Delta.Y > 0 ? 1 : -1);
    }

    /// <summary>
    /// Raised when value set to <see cref="FloatSpinBox"/> gets changed.
    /// </summary>
    public sealed class FloatSpinBoxEventArgs(FloatSpinBox control, float value) : EventArgs
    {
        /// <summary> Control that raised event. </summary>
        public FloatSpinBox Control { get; } = control;

        /// <summary> New value. </summary>
        public float Value { get; } = value;
    }
}
