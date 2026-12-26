using System.Windows;
using SvoyaIgra.Game.Views.PlayScreen;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool;

/// <summary>A question on the play screen of the game, in any of its themes.</summary>
public partial class PreviewWindow : Window
{
    private static bool _hasFallback;

    public PreviewWindow(PreviewViewModel preview)
    {
        if (!_hasFallback) ThemeResources.AddFallback(Application.Current);
        _hasFallback = true;
        InitializeComponent();
        ThemeResources.Apply(Stage, preview.Theme);
        preview.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PreviewViewModel.Theme)) ThemeResources.Apply(Stage, preview.Theme);
        };
        DataContext = preview;
    }
}
