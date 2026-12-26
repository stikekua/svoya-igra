using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Shared.Entities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Game.ViewModels.Helpers;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>The Board and Final steps: the tree of the stored board and the panel of the selected topic or cell.</summary>
    public partial class QuestionsSetupViewModel
    {
        /// <summary>Rounds 1-3 (Board step).</summary>
        public ObservableCollection<SetupRoundNode> Tree { get; } = [];

        /// <summary>The final as one node (Final step).</summary>
        public ObservableCollection<SetupRoundNode> FinalTree { get; } = [];

        private object _selectedNode;
        /// <summary>A <see cref="SetupTopicNode"/> or a <see cref="SetupCellNode"/>.</summary>
        public object SelectedNode
        {
            get => _selectedNode;
            private set
            {
                _selectedNode = value;
                OnPropertyChanged(nameof(SelectedNode));
                OnPropertyChanged(nameof(SelectedCell));
                OnPropertyChanged(nameof(SelectedTopic));
                OnPropertyChanged(nameof(SelectedTitle));
                OnPropertyChanged(nameof(CatPrices));
            }
        }

        public SetupCellNode SelectedCell => SelectedNode as SetupCellNode;
        public SetupTopicNode SelectedTopic => SelectedNode as SetupTopicNode;

        public string SelectedTitle => SelectedNode switch
        {
            SetupCellNode c when c.Cell.Key.IsFinal => $"Final · {c.Cell.TopicName}",
            SetupCellNode c => $"Round {c.Cell.Key.Round} · {c.Cell.TopicName} · {c.Price}",
            SetupTopicNode t => t.Round == BoardRules.FinalRound ? $"Final · {t.Name}" : $"Round {t.Round} · {t.Name}",
            _ => "Select a topic or a question in the tree",
        };

        private OptionsDto<QuestionOptionDto> _questionOptions;
        public OptionsDto<QuestionOptionDto> QuestionOptions
        {
            get => _questionOptions;
            private set { _questionOptions = value; OnPropertyChanged(nameof(QuestionOptions)); }
        }

        private OptionsDto<TopicOptionDto> _topicOptions;
        public OptionsDto<TopicOptionDto> TopicOptions
        {
            get => _topicOptions;
            private set
            {
                _topicOptions = value;
                TopicRows = value?.Options.Select(o => new TopicOptionRow(o,
                    SelectedTopic is { Round: BoardRules.FinalRound } ? null : new TopicRoundsChoice(o.TopicId, o.Rounds, StoreRounds))).ToList();
                OnPropertyChanged(nameof(TopicOptions));
                OnPropertyChanged(nameof(TopicRows));
            }
        }

        /// <summary>The topics of <see cref="TopicOptions"/>, each with its rounds to choose.</summary>
        public IReadOnlyList<TopicOptionRow> TopicRows { get; private set; }

        private TopicRoundsChoice _selectedRounds;
        /// <summary>The rounds of the selected topic; null for a final one and where there is no bank.</summary>
        public TopicRoundsChoice SelectedRounds
        {
            get => _selectedRounds;
            private set { _selectedRounds = value; OnPropertyChanged(nameof(SelectedRounds)); }
        }

        /// <summary>Into the bank, not only into this game; the check then knows of it. The list keeps its order under the mouse.</summary>
        private async void StoreRounds(TopicRoundsChoice choice, TopicRounds rounds)
        {
            var before = choice.Value;
            choice.Stored(rounds);
            await SafeAsync(async () =>
            {
                try { await _topicService.SetRoundsAsync(choice.TopicId, rounds); }
                catch { choice.Stored(before); throw; }
                await RefreshChecksAsync();
            });
        }

        private OptionsDto<TopicOptionDto> _catTopicOptions;
        public OptionsDto<TopicOptionDto> CatTopicOptions
        {
            get => _catTopicOptions;
            private set { _catTopicOptions = value; OnPropertyChanged(nameof(CatTopicOptions)); }
        }

        private string _topicLevels = "";
        /// <summary>"Questions in the bank: 100 ×3 · 200 ×1 …" for the selected topic.</summary>
        public string TopicLevels
        {
            get => _topicLevels;
            private set { _topicLevels = value; OnPropertyChanged(nameof(TopicLevels)); }
        }

        public ObservableCollection<QuestionNoteDto> SelectedQuestionNotes { get; } = [];

        public IReadOnlyList<int> CatPrices => SelectedCell is { Cell.Key.IsFinal: false } c ? SessionSetupService.CatPrices(c.Cell.Key.Round) : [];

        private bool _isEditingText;
        public bool IsEditingText
        {
            get => _isEditingText;
            set { _isEditingText = value; OnPropertyChanged(nameof(IsEditingText)); }
        }

        private string _patchText = "";
        public string PatchText
        {
            get => _patchText;
            set { _patchText = value; OnPropertyChanged(nameof(PatchText)); }
        }

        private string _patchAnswer = "";
        public string PatchAnswer
        {
            get => _patchAnswer;
            set { _patchAnswer = value; OnPropertyChanged(nameof(PatchAnswer)); }
        }

        /// <summary>Asks the host a yes / no question (a MessageBox; GameSmoke answers it itself).</summary>
        public Func<string, bool> Confirm { get; set; }

        public RelayCommand FillRandomCommand { get; private set; }
        public RelayCommand SelectNodeCommand { get; private set; }
        public RelayCommand ReplaceQuestionCommand { get; private set; }
        public RelayCommand ReplaceTopicCommand { get; private set; }
        public RelayCommand MoveToRoundCommand { get; private set; }
        public RelayCommand SetSpecialCommand { get; private set; }
        public RelayCommand CatFromTopicCommand { get; private set; }
        public RelayCommand RandomCatCommand { get; private set; }
        public RelayCommand SetCatPriceCommand { get; private set; }
        public RelayCommand EditTextCommand { get; private set; }
        public RelayCommand SaveTextCommand { get; private set; }

        private void InitBoardSteps()
        {
            FillRandomCommand = new RelayCommand(async p => await SafeAsync(async () =>
            {
                var onlyEmpty = Convert.ToBoolean(p);
                if (!onlyEmpty && Tree.Any(r => r.Topics.Count > 0) &&
                    !Confirm("Replace the whole board with a random one? Its Cats, Auctions, text patches and the chosen final go too."))
                    return;
                await _setup.FillRandomAsync(SelectedSession.Id, onlyEmpty);
                await AfterChangeAsync();
            }), _ => SelectedSession != null && !IsReadOnly);
            SelectNodeCommand = new RelayCommand(async p => await SelectNodeAsync(p));
            ReplaceQuestionCommand = new RelayCommand(async p => { if (p is QuestionOptionDto o) await ReplaceQuestionAsync(o); });
            ReplaceTopicCommand = new RelayCommand(async p => { if (p is TopicOptionDto o) await ReplaceTopicAsync(o); });
            MoveToRoundCommand = new RelayCommand(async p =>
            {
                if (SelectedTopic is { } t && Convert.ToInt32(p) is var round && round != t.Round)
                    await MoveTopicAsync(t, round, BoardRules.TopicsPerRound - 1);
            });
            SetSpecialCommand = new RelayCommand(async p => await SetSpecialAsync((SpecialKind)Convert.ToInt32(p)));
            CatFromTopicCommand = new RelayCommand(async p => { if (p is TopicOptionDto o) await CatFromTopicAsync(o); });
            RandomCatCommand = new RelayCommand(async _ => await SetSpecialAsync(SpecialKind.Cat, random: true));
            SetCatPriceCommand = new RelayCommand(async p => await SetCatPriceAsync(Convert.ToInt32(p)));
            EditTextCommand = new RelayCommand(_ =>
            {
                if (SelectedCell is not { } c) return;
                PatchText = c.Cell.TextOverride ?? c.Cell.Question?.Text ?? "";
                PatchAnswer = c.Cell.AnswerOverride ?? c.Cell.Question?.Answer ?? "";
                IsEditingText = true;
            }, _ => SelectedCell is { Cell.PlayedAt: null });
            SaveTextCommand = new RelayCommand(async _ => await SaveTextAsync());
            GoToProblemCommand = new RelayCommand(async p => await GoToProblemAsync(p as SetupProblemDto));
        }

        private void ClearSelection()
        {
            SelectedNode = null;
            QuestionOptions = null;
            TopicOptions = null;
            CatTopicOptions = null;
            SelectedRounds = null;
            TopicLevels = "";
            IsEditingText = false;
            SelectedQuestionNotes.Clear();
        }

        /// <summary>The board again from the database: both trees and the selection by its key.</summary>
        public async Task RefreshBoardAsync()
        {
            if (SelectedSession == null) return;
            var board = await _setup.GetBoardAsync(SelectedSession.Id);
            var key = SelectedNode switch
            {
                SetupCellNode c => (c.Cell.Key.Round, c.Cell.Key.TopicOrder, c.Cell.Key.Level),
                SetupTopicNode t => (t.Round, t.TopicOrder, 0),
                _ => (0, 0, 0),
            };
            Tree.Clear();
            for (var round = 1; round <= BoardRules.RoundsCount; round++)
                Tree.Add(new SetupRoundNode(round, board.Where(c => c.Key.Round == round)));
            FinalTree.Clear();
            FinalTree.Add(new SetupRoundNode(BoardRules.FinalRound, board.Where(c => c.Key.IsFinal)));

            var topic = Tree.Concat(FinalTree).SelectMany(r => r.Topics).FirstOrDefault(t => t.Round == key.Item1 && t.TopicOrder == key.Item2);
            if (topic != null) topic.IsExpanded = true;
            _selectedNode = key.Item3 == 0 ? topic : topic?.Cells.FirstOrDefault(c => c.Cell.Key.Level == key.Item3);
            SelectedNode = _selectedNode;
        }

        /// <summary>The panel for a node: replace options, Cat topics, notes or the topic's levels.</summary>
        /// <summary>No bank here: the away PC, or a session frozen at home while it is away.</summary>
        private bool IsFrozen => IsOffline || SelectedSession?.AwayPackageId != null;

        public async Task SelectNodeAsync(object node) => await SafeAsync(async () =>
        {
            SelectedNode = node;
            IsEditingText = false;
            QuestionOptions = null;
            TopicOptions = null;
            CatTopicOptions = null;
            SelectedRounds = null;
            SelectedQuestionNotes.Clear();
            TopicLevels = "";
            var id = SelectedSession.Id;
            switch (node)
            {
                case SetupCellNode c:
                    if (!IsFrozen)
                    {
                        QuestionOptions = await _setup.GetQuestionOptionsAsync(id, c.Cell.Key);
                        if (!c.Cell.Key.IsFinal) CatTopicOptions = await _setup.GetCatTopicOptionsAsync(id);
                    }
                    if (c.Cell.Question is { } q)
                        foreach (var n in await _setup.GetQuestionNotesAsync(q.Id)) SelectedQuestionNotes.Add(n);
                    break;
                case SetupTopicNode t when !IsFrozen:
                    TopicOptions = await _setup.GetTopicOptionsAsync(id, t.Round, t.TopicOrder);
                    if (t.Round != BoardRules.FinalRound && await _topicService.GetTopicAsync(t.TopicId) is { } topic)
                        SelectedRounds = new TopicRoundsChoice(t.TopicId, topic.Rounds, StoreRounds);
                    var levels = await _setup.GetTopicLevelCountsAsync(t.TopicId);
                    TopicLevels = "Questions in the bank: " + string.Join(" · ", levels.OrderBy(l => l.Key).Select(l =>
                        $"{(l.Key == BoardRules.FinalLevel ? "final" : BoardRules.Price(1, l.Key).ToString())} ×{l.Value}"));
                    break;
            }
        });

        public Task ReplaceQuestionAsync(QuestionOptionDto option) => ChangeCellAsync(c => _setup.ReplaceQuestionAsync(SelectedSession.Id, c.Cell.Key, option.Question.Id));

        public async Task ReplaceTopicAsync(TopicOptionDto option) => await SafeAsync(async () =>
        {
            if (SelectedTopic is not { } t) return;
            await _setup.ReplaceTopicAsync(SelectedSession.Id, t.Round, t.TopicOrder, option.TopicId);
            await AfterChangeAsync();
        });

        /// <summary>Swaps a topic with the one at the target place (another round or another row).</summary>
        public async Task MoveTopicAsync(SetupTopicNode topic, int toRound, int toTopicOrder) => await SafeAsync(async () =>
        {
            await _setup.MoveTopicAsync(SelectedSession.Id, topic.Round, topic.TopicOrder, toRound, toTopicOrder);
            SelectedNode = null;
            await AfterChangeAsync();
            await SelectNodeAsync(Tree[toRound - 1].Topics[toTopicOrder]);
        });

        /// <summary>Regular, Auction, or a Cat with a random question from a free topic and the cell's nominal as its price.</summary>
        public Task SetSpecialAsync(SpecialKind special, bool random = false) => ChangeCellAsync(async c =>
        {
            if (special != SpecialKind.Cat)
            {
                await _setup.SetSpecialAsync(SelectedSession.Id, c.Cell.Key, special);
                return;
            }
            var question = c.Cell.Special == SpecialKind.Cat && !random ? c.Cell.Question : await _setup.RandomCatQuestionAsync(SelectedSession.Id);
            if (question == null) throw new SetupRuleException("No free topic for a Cat in a bag: every round topic of this language is on the board or excluded.");
            await _setup.SetSpecialAsync(SelectedSession.Id, c.Cell.Key, SpecialKind.Cat, question.Id,
                c.Cell.CatPrice ?? BoardRules.Price(c.Cell.Key.Round, c.Cell.Key.Level));
        });

        private Task CatFromTopicAsync(TopicOptionDto topic) => ChangeCellAsync(async c =>
        {
            var questions = (await _questionService.GetQuestionsByTopicAsync(topic.TopicId))?.ToList() ?? [];
            if (questions.Count == 0) throw new SetupRuleException($"{topic.Name} has no question.");
            await _setup.SetSpecialAsync(SelectedSession.Id, c.Cell.Key, SpecialKind.Cat, questions[Random.Shared.Next(questions.Count)].Id,
                c.Cell.CatPrice ?? BoardRules.Price(c.Cell.Key.Round, c.Cell.Key.Level));
        });

        private Task SetCatPriceAsync(int price) => ChangeCellAsync(c =>
            c.Cell.Special == SpecialKind.Cat && c.Cell.Question != null
                ? _setup.SetSpecialAsync(SelectedSession.Id, c.Cell.Key, SpecialKind.Cat, c.Cell.Question.Id, price)
                : throw new SetupRuleException("Make the cell a Cat in a bag first."));

        public Task SaveTextAsync() => ChangeCellAsync(async c =>
        {
            await _setup.SetOverrideAsync(SelectedSession.Id, c.Cell.Key,
                PatchText == c.Cell.Question?.Text ? null : PatchText, PatchAnswer == c.Cell.Question?.Answer ? null : PatchAnswer);
            IsEditingText = false;
        });

        /// <summary>A change to the selected cell, then the tree, the panel and the checks again.</summary>
        private async Task ChangeCellAsync(Func<SetupCellNode, Task> change) => await SafeAsync(async () =>
        {
            if (SelectedCell is not { } cell) return;
            await change(cell);
            await AfterChangeAsync();
        });

        private async Task AfterChangeAsync()
        {
            await RefreshBoardAsync();
            var message = SetupMessage;
            if (SelectedNode != null) await SelectNodeAsync(SelectedNode);
            SetupMessage = message;
            await RefreshChecksAsync();
            await RefreshNotesAsync();
            await ApplyToRunningGameAsync();
        }

        public ObservableCollection<SetupProblemDto> Problems { get; } = [];
        public ObservableCollection<SessionNoteDto> SessionNotes { get; } = [];
        public RelayCommand GoToProblemCommand { get; private set; }
        private int _lastNoteSeen;

        partial void OnSetupChecked(IReadOnlyList<SetupProblemDto> problems)
        {
            Problems.Clear();
            foreach (var p in problems) Problems.Add(p);
        }

        /// <summary>The Board or Final step with the problem's cell selected.</summary>
        private async Task GoToProblemAsync(SetupProblemDto problem)
        {
            if (problem?.Cell is not { } key) return;
            SetupStep = key.IsFinal ? FinalStep : BoardStep;
            var topic = Tree.Concat(FinalTree).SelectMany(r => r.Topics).FirstOrDefault(t => t.Round == key.Round && t.TopicOrder == key.TopicOrder);
            if (topic == null) return;
            topic.IsExpanded = true;
            await SelectNodeAsync(topic.Cells.FirstOrDefault(c => c.Cell.Key == key) ?? (object)topic);
        }

        private async Task RefreshNotesAsync()
        {
            SessionNotes.Clear();
            if (SelectedSession == null) return;
            foreach (var n in await _setup.GetNotesAsync(SelectedSession.Id)) SessionNotes.Add(n);
        }

        /// <summary>
        /// A change while this session is loaded into the game. Before Start the game takes the whole board again
        /// (topics, specials, prices); during the game unplayed cells and the final not yet open take the new questions,
        /// and the change goes to the game log.
        /// </summary>
        private async Task ApplyToRunningGameAsync()
        {
            var game = ViewModelLocator.GameViewModel;
            if (SelectedSession == null || game.SessionId != SelectedSession.Id) return;
            if (!game.IsGameStarted)
            {
                await LoadIntoGameAsync(checkFirst: false);
                return;
            }
            var board = await _setup.GetBoardAsync(SelectedSession.Id);
            if (!game.IsFinalQuestionOpen)
            {
                // Strikes of topic rows still there are kept; a replaced topic comes back unstruck only if it was never struck.
                FinalQuestions = FinalQuestionsOf(board, game.ResultsPlayedCells());
                game.Final.SetTopics(FinalQuestions);
            }
            var notes = await _setup.GetNotesAsync(SelectedSession.Id);
            var fresh = notes.Where(n => n.Kind == NoteKind.Auto && n.Seq > _lastNoteSeen).Select(n => n.Text).ToList();
            _lastNoteSeen = notes.Count == 0 ? 0 : notes.Max(n => n.Seq);
            game.ApplySetupChanges(board.Select(QuestionOf), fresh);
            // A replaced question's media into the local cache, as for the whole board at loading.
            try { await _multimediaService.PrefetchAsync(board.Where(c => c.PlayedAt == null && c.Question?.MultimediaId != null).Select(c => c.Question!.MultimediaId)); }
            catch (Exception e) { SetupMessage = $"Media: prefetch failed: {e.Message}"; }
        }
    }
}
