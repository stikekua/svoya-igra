using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>
    /// The Question setup steps over <see cref="ISessionSetupService"/>: 0 Game, 1 People, 2 Board, 3 Final, 4 Check.
    /// The service holds the rules; this only shows them and hands the board to the game.
    /// </summary>
    public partial class QuestionsSetupViewModel
    {
        public const int GameStep = 0, PeopleStep = 1, BoardStep = 2, FinalStep = 3, CheckStep = 4;

        private ISessionSetupService _setup;
        private IAuthorService _authors;

        private int _setupStep;
        public int SetupStep
        {
            get => _setupStep;
            set
            {
                if (_setupStep == value) return;
                _setupStep = value;
                OnPropertyChanged(nameof(SetupStep));
                ClearSelection(); // the Board and Final steps share the panel
            }
        }

        public ObservableCollection<SessionSummaryDto> Sessions { get; } = [];

        private SessionSummaryDto _selectedSession;
        /// <summary>The session being prepared, continued or viewed.</summary>
        public SessionSummaryDto SelectedSession
        {
            get => _selectedSession;
            set
            {
                if (_selectedSession == value) return;
                _selectedSession = value;
                OnPropertyChanged(nameof(SelectedSession));
                OnPropertyChanged(nameof(IsReadOnly));
                OnPropertyChanged(nameof(SessionTitle));
                OnPropertyChanged(nameof(TeamCount));
                OnPropertyChanged(nameof(CanChangeTeamCount));
                RaiseSessionCommands();
                RaiseAwayCommands();
            }
        }

        /// <summary>
        /// A started or played session: only text patches and replaces of unplayed cells. Also away: at home a frozen
        /// session, on the away PC every game (only text patches there).
        /// </summary>
        public bool IsReadOnly => IsOffline ||
            SelectedSession != null && (SelectedSession.Status != SessionStatus.Prepared || SelectedSession.AwayPackageId != null);

        public string SessionTitle => SelectedSession == null ? "No game selected"
            : $"{SelectedSession.Name ?? SelectedSession.CreatedAt.ToLocalTime().ToString("g")} · {SelectedSession.Lang} · {SelectedSession.Status}"
              + (IsAway ? " · away" : "");

        private string _newSessionName = "";
        public string NewSessionName
        {
            get => _newSessionName;
            set { _newSessionName = value; OnPropertyChanged(nameof(NewSessionName)); }
        }

        public ObservableCollection<PersonDto> People { get; } = [];
        public ObservableCollection<AuthorDto> Authors { get; } = [];
        public ObservableCollection<TeamSetup> Teams { get; } = [];

        /// <summary>The choices of the player count (step 2): one team per player.</summary>
        public IReadOnlyList<int> TeamCounts { get; } =
            Enumerable.Range(SessionSetupService.MinTeams, SessionSetupService.MaxTeams - SessionSetupService.MinTeams + 1).ToList();

        /// <summary>Only a session being prepared at home: not after the start, not away.</summary>
        public bool CanChangeTeamCount => SelectedSession != null && !IsReadOnly;

        /// <summary>How many players (teams) the selected session has; choosing another count changes the session.</summary>
        public int TeamCount
        {
            get => SelectedSession?.Teams.Count ?? SessionSetupService.MaxTeams;
            set
            {
                if (SelectedSession == null || value == TeamCount || _loadingSession) return;
                _ = SetTeamCountAsync(value);
            }
        }

        private PersonDto _host;
        public PersonDto Host
        {
            get => _host;
            set
            {
                if (_host == value) return;
                _host = value;
                OnPropertyChanged(nameof(Host));
                if (_loadingSession || SelectedSession == null) return;
                _ = SetHostAsync(value);
            }
        }

        private string _newPersonName = "";
        public string NewPersonName
        {
            get => _newPersonName;
            set { _newPersonName = value; OnPropertyChanged(nameof(NewPersonName)); }
        }

        private AuthorDto _newPersonAuthor;
        public AuthorDto NewPersonAuthor
        {
            get => _newPersonAuthor;
            set { _newPersonAuthor = value; OnPropertyChanged(nameof(NewPersonAuthor)); }
        }

        private string _excludedSummary = "";
        /// <summary>How many topics are kept out because a player wrote questions in them.</summary>
        public string ExcludedSummary
        {
            get => _excludedSummary;
            set { _excludedSummary = value; OnPropertyChanged(nameof(ExcludedSummary)); }
        }

        private string _setupMessage = "";
        /// <summary>Why the last change was refused, or what went wrong.</summary>
        public string SetupMessage
        {
            get => _setupMessage;
            set { _setupMessage = value; OnPropertyChanged(nameof(SetupMessage)); }
        }

        public RelayCommand SelectStepCommand { get; private set; }
        public RelayCommand RefreshSessionsCommand { get; private set; }
        public RelayCommand NewSessionCommand { get; private set; }
        public RelayCommand OpenSessionCommand { get; private set; }
        public RelayCommand ContinueSessionCommand { get; private set; }
        public RelayCommand CreatePersonCommand { get; private set; }
        public RelayCommand LoadIntoGameCommand { get; private set; }
        public RelayCommand RefreshChecksCommand { get; private set; }

        private bool _loadingSession;
        private bool _hasErrors = true;

        private void InitSessionSteps(ISessionSetupService setup, IAuthorService authors)
        {
            _setup = setup;
            _authors = authors;
            SelectStepCommand = new RelayCommand(p => SetupStep = Convert.ToInt32(p));
            RefreshSessionsCommand = new RelayCommand(async _ => await SafeAsync(RefreshSessionsAsync));
            NewSessionCommand = new RelayCommand(async _ => await SafeAsync(() => NewSessionAsync(NewSessionName)));
            OpenSessionCommand = new RelayCommand(async p => await SafeAsync(() => OpenSessionAsync(((SessionSummaryDto)p ?? SelectedSession).Id)),
                p => (p as SessionSummaryDto ?? SelectedSession) != null);
            ContinueSessionCommand = new RelayCommand(async p => await SafeAsync(async () =>
                {
                    RefuseWhileGameRuns();
                    await ContinueSessionAsync(((SessionSummaryDto)p ?? SelectedSession).Id);
                }),
                p => (p as SessionSummaryDto ?? SelectedSession) is { Status: not SessionStatus.Prepared } s && (IsOffline || s.AwayPackageId == null));
            CreatePersonCommand = new RelayCommand(async _ => await SafeAsync(CreatePersonAsync), _ => !string.IsNullOrWhiteSpace(NewPersonName));
            LoadIntoGameCommand = new RelayCommand(async _ => await SafeAsync(async () =>
                {
                    RefuseWhileGameRuns();
                    await LoadIntoGameAsync();
                }),
                _ => SelectedSession != null && !_hasErrors && (IsOffline || SelectedSession.AwayPackageId == null));
            RefreshChecksCommand = new RelayCommand(async _ => await SafeAsync(RefreshChecksAsync), _ => SelectedSession != null);
            InitBoardSteps();
        }

        /// <summary>Load into game, Continue and Test questions replace the whole board: not under a running game.</summary>
        private void RefuseWhileGameRuns()
        {
            if (ViewModelLocator?.GameViewModel is { IsSessionGameRunning: true })
                throw new SetupRuleException("A game is running: another board would replace it. Finish it first (phase Results). Changes of questions and texts reach the running game by themselves.");
        }

        private void RaiseSessionCommands()
        {
            OpenSessionCommand?.RaiseCanExecuteChanged();
            ContinueSessionCommand?.RaiseCanExecuteChanged();
            LoadIntoGameCommand?.RaiseCanExecuteChanged();
            RaiseAwayCommands();
            foreach (var t in Teams) { t.AddMemberCommand.RaiseCanExecuteChanged(); t.RemoveMemberCommand.RaiseCanExecuteChanged(); }
        }

        /// <summary>Runs a setup action; a refused change or an error goes to <see cref="SetupMessage"/>, never a MessageBox.</summary>
        private async Task SafeAsync(Func<Task> action)
        {
            try
            {
                SetupMessage = "";
                await action();
            }
            catch (SetupRuleException e) { SetupMessage = e.Message; }
            catch (SetupLockedException e) { SetupMessage = e.Message; }
            catch (Exception e) { SetupMessage = $"Something went wrong: {e.Message}"; }
        }

        public async Task RefreshSessionsAsync()
        {
            var sessions = await _setup.GetSessionsAsync();
            Sessions.Clear();
            foreach (var s in sessions) Sessions.Add(s);
        }

        public async Task RefreshPeopleAsync()
        {
            var people = await _setup.GetPeopleAsync();
            // Changed in place, never cleared: the boxes of the People step are bound to this list, and an empty one
            // would empty the Host box, which stores "no host".
            for (var i = People.Count - 1; i >= 0; i--)
                if (people.All(p => p.Id != People[i].Id)) People.RemoveAt(i);
            for (var i = 0; i < people.Count; i++)
                if (i >= People.Count || People[i].Id != people[i].Id) People.Insert(i, people[i]);
            if (Authors.Count == 0 && _authors != null)
                foreach (var a in (await _authors.GetAllAuthorsAsync()).OrderBy(a => a.Name)) Authors.Add(a);
        }

        /// <summary>A new prepared session in the chosen language; next step: People.</summary>
        public async Task NewSessionAsync(string name)
        {
            var id = await _setup.CreateSessionAsync(CurrentLanguage, name);
            await OpenSessionAsync(id);
            SetupStep = PeopleStep;
        }

        /// <summary>Shows a session in every step: its people, teams, board and check.</summary>
        public async Task OpenSessionAsync(Guid id)
        {
            var session = await _setup.GetSessionAsync(id) ?? throw new InvalidOperationException($"Session {id} does not exist.");
            _loadingSession = true;
            try
            {
                await RefreshPeopleAsync();
                SelectedSession = session;
                GameId = id;
                Host = session.Host == null ? null : People.FirstOrDefault(p => p.Id == session.Host.Id);
                Teams.Clear();
                foreach (var t in session.Teams) Teams.Add(new TeamSetup(this, t));
            }
            finally { _loadingSession = false; }
            await RefreshSessionsAsync();
            SelectedNode = null;
            await RefreshBoardAsync();
            await RefreshChecksAsync();
            await RefreshNotesAsync();
            _lastNoteSeen = SessionNotes.Count == 0 ? 0 : SessionNotes.Max(n => n.Seq);
            if (session.Status == SessionStatus.Prepared && SetupStep == GameStep) SetupStep = CheckStep;
        }

        /// <summary>The game of a crashed session: open it and load it into the game as it is.</summary>
        public async Task ContinueSessionAsync(Guid id)
        {
            await OpenSessionAsync(id);
            await LoadIntoGameAsync(checkFirst: false);
        }

        // Called from async-void commands: a refusal or a database error goes to SetupMessage, never out of here.
        public Task SetHostAsync(PersonDto person) => SafeAsync(async () =>
        {
            await _setup.SetHostAsync(SelectedSession.Id, person?.Id);
            _host = person;
            OnPropertyChanged(nameof(Host));
            await ReloadSessionAsync();
        });

        public Task AddMemberAsync(TeamSetup team, PersonDto person) => SafeAsync(async () =>
        {
            await _setup.SetTeamMembersAsync(SelectedSession.Id, team.Index, team.Members.Select(m => m.Id).Append(person.Id).ToList());
            await ReloadSessionAsync();
        });

        public Task RemoveMemberAsync(TeamSetup team, PersonDto person) => SafeAsync(async () =>
        {
            await _setup.SetTeamMembersAsync(SelectedSession.Id, team.Index, team.Members.Where(m => m.Id != person.Id).Select(m => m.Id).ToList());
            await ReloadSessionAsync();
        });

        /// <summary>Fewer players drop the last teams with their people and the extra final topics; more add default teams.</summary>
        public async Task SetTeamCountAsync(int count)
        {
            await SafeAsync(async () =>
            {
                await _setup.SetTeamCountAsync(SelectedSession.Id, count);
                var session = await _setup.GetSessionAsync(SelectedSession.Id);
                _loadingSession = true;
                try
                {
                    SelectedSession = session;
                    Teams.Clear();
                    foreach (var t in session.Teams) Teams.Add(new TeamSetup(this, t));
                }
                finally { _loadingSession = false; }
                await RefreshBoardAsync();
                await RefreshChecksAsync();
                await ApplyToRunningGameAsync(); // loaded but not started: the game takes the new players and final topics
            });
            OnPropertyChanged(nameof(TeamCount)); // also puts the box back after a refusal
        }

        public Task RenameTeamAsync(TeamSetup team, string name) => SafeAsync(async () =>
        {
            await _setup.RenameTeamAsync(SelectedSession.Id, team.Index, name);
            team.Name = name;
            await ReloadSessionAsync();
        });

        private async Task CreatePersonAsync()
        {
            var person = await _setup.CreatePersonAsync(NewPersonName, NewPersonAuthor?.Id);
            NewPersonName = "";
            NewPersonAuthor = null;
            await RefreshPeopleAsync();
            SetupMessage = $"{person.Name} added.";
        }

        /// <summary>Teams and members again from the database, then the checks.</summary>
        private async Task ReloadSessionAsync()
        {
            var session = await _setup.GetSessionAsync(SelectedSession.Id);
            _loadingSession = true;
            try
            {
                SelectedSession = session;
                foreach (var t in session.Teams)
                {
                    var team = Teams.First(x => x.Index == t.Index);
                    team.Name = t.Name;
                    team.Members.Clear();
                    foreach (var m in t.Members) team.Members.Add(m);
                }
            }
            finally { _loadingSession = false; }
            await RefreshChecksAsync();
        }

        /// <summary>What the check says (errors keep the game from loading) and how many topics the players exclude.</summary>
        public async Task RefreshChecksAsync()
        {
            if (SelectedSession == null) return;
            var id = SelectedSession.Id;
            var problems = await _setup.CheckAsync(id);
            _hasErrors = problems.Any(p => p.IsError);
            var board = await _setup.GetBoardAsync(id);
            var onBoard = board.Where(c => c.AuthorPlays).Select(c => (c.Key.Round, c.Key.TopicOrder)).Distinct().Count();
            var hidden = IsOffline || SelectedSession.AwayPackageId != null ? 0
                : (await _setup.GetTopicOptionsAsync(id, 1, 0)).HiddenCount + (await _setup.GetTopicOptionsAsync(id, 4, 0)).HiddenCount;
            ExcludedSummary = $"{hidden + onBoard} topics excluded: a player wrote questions in them" + (onBoard > 0 ? $" ({onBoard} on the board — replace them)" : "");
            OnSetupChecked(problems);
            RaiseSessionCommands();
        }

        /// <summary>The check's problems for the Check step.</summary>
        partial void OnSetupChecked(IReadOnlyList<SetupProblemDto> problems);

        /// <summary>
        /// The stored board into the game: three rounds of six topics, prices level x 100 x round, Cats and Auctions where
        /// they were put, text patches, team names; cells played before (database or results file) come back grey.
        /// </summary>
        public async Task LoadIntoGameAsync() => await LoadIntoGameAsync(checkFirst: true);

        private async Task LoadIntoGameAsync(bool checkFirst)
        {
            var id = SelectedSession?.Id ?? throw new InvalidOperationException("Choose a game first.");
            if (checkFirst)
            {
                var errors = (await _setup.CheckAsync(id)).Where(p => p.IsError).ToList();
                if (errors.Count > 0) throw new SetupRuleException($"The board has {errors.Count} error(s): see Check.");
            }
            // Again from the database: the cockpit's Update names may have renamed the teams since the session was opened.
            SelectedSession = await _setup.GetSessionAsync(id) ?? throw new InvalidOperationException($"Session {id} does not exist.");
            var board = await _setup.GetBoardAsync(id);
            var game = ViewModelLocator.GameViewModel;

            var rounds = new ObservableCollection<ObservableCollection<Topic>>();
            for (var round = 1; round <= SessionSetupService.RoundsCount; round++)
            {
                var topics = new ObservableCollection<Topic>();
                foreach (var row in board.Where(c => c.Key.Round == round).GroupBy(c => c.Key.TopicOrder).OrderBy(g => g.Key))
                    topics.Add(new Topic(row.OrderBy(c => c.Key.Level).Select(QuestionOf).ToList(), row.First().TopicName));
                rounds.Add(topics);
            }

            game.SetPlayerCount(SelectedSession.Teams.Count);
            foreach (var team in SelectedSession.Teams.Where(t => t.Index < game.Players.Count))
                game.Players[team.Index].Name = team.Name;
            game.SessionId = id;
            game.BeginResults(id);
            var fromFile = game.ResultsPlayedCells();
            foreach (var q in rounds.SelectMany(r => r).SelectMany(t => t.Questions))
                if (board.Single(c => c.Key == new CellKey(q.Round, q.TopicOrder, q.Level)).PlayedAt != null ||
                    fromFile.Contains((q.Round, q.TopicOrder, q.Level)))
                    q.NotYetAsked = false;

            AllRoundsQuestions = rounds;
            FinalQuestions = FinalQuestionsOf(board, fromFile);
            game.ResetFinal();
            game.SetFinalTopics(FinalQuestions);
            RefreshQuestionMethod(null);
            await PrefetchMediaAsync();
        }

        /// <summary>The final's questions in topic order; one played (opened before a crash) is marked as asked.</summary>
        private static List<Question> FinalQuestionsOf(IReadOnlyList<BoardCellDto> board, IReadOnlySet<(int Round, int TopicOrder, int Level)> fromFile)
        {
            var final = board.Where(c => c.Key.IsFinal).OrderBy(c => c.Key.TopicOrder).ToList();
            var questions = final.Select(QuestionOf).ToList();
            for (var i = 0; i < final.Count; i++)
                if (final[i].PlayedAt != null || fromFile.Contains((final[i].Key.Round, final[i].Key.TopicOrder, final[i].Key.Level)))
                    questions[i].NotYetAsked = false;
            return questions;
        }

        private static Question QuestionOf(BoardCellDto c)
        {
            var q = c.Question;
            var special = (SpecialityTypesEnum)(int)c.Special;
            return new Question(special == SpecialityTypesEnum.Cat ? c.SourceTopicName ?? c.TopicName : c.TopicName,
                c.TextOverride ?? q?.Text ?? "", c.AnswerOverride ?? q?.Answer ?? "",
                c.Key.IsFinal ? 0 : SessionSetupService.Nominal(c.Key.Round, c.Key.Level),
                q == null ? QuestionTypeEnum.Text : (QuestionTypeEnum)q.Type, q?.MultimediaId ?? Guid.Empty.ToString())
            {
                SpecialityType = special,
                SpecialityCatPrice = c.CatPrice ?? 0,
                QuestionId = q?.Id,
                Round = c.Key.Round,
                TopicOrder = c.Key.TopicOrder,
                Level = c.Key.Level,
            };
        }
    }
}
