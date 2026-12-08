using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MH.SmartSwitchBoard.UI;

/// <summary>One line of the "Boards in project" list.</summary>
internal sealed class BoardRow
{
    public long ElementId { get; init; }
    public string Id { get; init; } = "";
    public string Level { get; init; } = "";
    public string Used { get; init; } = "";
    public string Box { get; init; } = "";
    public string HeightText { get; init; } = "";

    /// <summary>The raw ID (blank stays blank) for sorting and duplicate checks.</summary>
    public string SortKey { get; init; } = "";
}

/// <summary>
/// The side panel. It only shows things and forwards clicks: every button queues an action on the
/// <see cref="ActionBridge"/>, because Revit's model may only be touched from inside Revit's own context.
/// </summary>
internal partial class DockPane : UserControl
{
    /// <summary>The one panel instance (Revit shows the same control wherever it is docked).</summary>
    public static DockPane? Current { get; private set; }

    private bool _updating;

    public DockPane()
    {
        InitializeComponent();
        Current = this;

        _updating = true;
        KeepLeaderBox.IsChecked = PaneState.KeepLeader;
        FillTagTypes(Array.Empty<string>());
        _updating = false;

        PaneState.StatusChanged += text => OnUi(() => StatusText.Text = text);

        // Whenever the panel is shown (or re-docked), re-read the project.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) ActionBridge.Raise(ActionKind.Refresh);
        };
    }

    // ------------------------------------------------------------------ display

    /// <summary>Called by <see cref="PaneRefresh"/>. Fills the list, the fix-IDs bar and the tag types.</summary>
    public void ShowBoards(IReadOnlyList<BoardRow> rows, int idProblems, IReadOnlyList<string> tagTypes)
    {
        OnUi(() =>
        {
            BoardList.ItemsSource = rows;
            bool any = rows.Count > 0;
            BoardList.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            ListButtons.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            BoardsTitle.Text = any ? $"BOARDS IN PROJECT ({rows.Count})" : "BOARDS IN PROJECT";

            FixBar.Visibility = idProblems > 0 ? Visibility.Visible : Visibility.Collapsed;
            FixText.Text = idProblems == 1
                ? "1 board has a blank or repeated ID."
                : $"{idProblems} boards have a blank or repeated ID.";

            FillTagTypes(tagTypes);
        });
    }

    private void FillTagTypes(IReadOnlyList<string> projectTypes)
    {
        // Before the tag family is loaded into a project, offer the configured type so the box is never empty.
        var items = projectTypes.Count > 0
            ? projectTypes.ToList()
            : new List<string> { Env.Settings.Families.Tag.TypeName };

        string wanted = PaneState.TagTypeName ?? Env.Settings.Families.Tag.TypeName;

        bool before = _updating;
        _updating = true;
        TagTypeBox.ItemsSource = items;
        TagTypeBox.SelectedItem = items.FirstOrDefault(i => string.Equals(i, wanted, StringComparison.OrdinalIgnoreCase))
                                  ?? items[0];
        _updating = before;
    }

    private void OnUi(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.BeginInvoke(action);
    }

    private long SelectedElementId => (BoardList.SelectedItem as BoardRow)?.ElementId ?? -1;

    // ------------------------------------------------------------------ buttons

    private void Place_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.Place);

    private void Edit_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.Edit);

    private void Tags_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.Tags);

    private void Dimensions_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.Dimensions);

    private void Schedule_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.Schedule);

    private void Bom_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.Bom);

    private void FixIds_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.FixIds);

    private void Update3D_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.Update3D);

    private void Refresh_Click(object sender, RoutedEventArgs e) => ActionBridge.Raise(ActionKind.Refresh);

    private void ShowBoard_Click(object sender, RoutedEventArgs e)
    {
        long id = SelectedElementId;
        if (id >= 0) ActionBridge.Raise(ActionKind.Select, id);
        else StatusText.Text = "Pick a board in the list first.";
    }

    private void EditSelected_Click(object sender, RoutedEventArgs e)
    {
        long id = SelectedElementId;
        if (id >= 0) ActionBridge.Raise(ActionKind.Edit, id);
        else StatusText.Text = "Pick a board in the list first.";
    }

    private void BoardList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        long id = SelectedElementId;
        if (id >= 0) ActionBridge.Raise(ActionKind.Edit, id);
    }

    // ----------------------------------------------------------------- settings

    private void TagType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        PaneState.TagTypeName = TagTypeBox.SelectedItem as string;
    }

    private void KeepLeader_Changed(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        PaneState.KeepLeader = KeepLeaderBox.IsChecked == true;
    }

    private void DataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Env.DataDir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            StatusText.Text = "Could not open the data folder: " + Env.DataDir;
        }
    }
}
