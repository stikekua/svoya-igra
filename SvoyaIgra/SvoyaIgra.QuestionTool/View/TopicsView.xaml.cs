using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class TopicsView : UserControl
{
    public TopicsView() => InitializeComponent();

    /// <summary>On a row; the header and the empty part of the table open nothing.</summary>
    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is TopicRow row) ((TopicsViewModel)DataContext).OpenQuestionsCommand.Execute(row);
    }
}
