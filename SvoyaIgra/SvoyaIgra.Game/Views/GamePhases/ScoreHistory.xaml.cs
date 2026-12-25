using SvoyaIgra.Shared.Rules;
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SvoyaIgra.Game.ViewModels;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Game.Views.GamePhases
{
    /// <summary>
    /// Draws the score history: a line per player in the player's colour, one step per closed question,
    /// dashed lines where a round ends; under it a statistics table with a column per player, whose
    /// header (colour, name, final score) is the legend of the chart. Redrawn when History is opened.
    /// </summary>
    public partial class ScoreHistory : UserControl
    {
        private const double Left = 110, Right = 30, Top = 56, Bottom = 20;
        private const double LabelWidth = 330;

        /// <summary>The theme's text colour; every change of the theme sets it anew and redraws the chart, which is drawn in code.</summary>
        private static readonly DependencyProperty ThemeTextProperty = DependencyProperty.Register(
            "ThemeText", typeof(Brush), typeof(ScoreHistory), new PropertyMetadata(Brushes.White, (d, _) => ((ScoreHistory)d).Redraw()));

        private HistoryViewModel? _viewModel;

        public ScoreHistory()
        {
            InitializeComponent();
            SetResourceReference(ThemeTextProperty, "PlayText");
            DataContextChanged += (_, _) =>
            {
                if (_viewModel != null) _viewModel.PropertyChanged -= OnViewModelChanged;
                _viewModel = (DataContext as GameViewModel)?.History;
                if (_viewModel != null) _viewModel.PropertyChanged += OnViewModelChanged;
                Redraw();
            };
        }

        private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(HistoryViewModel.Stats) or nameof(HistoryViewModel.IsShown)) Redraw();
        }

        private void Redraw()
        {
            Chart.Children.Clear();
            Table.Children.Clear();
            Table.RowDefinitions.Clear();
            Table.ColumnDefinitions.Clear();
            if (_viewModel is not { IsShown: true, Results: { } results, Stats: { } stats }) return;

            var text = (Brush)GetValue(ThemeTextProperty);
            var players = results.Players.Where(p => p.Index >= 0 && p.Index < stats.Players.Count).ToList();
            DrawChart(stats, players, text);
            DrawTable(stats, players, text);
        }

        private void DrawChart(GameStatistics stats, System.Collections.Generic.List<ResultsPlayer> players, Brush text)
        {
            var points = stats.Timeline;
            var all = points.SelectMany(p => p.Scores).ToList();
            var max = Math.Max(0, all.DefaultIfEmpty(0).Max());
            var min = Math.Min(0, all.DefaultIfEmpty(0).Min());
            if (max == min) max = min + 100;

            double X(int i) => Left + (points.Count < 2 ? 0 : i * (Chart.Width - Left - Right) / (points.Count - 1));
            double Y(int score) => Top + (max - score) * (Chart.Height - Top - Bottom) / (max - min);

            // Axis: zero, top and bottom values.
            AddLine(Left, Y(0), Chart.Width - Right, Y(0), (Brush)(TryFindResource("PlayAxis") ?? Brushes.White), dashed: false); // not the text colour: a player is yellow
            foreach (var value in new[] { max, min, 0 }.Distinct())
                AddLabel(value.ToString(), 0, Y(value) - 20, text, 30, Left - 15, TextAlignment.Right);

            // Round boundaries, and the round name over each stretch.
            var start = 0;
            for (var i = 1; i <= points.Count; i++)
            {
                if (i < points.Count && points[i].Round == points[i - 1].Round) continue;
                var from = start == 0 ? X(0) : (X(start - 1) + X(start)) / 2;
                var to = i == points.Count ? X(points.Count - 1) : (X(i - 1) + X(i)) / 2;
                AddLabel(RoundName(points[start].Round), from, 0, text, 32, Math.Max(to - from, 1), TextAlignment.Center);
                if (i < points.Count) AddLine(to, Top - 10, to, Chart.Height - Bottom, text, dashed: true);
                start = i;
            }

            var edge = (Brush)(TryFindResource("PlayPlayerEdge") ?? Brushes.Black);
            foreach (var player in players)
            {
                var path = new PointCollection(points.Select((p, i) => new Point(X(i), Y(p.Scores[player.Index]))));
                // An edge under each line keeps a blue player readable on a blue background.
                Chart.Children.Add(new Polyline { Points = path, Stroke = edge, StrokeThickness = 11, StrokeLineJoin = PenLineJoin.Round, Opacity = 0.45 });
                Chart.Children.Add(new Polyline { Points = path, Stroke = ColorOf(player.Color), StrokeThickness = 7, StrokeLineJoin = PenLineJoin.Round });
            }
        }

        private void DrawTable(GameStatistics stats, System.Collections.Generic.List<ResultsPlayer> players, Brush text)
        {
            Table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
            foreach (var _ in players) Table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var rows = new (string Label, Func<PlayerStat, string> Value)[]
            {
                ("Accuracy", p => p.Accuracy.Percent is { } percent ? $"{p.Accuracy.Right}/{p.Accuracy.Right + p.Accuracy.Wrong} · {percent}%" : "–"),
                ("Best round", p => p.BestRound is { } r ? $"{RoundName(r.Round)} · {r.Points:+#;−#;0}" : "–"),
                ("Biggest gain", p => p.BiggestGain is { } g ? $"+{g.Delta}" : "–"),
                ("Biggest loss", p => p.BiggestLoss is { } l ? $"−{-l.Delta}" : "–"),
                ("Questions led", p => p.LedSteps.ToString()),
            };

            // Header: the legend of the chart.
            Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var c = 0; c < players.Count; c++)
            {
                var player = players[c];
                var header = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
                header.Children.Add(new Rectangle { Width = 44, Height = 14, Fill = ColorOf(player.Color), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
                header.Children.Add(Cell($"{player.Name} {stats.Players[player.Index].FinalScore}", text, bold: true));
                Place(new Viewbox { Child = header, StretchDirection = StretchDirection.DownOnly }, 0, c + 1); // a long name shrinks
            }

            for (var r = 0; r < rows.Length; r++)
            {
                Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var band = new Border { Background = new SolidColorBrush(Color.FromArgb((byte)(r % 2 == 0 ? 0x30 : 0x18), 0, 0, 0)) };
                Place(band, r + 1, 0, span: players.Count + 1);
                var label = Cell(rows[r].Label, text, bold: false);
                label.HorizontalAlignment = HorizontalAlignment.Left;
                label.Margin = new Thickness(16, 6, 0, 6);
                Place(label, r + 1, 0);
                for (var c = 0; c < players.Count; c++)
                    Place(Cell(rows[r].Value(stats.Players[players[c].Index]), text, bold: false), r + 1, c + 1);
            }
        }

        private static TextBlock Cell(string content, Brush brush, bool bold) => new()
        {
            Text = content,
            Foreground = brush,
            FontSize = 34,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 6),
        };

        private void Place(UIElement element, int row, int column, int span = 1)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            Grid.SetColumnSpan(element, span);
            Table.Children.Add(element);
        }

        private static string RoundName(int round) => round switch
        {
            BoardRules.FinalRound => "Final",
            0 => "",
            _ => $"Round {round}",
        };

        private static Brush ColorOf(string color)
        {
            try { return (Brush)new BrushConverter().ConvertFromString(color)!; }
            catch (FormatException) { return Brushes.White; }
        }

        private void AddLine(double x1, double y1, double x2, double y2, Brush brush, bool dashed) =>
            Chart.Children.Add(new Line
            {
                X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                Stroke = brush, StrokeThickness = 2, Opacity = dashed ? 0.8 : 0.5,
                StrokeDashArray = dashed ? new DoubleCollection { 6, 4 } : null,
            });

        private void AddLabel(string content, double x, double y, Brush brush, double size, double width, TextAlignment alignment)
        {
            var label = new TextBlock { Text = content, Foreground = brush, FontSize = size, Width = width, TextAlignment = alignment };
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, y);
            Chart.Children.Add(label);
        }
    }
}
