using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.View;

/// <summary>A picture, or a sound or video with its buttons. A damaged file is a line in its place, not an error of the program.</summary>
public partial class MediaPreview : UserControl
{
    public static readonly DependencyProperty FileProperty = DependencyProperty.Register(nameof(File), typeof(ShownFile), typeof(MediaPreview),
        new PropertyMetadata(null, (d, _) => ((MediaPreview)d).ShowFile()));

    public ShownFile? File
    {
        get => (ShownFile?)GetValue(FileProperty);
        set => SetValue(FileProperty, value);
    }

    private MediaElement? _player;

    /// <summary>A sound or a video was started and its file is open.</summary>
    public bool IsOpen => _player != null;

    public MediaPreview()
    {
        InitializeComponent();
        // Something that is only covered is not unloaded, but must be silent too.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false) ClosePlayer();
        };
    }

    private void ShowFile()
    {
        ClosePlayer();
        Picture.Source = null;
        Problem.Text = "";
        Note.Visibility = Buttons.Visibility = Visibility.Collapsed;
        if (File is not { } file) return;
        switch (file.Kind)
        {
            case MediaType.Image:
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache; // the file may have been edited under its name
                    bitmap.CacheOption = BitmapCacheOption.OnLoad; // the file is free at once
                    bitmap.UriSource = new Uri(file.Path);
                    bitmap.EndInit();
                    Picture.Source = bitmap;
                }
                catch (Exception e)
                {
                    ShowProblem(e);
                }
                break;
            case MediaType.Audio or MediaType.Video:
                Note.Visibility = file.Kind == MediaType.Audio ? Visibility.Visible : Visibility.Collapsed;
                Buttons.Visibility = Visibility.Visible;
                break;
            default:
                Problem.Text = "Игра не знает файлов этого вида";
                break;
        }
    }

    private void ShowProblem(Exception e) => Problem.Text = $"Файл не читается: {e.Message}";

    /// <summary>The player is made by the first Play: until then the file is not open.</summary>
    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (_player == null)
        {
            _player = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Source = new Uri(File!.Path) };
            _player.MediaFailed += (_, args) => ShowProblem(args.ErrorException);
            _player.MediaEnded += (_, _) => _player?.Stop();
            PlayerHost.Content = _player;
        }
        _player.Play();
    }

    private void OnPause(object sender, RoutedEventArgs e) => _player?.Pause();

    private void OnStop(object sender, RoutedEventArgs e) => _player?.Stop();

    private void OnUnloaded(object sender, RoutedEventArgs e) => ClosePlayer();

    private void ClosePlayer()
    {
        _player?.Close();
        _player = null;
        PlayerHost.Content = null;
    }
}
