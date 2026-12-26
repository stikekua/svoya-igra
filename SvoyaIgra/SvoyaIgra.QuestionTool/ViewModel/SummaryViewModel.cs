namespace SvoyaIgra.QuestionTool.ViewModel;

public partial class SummaryViewModel(ErrorStripViewModel errors) : ScreenViewModel(errors)
{
    public override Task OpenAsync() => Task.CompletedTask;
}
