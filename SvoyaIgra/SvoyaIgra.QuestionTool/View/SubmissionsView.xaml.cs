using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class SubmissionsView : UserControl
{
    public SubmissionsView() => InitializeComponent();

    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        var screen = (SubmissionsViewModel)DataContext;
        if (e.NewValue is SubmissionRow row) screen.Selected = row;
        // The buttons are about the topic: they must not act on another one than the one that is highlighted.
        else if (e.NewValue is SubmissionTopic topic && screen.Current != topic) screen.Selected = topic.Rows.FirstOrDefault();
    }

    private void OnTopicClick(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is SubmissionTopic topic) topic.IsExpanded = !topic.IsExpanded;
    }
}
