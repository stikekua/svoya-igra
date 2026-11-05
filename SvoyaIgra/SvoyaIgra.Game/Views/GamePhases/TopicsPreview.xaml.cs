using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SvoyaIgra.Game.ViewModels;

namespace SvoyaIgra.Game.Views.GamePhases
{
    /// <summary>
    /// All topics of the game, shuffled so the rounds don't give anything away, rolling up the screen
    /// like film credits, once. Shuffled and rolled again each time the phase is shown.
    /// </summary>
    public partial class TopicsPreview : UserControl
    {
        /// <summary>Roll speed in stage pixels (the stage is 1080 high).</summary>
        private const double PixelsPerSecond = 120;

        public TopicsPreview()
        {
            InitializeComponent();
            // The control lives in the play screen from the start and is only collapsed, so Loaded fires
            // once, before any questions exist. Becoming visible is what starts the roll.
            IsVisibleChanged += (_, e) =>
            {
                if ((bool)e.NewValue) Dispatcher.InvokeAsync(StartRoll, DispatcherPriority.Loaded);
                else Roll.BeginAnimation(TranslateTransform.YProperty, null);
            };
        }

        private void StartRoll()
        {
            var topics = (DataContext as GameViewModel)?.AllRoundsQuestions
                .SelectMany(round => round)
                .Select(topic => topic.Name)
                .ToArray() ?? [];
            Random.Shared.Shuffle(topics);
            TopicsList.ItemsSource = topics;
            TopicsList.UpdateLayout();

            // From just below the bottom edge until the last topic has left at the top; the screen stays empty after.
            var from = Stage.Height;
            var to = -TopicsList.ActualHeight;
            Roll.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, to, TimeSpan.FromSeconds((from - to) / PixelsPerSecond)));
        }
    }
}
