using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class GamesView : UserControl
{
    private (int Round, int TopicOrder)? _inSight;

    public GamesView()
    {
        InitializeComponent();
        Loaded += (_, _) => PropertyChangedEventManager.AddHandler((GamesViewModel)DataContext, OnRowChanged, nameof(GamesViewModel.Row));
        Unloaded += (_, _) =>
        {
            if (DataContext is GamesViewModel games) PropertyChangedEventManager.RemoveHandler(games, OnRowChanged, nameof(GamesViewModel.Row));
        };
    }

    /// <summary>What there is to choose from opens under the board and would hide the row; the check leads to rows that are out of sight.</summary>
    private void OnRowChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        var row = (DataContext as GamesViewModel)?.Row;
        var place = row == null ? ((int, int)?)null : (row.Round, row.TopicOrder);
        if (place == _inSight) return; // the same one, read again after a change somewhere else
        _inSight = place;
        if (row != null) Find(Board, row)?.BringIntoView();
    });

    /// <summary>The wheel scrolls the page. A closed list would take the next one instead, and here that is saved at once.</summary>
    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at is Visual; at = VisualTreeHelper.GetParent(at))
        {
            if (at is not ComboBox { IsDropDownOpen: false }) continue;
            e.Handled = true;
            Page.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
            return;
        }
    }

    private static FrameworkElement? Find(DependencyObject parent, BoardRow row)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement found && found.DataContext == row) return found;
            if (Find(child, row) is { } deeper) return deeper;
        }
        return null;
    }
}
