using System;
using System.ComponentModel;
using System.Windows.Controls;
using SvoyaIgra.Game.ViewModels;
using SvoyaIgra.Game.Views.PlayScreen;

namespace SvoyaIgra.Game.Views.Cockpit
{
    public partial class LookPanel : UserControl
    {
        private ThemeViewModel? _shown;

        public LookPanel()
        {
            InitializeComponent();
            Loaded += (_, _) => Follow(DataContext as ThemeViewModel);
            Unloaded += (_, _) => Follow(null);
        }

        /// <summary>The preview has the theme's resources of its own; the cockpit around it has none.</summary>
        private void Follow(ThemeViewModel? viewModel)
        {
            if (_shown != null) _shown.PropertyChanged -= OnChanged;
            _shown = viewModel;
            if (_shown == null) return;
            _shown.PropertyChanged += OnChanged;
            ThemeResources.Apply(Preview, _shown.Current);
        }

        private void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ThemeViewModel.Current)) ThemeResources.Apply(Preview, _shown!.Current);
        }
    }
}
