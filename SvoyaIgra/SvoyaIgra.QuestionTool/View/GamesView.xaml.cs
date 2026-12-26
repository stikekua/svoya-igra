using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class GamesView : UserControl
{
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
        if (DataContext is GamesViewModel { Row: { } row }) Find(Board, row)?.BringIntoView();
    });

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
