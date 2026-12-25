using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.MultimediaViewer.ViewModel;

public partial class ViewerViewModel : ObservableObject
{
    private readonly IMultimediaService _multimediaService;

    [ObservableProperty] 
    private ImageSource _image;

    [ObservableProperty]
    private string _id;

    [ObservableProperty]
    private MultimediaForEnum _multimedia_for;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadPictureCommand))]
    private string _selected;

    [ObservableProperty]
    private IEnumerable<string> _qfiles;

    [ObservableProperty]
    private IEnumerable<string> _afiles;

    [ObservableProperty]
    private string _file_path;

    [ObservableProperty]
    private MediaElement _mediaElementObject;

    [ObservableProperty]
    private Visibility _imageVisibility;

    [ObservableProperty]
    private Visibility _mediaVisibility;

    [ObservableProperty]
    private MediaType _mediaType;

    public ViewerViewModel(IMultimediaService multimediaService)
    {
        _multimediaService = multimediaService;
        _mediaElementObject = new MediaElement();

        Id = "29FDBD16-9DA1-4495-B67A-87BCF0942881";
        Multimedia_for = MultimediaForEnum.Question;
        
        MediaElementObject.LoadedBehavior = MediaState.Manual;
        MediaElementObject.UnloadedBehavior = MediaState.Manual;
        MediaElementObject.Stretch = Stretch.Uniform;

        MediaVisibility = Visibility.Hidden;
        ImageVisibility = Visibility.Collapsed;
    }

    [RelayCommand]
    private void SetMultimediaFor(object obj)
    {
        Multimedia_for = Enum.Parse<MultimediaForEnum>((string)obj);
    }

    [RelayCommand]
    private void LoadMultimedia(object obj)
    {
        var multimediaCfg = _multimediaService.GetMultimediaConfig(Id);

        Qfiles = multimediaCfg.QuestionFiles;
        Afiles = multimediaCfg.AnswerFiles;
    }

    [RelayCommand(CanExecute = nameof(CanLoadPicture))]
    private void LoadPicture(object obj)
    {
        StopMedia(null);

        if (Qfiles.Contains(Selected))
        {
            Multimedia_for = MultimediaForEnum.Question;
        }
        else if (Afiles.Contains(Selected))
        {
            Multimedia_for = MultimediaForEnum.Answer;
        }

        var multimediaStream = _multimediaService.GetMultimedia(Id, Multimedia_for, Selected);

        var multimedia = _multimediaService.GetMultimediaPath(Id, Multimedia_for, Selected);
        File_path = multimedia.path ?? "";
        MediaType = multimediaStream.mediaType;

        if (multimediaStream.mediaType == MediaType.Image)
        {
            var ms = ConvertToMemoryStream(multimediaStream.stream);
            SetImageSource(ms);

            MediaVisibility = Visibility.Hidden;
            ImageVisibility = Visibility.Visible;
        }
        else if (multimediaStream.mediaType == MediaType.Audio)
        {
            //var ms = ConvertToMemoryStream(multimediaStream.stream);
            MediaElementObject.Source = new Uri(File_path);
            
            MediaVisibility = Visibility.Visible;
            ImageVisibility = Visibility.Collapsed;
        }
        else if (multimediaStream.mediaType == MediaType.Video)
        {
            //var ms = ConvertToMemoryStream(multimediaStream.stream);
            MediaElementObject.Source = new Uri(File_path);
            
            MediaVisibility = Visibility.Visible;
            ImageVisibility = Visibility.Collapsed;
        }

    }

    [RelayCommand]
    private void PlayMedia(object obj)
    {
        MediaElementObject.Play();
    }

    [RelayCommand]
    private void PauseMedia(object obj)
    {
        MediaElementObject.Pause();
    }
    
    [RelayCommand]
    private void StopMedia(object obj)
    {
        MediaElementObject.Stop();
    }

    public bool CanLoadPicture(object obj)
    {
        return !string.IsNullOrWhiteSpace(Selected);
    }
    
    private void SetImageSource(MemoryStream ms)
    {
        var imgsrc = new BitmapImage();
        imgsrc.BeginInit();
        imgsrc.StreamSource = ms;
        imgsrc.EndInit();
        Image = imgsrc;
    }

    private MemoryStream ConvertToMemoryStream(Stream stream)
    {
        MemoryStream ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Seek(0, SeekOrigin.Begin);
        stream.Close();

        return ms;
    }

}