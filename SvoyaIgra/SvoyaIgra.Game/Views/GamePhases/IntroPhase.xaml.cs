using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SvoyaIgra.Game.Views.GamePhases
{
    public partial class IntroPhase : UserControl
    {
        public IntroPhase() => InitializeComponent();

        /// <summary>The videos of the game and of the final start with a sponsor: a drawn intro has none, so neither has its sound.</summary>
        private void IntroVideo_MediaOpened(object sender, RoutedEventArgs e)
        {
            if (!Drawn.IsVisible) return;
            var sponsor = Path.GetFileNameWithoutExtension(IntroVideo.Source?.OriginalString) switch { "Intro" => 5.12, "FinalRound" => 4.6, _ => 0 };
            if (sponsor > 0) IntroVideo.Position = TimeSpan.FromSeconds(sponsor);
        }
    }
}
