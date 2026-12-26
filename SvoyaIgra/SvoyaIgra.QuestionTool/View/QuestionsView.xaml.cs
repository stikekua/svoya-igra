using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class QuestionsView : UserControl
{
    public QuestionsView() => InitializeComponent();

    /// <summary>A topic has no card: the one of the question that was selected last stays.</summary>
    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is QuestionNode question) ((QuestionsViewModel)DataContext).Selected = question;
    }

    /// <summary>A click on the name of a topic opens or closes it, not only one on the arrow.</summary>
    private void OnTopicClick(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is TopicNode topic) topic.IsExpanded = !topic.IsExpanded;
    }
}
