using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class QuestionsView : UserControl
{
    public QuestionsView() => InitializeComponent();

    private TopicNode? _justSelected;

    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        var questions = (QuestionsViewModel)DataContext;
        if (e.NewValue is QuestionNode question) questions.Selected = question;
        // The rows are made again after a change: that is not a click.
        if (e.NewValue is not TopicNode topic || topic.Id == questions.Topic.Topic?.Id) return;
        // Closing a topic by its arrow selects it, because the question is out of sight then: that stays on the card.
        if (questions.Selected is { } open && topic.Questions.Contains(open)
            && ((TreeView)sender).ItemContainerGenerator.ContainerFromItem(topic) is TreeViewItem { IsExpanded: false }) return;
        _justSelected = topic;
        questions.SelectTopic(topic.Id);
    }

    /// <summary>The first click on the name of a topic shows it and its questions, the next ones close and open it as the arrow does.</summary>
    private void OnTopicClick(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not TopicNode topic) return;
        var questions = (QuestionsViewModel)DataContext;
        var isShown = topic.Id == questions.Topic.Topic?.Id;
        if (!isShown) questions.SelectTopic(topic.Id); // it was selected already, by its arrow
        topic.IsExpanded = !isShown || topic == _justSelected || !topic.IsExpanded;
        _justSelected = null;
    }
}
