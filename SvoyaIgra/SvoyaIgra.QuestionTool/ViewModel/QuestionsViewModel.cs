namespace SvoyaIgra.QuestionTool.ViewModel;

public partial class QuestionsViewModel(ErrorStripViewModel errors) : ScreenViewModel(errors)
{
    public override Task OpenAsync() => Task.CompletedTask;
}
