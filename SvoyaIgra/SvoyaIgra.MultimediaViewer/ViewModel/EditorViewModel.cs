using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Threading.Tasks;
using SvoyaIgra.MultimediaProvider.Services;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Windows;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;

namespace SvoyaIgra.MultimediaViewer.ViewModel;

public partial class EditorViewModel : ObservableObject
{
    private readonly IMultimediaService _multimediaService;
    private readonly ITopicService _topicService;
    private readonly IQuestionService _questionService;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(UploadFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyToClipboardCommand))]
    [NotifyCanExecuteChangedFor(nameof(SetMultimediaIdCommand))]
    private string _selected_multimedia;

    [ObservableProperty]
    private IEnumerable<string> _multimedias = new List<string>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadQuestionsCommand))]
    private TopicDto _selectedTopic;
    [ObservableProperty]
    private int _selectedTopicIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedTopicIndex))]
    private IEnumerable<TopicDto> _topics;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SetMultimediaIdCommand))]
    private QuestionDto _selectedQuestion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedQuestion))]
    private IEnumerable<QuestionDto> _questions;

    public EditorViewModel(IMultimediaService multimediaService, ITopicService topicService, IQuestionService questionService)
    {
        _multimediaService = multimediaService;
        _topicService = topicService;
        _questionService = questionService;

        Multimedias = _multimediaService.GetMultimedias();
    }

    [RelayCommand]
    private void CreateMultimedia(object obj)
    {
        var ms = Multimedias.ToList();
        var newMultimedia = _multimediaService.CreateMultimedia();
        ms.Add(newMultimedia);
        Multimedias = ms;        
    }

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private async Task OpenFolder(object obj)
    {
        // With S3 storage the folder is the local cache: bring it up to date first.
        await _multimediaService.PrefetchAsync(new[] { Selected_multimedia });
        var multimediaCfg = _multimediaService.GetMultimediaConfig(Selected_multimedia);
        var path = multimediaCfg.FolderPath;
        Directory.CreateDirectory(Path.Combine(path, "Question"));
        Directory.CreateDirectory(Path.Combine(path, "Answer"));
        if (Directory.Exists(path))
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                Arguments = path,
                FileName = "explorer.exe"
            };

            Process.Start(startInfo);
        }
        else
        {
            //MessageBox.Show(string.Format("{0} Directory does not exist!", folderPath));
        }
    }
    public bool CanOpenFolder(object obj)
    {
        return !string.IsNullOrWhiteSpace(Selected_multimedia);
    }

    /// <summary>With S3 storage: uploads files added or changed in the opened folder. Local storage: nothing to do.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private async Task UploadFolder(object obj)
    {
        try
        {
            var uploaded = await _multimediaService.UploadFolderAsync(Selected_multimedia);
            MessageBox.Show($"Uploaded {uploaded} file(s) of {Selected_multimedia}.", "Upload folder");
        }
        catch (Exception e)
        {
            MessageBox.Show($"Upload failed: {e.Message}", "Upload folder", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private void CopyToClipboard(object obj)
    {
        Clipboard.SetText(Selected_multimedia);
    }

    [RelayCommand]
    private void LoadTopics(object obj)
    {
        Topics = _topicService.GetAllTopics();
        SelectedTopicIndex = 0;
    }

    public bool CanLoadQuestions(object obj)
    {
        return SelectedTopic != null;
    }

    [RelayCommand(CanExecute = nameof(CanLoadQuestions))]
    private async Task LoadQuestions(object obj)
    {
        var qs = await _questionService.GetQuestionsByTopicAsync(SelectedTopic.Id) ?? new List<QuestionDto>();
        Questions = qs.ToList();
        SelectedQuestion = Questions.FirstOrDefault();
    }

    public bool CanSetMultimedia(object obj)
    {
        return !string.IsNullOrWhiteSpace(Selected_multimedia) && SelectedQuestion != null;
    }

    [RelayCommand(CanExecute = nameof(CanSetMultimedia))]
    private async Task SetMultimediaId(object obj)
    {
        if (!string.IsNullOrWhiteSpace(SelectedQuestion.MultimediaId)) //not empty
        {
            if (MessageBox.Show("Question already has MultimediaId do you want to overwrite this assignment?",
                    "Set Question MultimediaId",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.No)
            {
                return;
            }
        }
        SelectedQuestion = await _questionService.SetQuestionMultimediaIdAsync(SelectedQuestion.Id, Selected_multimedia);
    }
    
}