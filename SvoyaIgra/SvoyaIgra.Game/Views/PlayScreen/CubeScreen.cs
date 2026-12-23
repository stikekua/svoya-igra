using System.Windows;
using System.Windows.Controls;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary>The board panel with a column of tiles (the content) at the left and a cube with a pictogram beside it (Pictograms.xaml).</summary>
public class CubeScreen : ContentControl
{
    public static readonly DependencyProperty CubeStyleProperty = DependencyProperty.Register(nameof(CubeStyle), typeof(Style), typeof(CubeScreen));
    public static readonly DependencyProperty PictogramProperty = DependencyProperty.Register(nameof(Pictogram), typeof(ControlTemplate), typeof(CubeScreen));

    public Style CubeStyle { get => (Style)GetValue(CubeStyleProperty); set => SetValue(CubeStyleProperty, value); }
    public ControlTemplate Pictogram { get => (ControlTemplate)GetValue(PictogramProperty); set => SetValue(PictogramProperty, value); }
}
