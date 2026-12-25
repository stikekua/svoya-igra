using Microsoft.Extensions.Options;
using SvoyaIgra.Dal.Offline;
using SvoyaIgra.Game.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.ViewModels.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using SvoyaIgra.Game.Enums;
using System.Runtime.ConstrainedExecution;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.MultimediaProvider.Services;
using System.Threading.Tasks;

namespace SvoyaIgra.Game.ViewModels
{
    public partial class QuestionsSetupViewModel:ViewModelBase
    {
        private readonly IQuestionService _questionService;
        private readonly IMultimediaService _multimediaService;
        private readonly IAwayService _away;
        private readonly OfflineGames _offlineGames;

        /// <summary>An away game (offline mode): the games come from packages, preparing and the bank are not here.</summary>
        public bool IsOffline => _offlineGames != null;

        public ViewModelLocator ViewModelLocator { get; set; }

        #region Properties

        private string _mediaStatus = "";
        /// <summary>Media of the loaded questions: fetched, or what is missing. Shown before the game starts.</summary>
        public string MediaStatus
        {
            get => _mediaStatus;
            set
            {
                if (_mediaStatus != value)
                {
                    _mediaStatus = value;
                    OnPropertyChanged(nameof(MediaStatus));
                }
            }
        }

        private Guid _gameId = Guid.Empty;
        public Guid GameId
        {
            get => _gameId;
            set { 
                _gameId = value; 
                OnPropertyChanged();
            }
        }

        #region All questions

        private ObservableCollection<ObservableCollection<Topic>> _allRoundsQuestions { get; set; } = new ObservableCollection<ObservableCollection<Topic>>();
        public ObservableCollection<ObservableCollection<Topic>> AllRoundsQuestions
        {
            get { return _allRoundsQuestions; }
            set
            {
                if (_allRoundsQuestions != value)
                {
                    _allRoundsQuestions = value;
                    OnPropertyChanged(nameof(AllRoundsQuestions));
                    OnPropertyChanged(nameof(TopicsCount));
                    ViewModelLocator.GameViewModel.AllRoundsQuestions = AllRoundsQuestions;
                }
            }
        }

        public int TopicsCount
        {
            get 
            {
                int count = 0;
                return AllRoundsQuestions.Count > 0 ? AllRoundsQuestions.Aggregate(count, (current, t) => current + t.Count) : 0;
            }
        }


        public RelayCommand GetTestQuestionsCommand { get; set; }
        public RelayCommand CreateGameCommand { get; set; }

        #endregion

        #region Current question

        #region control elements

        private string _currentLanguage;
        public string CurrentLanguage
        {
            get { return _currentLanguage; }
            set
            {
                if (_currentLanguage != value)
                {
                    _currentLanguage = value;
                    OnPropertyChanged(nameof(CurrentLanguage));
                }
            }
        }
        public ObservableCollection<string> Languages
        {
            get
            {
                var languages = new ObservableCollection<string>(Language.SupportedLangs);
                CurrentLanguage = languages.FirstOrDefault();
                return languages;
            }
        }

        #endregion

        #endregion

        #region Final question

        public List<Question> FinalQuestions { get; set; }
        #endregion

        #endregion

        /// <summary>
        /// The bank services, <paramref name="away"/> and <paramref name="offlineGames"/> are optional: an away PC (offline
        /// mode) has no database and registers only <paramref name="offlineGames"/>; at home it is the other way round.
        /// </summary>
        public QuestionsSetupViewModel(IMultimediaService multimediaService, ISessionSetupService sessionSetup,
            GameResultsRecorder results, IOptions<MultimediaStoreOptions> mediaOptions,
            IQuestionService questionService = null, IAuthorService authorService = null, IAwayService away = null, OfflineGames offlineGames = null, AwayExporter exporter = null)
        {
            _away = away;
            _offlineGames = offlineGames;
            ViewModelLocator = new ViewModelLocator();

            _questionService = questionService;
            _multimediaService = multimediaService;

            GetTestQuestionsCommand = new RelayCommand(async p => await SafeAsync(() =>
            {
                RefuseWhileGameRuns();
                GetTestQuestionsMethod(p);
                return Task.CompletedTask;
            }));
            CreateGameCommand = new RelayCommand(CreateGame_Execute, CreateGame_CanExecute);
            InitSessionSteps(sessionSetup, authorService);
            InitAway(exporter, results, mediaOptions.Value.RootPath);
        }

        #region Methods

        #region All questions

