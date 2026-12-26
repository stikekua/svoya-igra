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
        if (e.NewValue is SubmissionRow row) ((SubmissionsViewModel)DataContext).Selected = row;
    }

    private void OnTopicClick(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is SubmissionTopic topic) topic.IsExpanded = !topic.IsExpanded;
    }
}
