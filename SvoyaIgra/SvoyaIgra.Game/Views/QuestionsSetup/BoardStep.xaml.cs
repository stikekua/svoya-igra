using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SvoyaIgra.Game.ViewModels;

namespace SvoyaIgra.Game.Views.QuestionsSetup;

/// <summary>The board tree: selection opens the panel; a topic dragged onto another topic swaps the two.</summary>
public partial class BoardStep : UserControl
{
    public static readonly DependencyProperty RoundsProperty =
        DependencyProperty.Register(nameof(Rounds), typeof(IEnumerable), typeof(BoardStep));

    /// <summary>The rounds shown: the Board step's Tree or the Final step's FinalTree.</summary>
    public IEnumerable Rounds
    {
        get => (IEnumerable)GetValue(RoundsProperty);
        set => SetValue(RoundsProperty, value);
    }

    private Point _dragStart;
    private SetupTopicNode _dragged;

    public BoardStep() => InitializeComponent();

    private QuestionsSetupViewModel Vm => DataContext as QuestionsSetupViewModel;

    private async void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (Vm == null || e.NewValue is SetupRoundNode || ReferenceEquals(e.NewValue, Vm.SelectedNode)) return;
        if (e.NewValue != null) await Vm.SelectNodeAsync(e.NewValue);
    }

    private void Tree_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(Tree);
        _dragged = TopicAt(e.OriginalSource as DependencyObject);
    }

    private void Tree_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragged == null || e.LeftButton != MouseButtonState.Pressed || Vm?.IsReadOnly != false) return;
        var d = e.GetPosition(Tree) - _dragStart;
        if (System.Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance &&
            System.Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var topic = _dragged;
        _dragged = null;
        DragDrop.DoDragDrop(Tree, topic, DragDropEffects.Move);
    }

    private async void Tree_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(SetupTopicNode)) is not SetupTopicNode from || TopicAt(e.OriginalSource as DependencyObject) is not { } to) return;
        if (from == to || from.Round > 3 || to.Round > 3) return;
        await Vm.MoveTopicAsync(from, to.Round, to.TopicOrder);
    }

    /// <summary>The topic under an element: its own row, or the row of a cell inside it.</summary>
    private static SetupTopicNode TopicAt(DependencyObject source)
    {
        for (var d = source; d != null; d = VisualTreeHelper.GetParent(d))
            if (d is TreeViewItem { DataContext: SetupTopicNode topic }) return topic;
        return null;
    }
}
