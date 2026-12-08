using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MH.SmartSwitchBoard.Core;

namespace MH.SmartSwitchBoard.UI;

/// <summary>
/// What the pop-up edits. The caller fills it in, shows the dialog, and reads the same object back.
/// Evaluate / ValidateId are callbacks so the dialog needs no knowledge of Revit.
/// </summary>
internal sealed class BoardDialogModel
{
    public string Title { get; set; } = "Switch board";
    public string Subtitle { get; set; } = "";
    public string OkText { get; set; } = "OK";

    public string Id { get; set; } = "";
    public BoardCounts Counts { get; set; } = new();
    public double HeightMm { get; set; } = 1200;
    public IReadOnlyList<double> HeightPresetsMm { get; set; } = Array.Empty<double>();

    /// <summary>Counts -> modules used, chosen box, spare slots, or an error text.</summary>
    public Func<BoardCounts, BoardSizing> Evaluate { get; set; } = _ => new BoardSizing();

    /// <summary>Returns an error text if the ID is not acceptable (empty / already used), else null.</summary>
    public Func<string, string?> ValidateId { get; set; } = _ => null;
}

/// <summary>
/// The pop-up that opens next to the click: device counts per rating, height, and a live
/// "modules used -> board size" readout that updates as you type.
/// </summary>
internal partial class BoardDialog : Window
{
    private readonly BoardDialogModel _model;
    private bool _ready;

    public BoardDialog(BoardDialogModel model)
    {
        _model = model;
        InitializeComponent();

        TitleText.Text = model.Title;
        SubtitleText.Text = model.Subtitle;
        OkButton.Content = model.OkText;

        IdBox.Text = model.Id;
        Sw6.Value = model.Counts.Switch6;
        Sw16.Value = model.Counts.Switch16;
        Sw20.Value = model.Counts.Switch20;
        Sk6.Value = model.Counts.Socket6;
        Sk16.Value = model.Counts.Socket16;
        Sk20.Value = model.Counts.Socket20;
        Reg1.Value = model.Counts.Regulator1M;
        Reg2.Value = model.Counts.Regulator2M;
        HeightBox.Text = model.HeightMm.ToString("0.##", CultureInfo.InvariantCulture);

        // Height preset chips: click to fill the box.
        foreach (double preset in model.HeightPresetsMm)
        {
            var chip = new Button
            {
                Content = preset.ToString("0.##", CultureInfo.InvariantCulture),
                Tag = preset
            };
            chip.Click += (_, _) => HeightBox.Text = ((double)chip.Tag).ToString("0.##", CultureInfo.InvariantCulture);
            PresetPanel.Children.Add(chip);
        }
        Loaded += (_, _) =>
        {
            // Chips are styled after load: the theme is only reachable inside the visual tree.
            if (TryFindResource("ChipButton") is Style chipStyle)
                foreach (var child in PresetPanel.Children.OfType<Button>()) child.Style = chipStyle;
            // Focus the first counter, ready to type.
            Sw6.FocusInput();
        };

        foreach (var s in new[] { Sw6, Sw16, Sw20, Sk6, Sk16, Sk20, Reg1, Reg2 })
            s.ValueChanged += (_, _) => Recalculate();
        HeightBox.TextChanged += (_, _) => Recalculate();
        IdBox.TextChanged += (_, _) => Recalculate();

        _ready = true;
        Recalculate();
    }

    private BoardCounts ReadCounts() => new()
    {
        Switch6 = Sw6.Value, Switch16 = Sw16.Value, Switch20 = Sw20.Value,
        Socket6 = Sk6.Value, Socket16 = Sk16.Value, Socket20 = Sk20.Value,
        Regulator1M = Reg1.Value, Regulator2M = Reg2.Value
    };

    private bool TryReadHeight(out double mm)
    {
        var text = HeightBox.Text.Trim().Replace(',', '.');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out mm)
               && mm >= 0 && mm <= 10000;
    }

    /// <summary>Recompute the live readout and enable/disable the OK button.</summary>
    private void Recalculate()
    {
        if (!_ready) return;

        var sizing = _model.Evaluate(ReadCounts());
        UsedText.Text = sizing.Used.ToString(CultureInfo.InvariantCulture);

        string? problem = null;

        if (sizing.IsValid)
        {
            var size = sizing.Size!;
            BoardText.Text = size.Label;
            string spare = sizing.Blank == 0
                ? "board is full"
                : sizing.Blank == 1 ? "1 spare module" : $"{sizing.Blank} spare modules";
            string reserve = sizing.Reserve > 0 ? $"  (incl. {sizing.Reserve} reserved)" : "";
            DetailText.Text = $"{BomBuilder.FormatMm(size.WidthMm)} × {BomBuilder.FormatMm(size.HeightMm)} × " +
                              $"{BomBuilder.FormatMm(size.DepthMm)} mm  ·  {spare}{reserve}";
        }
        else
        {
            BoardText.Text = "–";
            DetailText.Text = "";
            problem = sizing.Error;
        }

        if (problem == null && !TryReadHeight(out _))
            problem = "Height must be a number between 0 and 10000 mm.";
        if (problem == null)
            problem = _model.ValidateId(IdBox.Text.Trim());

        ErrorText.Text = problem ?? "";
        ErrorText.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        OkButton.IsEnabled = problem == null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!OkButton.IsEnabled || !TryReadHeight(out double height)) return;

        _model.Id = IdBox.Text.Trim();
        _model.Counts = ReadCounts();
        _model.HeightMm = height;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>The window has no title bar, so the header strip acts as the drag handle.</summary>
    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
