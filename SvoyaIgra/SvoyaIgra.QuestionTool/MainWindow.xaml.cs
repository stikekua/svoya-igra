using System.Windows;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow(MainViewModel main)
    {
        InitializeComponent();
        DataContext = main;
    }

    private void btnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void btnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void btnMaximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal;
}
