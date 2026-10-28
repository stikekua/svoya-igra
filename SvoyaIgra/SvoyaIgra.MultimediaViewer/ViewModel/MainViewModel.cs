using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SvoyaIgra.MultimediaViewer.ViewModel;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private object _currentView;

    public ViewModelLocator ViewModelLocator { get; set; }
    

    public MainViewModel()
    {
        ViewModelLocator = new ViewModelLocator();
        CurrentView = ViewModelLocator.ViewerViewModel;
    }

    [RelayCommand]
    private void ViewerView(object obj)
    {
        CurrentView = ViewModelLocator.ViewerViewModel;
    }

    [RelayCommand]
    private void EditorView(object obj)
    {
        CurrentView = ViewModelLocator.EditorViewModel;
    }
}