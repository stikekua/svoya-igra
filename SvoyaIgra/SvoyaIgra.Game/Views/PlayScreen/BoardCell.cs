using System.Windows.Controls;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary>
/// One cell of the round's board on the play screen: lines or a tile by the theme (its style is in Styles.xaml). The
/// size is set by the board and is the same in every theme; the gap and the border are taken from inside.
/// </summary>
public class BoardCell : ContentControl;
