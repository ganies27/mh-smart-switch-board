using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MH.SmartSwitchBoard.UI;

/// <summary>Colours for controls built in code. Keep in sync with Theme.xaml.</summary>
internal static class Palette
{
    public static readonly Brush Accent = Make(0x1F, 0x6F, 0xEB);
    public static readonly Brush Ink = Make(0x1B, 0x24, 0x30);
    public static readonly Brush Muted = Make(0x66, 0x70, 0x85);
    public static readonly Brush Line = Make(0xD5, 0xDC, 0xE6);
    public static readonly Brush White = Make(0xFF, 0xFF, 0xFF);

    private static Brush Make(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// A  [ - | 3 | + ]  whole-number input. Click the buttons, type digits, use the mouse wheel
/// or the Up/Down keys. Built in code so it needs no XAML of its own.
/// </summary>
internal sealed class CountStepper : Border
{
    private readonly TextBox _box;
    private readonly Button _minus;
    private readonly Button _plus;
    private int _value;
    private bool _updatingText;

    public event EventHandler? ValueChanged;

    public int Minimum { get; set; } = 0;
    public int Maximum { get; set; } = 99;

    public int Value
    {
        get => _value;
        set => Apply(value);
    }

    public CountStepper()
    {
        Height = 34;
        MinWidth = 88;
        CornerRadius = new CornerRadius(7);
        BorderThickness = new Thickness(1);
        BorderBrush = Palette.Line;
        Background = Palette.White;
        SnapsToDevicePixels = true;

        _minus = new Button { Content = "−", Width = 28 };          // minus sign
        _plus = new Button { Content = "+", Width = 28 };
        _box = new TextBox
        {
            Text = "0",
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Palette.Ink,
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            MaxLength = 2
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_minus, 0);
        Grid.SetColumn(_box, 1);
        Grid.SetColumn(_plus, 2);
        grid.Children.Add(_minus);
        grid.Children.Add(_box);
        grid.Children.Add(_plus);
        Child = grid;

        _minus.Click += (_, _) => Apply(_value - 1);
        _plus.Click += (_, _) => Apply(_value + 1);

        // Digits only; wrong text (e.g. pasted letters) falls back to the last good value.
        _box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        _box.TextChanged += (_, _) =>
        {
            if (_updatingText) return;
            if (int.TryParse(_box.Text, out int v)) Apply(v, rewriteText: false);
            else if (_box.Text.Length == 0) Apply(Minimum, rewriteText: false);
            else RewriteText();
        };
        _box.LostFocus += (_, _) => RewriteText();
        _box.GotKeyboardFocus += (_, _) => _box.SelectAll();
        _box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Up) { Apply(_value + 1); e.Handled = true; }
            else if (e.Key == Key.Down) { Apply(_value - 1); e.Handled = true; }
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (!_box.IsKeyboardFocusWithin) return;   // do not hijack scrolling of the dialog
            Apply(_value + (e.Delta > 0 ? 1 : -1));
            e.Handled = true;
        };

        // Theme styles are only reachable once we are in the visual tree.
        Loaded += (_, _) =>
        {
            if (TryFindResource("StepButton") is Style s)
            {
                _minus.Style = s;
                _plus.Style = s;
            }
        };
    }

    /// <summary>Put the keyboard cursor in the number box, ready to type.</summary>
    public void FocusInput()
    {
        _box.Focus();
        _box.SelectAll();
    }

    private void Apply(int value, bool rewriteText = true)
    {
        int clamped = Math.Max(Minimum, Math.Min(Maximum, value));
        bool changed = clamped != _value;
        _value = clamped;
        if (rewriteText || clamped != value) RewriteText();
        if (changed) ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RewriteText()
    {
        _updatingText = true;
        _box.Text = _value.ToString();
        _box.CaretIndex = _box.Text.Length;
        _updatingText = false;
    }
}