        private void GetTestQuestionsMethod(object obj)
        {
            try
            {
                var rounds = new ObservableCollection<ObservableCollection<Topic>>();

                for (int z = 0; z < 3; z++)//rounds
                {
                    var topics = new ObservableCollection<Topic>();
                    for (int i = 0; i < 6; i++) //topics
                    {
                        var listOfQuestions = new List<Question>();
                        string topic = "Topic " + i.ToString();
                        for (int k = 0; k < 5; k++) //questions
                        {

                            string questionText = topic + " question " + k.ToString();
                            string answer = "answer for " + questionText;
                            string mediaLink = "00000000-0000-0000-0000-000000000000";
                            if ((QuestionTypeEnum)k + 1 == QuestionTypeEnum.Musical)
                            {
                                mediaLink = "00000000-0000-0000-0000-000000000001"; //default music
                            }
                            else if ((QuestionTypeEnum)k + 1 == QuestionTypeEnum.Video)
                            {
                                mediaLink = "00000000-0000-0000-0000-000000000002"; //default video
                            }
                            listOfQuestions.Add(new Question(topic, questionText, answer, (k * 100 + 100) * (z + 1), (QuestionTypeEnum)k + 1, mediaLink));
                        }
                        if (i == 5) // the last topic starts with a question with options
                            listOfQuestions[0] = new Question(topic, $"{topic} question 0\nA) option one\nB) option two\nC) option three\nD) option four", "option two", 100 * (z + 1), QuestionTypeEnum.Choice);
                        topics.Add(new Topic(listOfQuestions, "Round " + (z + 1).ToString() + " Topic " + i.ToString()));
                    }
                    rounds.Add(topics);
                }

                AllRoundsQuestions = rounds;
                // Made-up questions are no session: nothing of this game goes to the last loaded one.
                SelectedSession = null;
                ViewModelLocator.GameViewModel.SessionId = Guid.Empty;
                ViewModelLocator.GameViewModel.BeginResults(Guid.NewGuid());
                // Made-up final topics, one more than the players, as for a session.
                FinalQuestions = Enumerable.Range(0, ViewModelLocator.GameViewModel.Players.Count + 1)
                    .Select(i => new Question($"Final topic {i + 1}", $"Final topic {i + 1} question", $"answer for Final topic {i + 1}", 0) { TopicOrder = i })
                    .ToList();
                ViewModelLocator.GameViewModel.ResetFinal();
                ViewModelLocator.GameViewModel.SetFinalTopics(FinalQuestions);
                // Shown here and in the cockpit's step 1, instead of the last loaded game.
                GameId = Guid.Empty;
                MediaStatus = "Test questions loaded. Next: Start game in the cockpit.";
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in GetTestQuestionsMethod, message: {e.Message}");
            }            
        }

        private bool CreateGame_CanExecute(object obj)
        {
            return !IsOffline;
            //TODO prevent multiple game creation
        }

        private async void CreateGame_Execute(object obj)
        {
            try
            {
                // The quick path: a new session with a random board, shown at the Check step.
                var id = await _setup.CreateSessionAsync(CurrentLanguage, null);
                await _setup.FillRandomAsync(id, onlyEmpty: false);
                await OpenSessionAsync(id);
                SetupStep = CheckStep;
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in CreateGame_Execute, message: {e.Message}");
            }
        }

        /// <summary>
        /// Fetches the media of every loaded question into the local cache, so the game does not wait for
        /// the storage mid-question, and shows which media are missing.
        /// </summary>
        private async Task PrefetchMediaAsync()
        {
            var links = AllRoundsQuestions.SelectMany(r => r).SelectMany(t => t.Questions)
                .Concat(FinalQuestions ?? new List<Question>())
                .Select(q => q.MediaLink)
                .ToList();
            MediaStatus = "Media: fetching...";
            try
            {
                var report = await _multimediaService.PrefetchAsync(links);
                // Files the game cannot show (an unknown format): better known now than in the middle of the game.
                var unknown = links.Where(id => Guid.TryParse(id, out var guid) && guid != Guid.Empty).Distinct(StringComparer.OrdinalIgnoreCase)
                    .SelectMany(id => new[] { MultimediaForEnum.Question, MultimediaForEnum.Answer }
                        .SelectMany(part => _multimediaService.ChooseMultimedia(id, part).Skipped.Select(name => $"unknown kind of file: {id}/{part}/{name}")));
                var missing = report.Empty.Select(id => $"no files: {id}").Concat(report.Failed).Concat(unknown).ToList();
                MediaStatus = missing.Count == 0
                    ? $"Media: {report.Files} files ready ({report.Downloaded} downloaded)"
                    : $"Media: {report.Files} files ready, {missing.Count} missing:{Environment.NewLine}" + string.Join(Environment.NewLine, missing);
            }
            catch (Exception e)
            {
                MediaStatus = $"Media: prefetch failed: {e.Message}";
            }
        }

        #endregion


        #endregion
        
    }
}
