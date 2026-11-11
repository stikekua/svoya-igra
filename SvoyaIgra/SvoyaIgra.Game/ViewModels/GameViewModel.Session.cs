using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Game.ViewModels.Helpers;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>
    /// The game's link to its prepared session in the database: start and finish, played cells, team names.
    /// A database failure is written to the game log and never stops the game.
    /// </summary>
    public partial class GameViewModel
    {
        private ISessionSetupService _sessionSetup;
        private readonly DispatcherTimer _renameTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
        private readonly HashSet<int> _renamedTeams = [];

        private Guid _sessionId;
        /// <summary>The GameSession the loaded board belongs to; empty for test questions.</summary>
        public Guid SessionId
        {
            get => _sessionId;
            set
            {
                if (_sessionId == value) return;
                _sessionId = value;
                OnPropertyChanged(nameof(SessionId));
            }
        }

        private bool _isNoteShown;
        /// <summary>The note box of the host is open (N in the question panel, or the Note button).</summary>
        public bool IsNoteShown
        {
            get => _isNoteShown;
            set
            {
                if (_isNoteShown == value) return;
                _isNoteShown = value;
                OnPropertyChanged(nameof(IsNoteShown));
                OnPropertyChanged(nameof(NoteAbout));
            }
        }

        private string _noteText = "";
        public string NoteText
        {
            get => _noteText;
            set { _noteText = value; OnPropertyChanged(nameof(NoteText)); }
        }

        /// <summary>What the note will be about: the open question, or the game.</summary>
        public string NoteAbout => IsQuestion && CurrentQuestion is { Level: > 0 } q
            ? $"About: {q.TopicName} · {q.Price} — {q.QuestionText}"
            : "About the game";

        public RelayCommand ShowNoteCommand { get; private set; }
        public RelayCommand SaveNoteCommand { get; private set; }
        public RelayCommand HideNoteCommand { get; private set; }

        private void InitSession(ISessionSetupService sessionSetup)
        {
            _sessionSetup = sessionSetup;
            _renameTimer.Tick += (_, _) => { _renameTimer.Stop(); RenameTeams(); };
            ShowNoteCommand = new RelayCommand(_ => { NoteText = ""; IsNoteShown = true; });
            HideNoteCommand = new RelayCommand(_ => IsNoteShown = false);
            SaveNoteCommand = new RelayCommand(_ => SaveNote(), _ => !string.IsNullOrWhiteSpace(NoteText));
        }

        private void SaveNote()
        {
            var text = NoteText.Trim();
            if (text.Length == 0) return;
            var q = IsQuestion && CurrentQuestion is { Level: > 0 } open ? open : null;
            SessionDal("note", s => s.AddNoteAsync(SessionId, text, q == null ? null : new CellKey(q.Round, q.TopicOrder, q.Level), q?.QuestionId));
            Log($"📝 {text}");
            IsNoteShown = false;
            NoteText = "";
        }

        /// <summary>
        /// The setup changed cells of this game while it runs (a replace or a text patch): unplayed questions take the
        /// new text, and the change goes to the game log.
        /// </summary>
        public void ApplySetupChanges(IEnumerable<Question> fromBoard, IEnumerable<string> logLines)
        {
            var byCell = fromBoard.Where(q => q.Level > 0).ToDictionary(q => (q.Round, q.TopicOrder, q.Level));
            foreach (var q in AllRoundsQuestions.SelectMany(r => r).SelectMany(t => t.Questions).Where(q => q.NotYetAsked && q.Level > 0))
            {
                if (!byCell.TryGetValue((q.Round, q.TopicOrder, q.Level), out var n)) continue;
                q.QuestionId = n.QuestionId;
                q.QuestionText = n.QuestionText;
                q.QuestionAnswer = n.QuestionAnswer;
                q.QuestionType = n.QuestionType;
                q.MediaLink = n.MediaLink;
            }
            foreach (var line in logLines) Log(line);
        }

        /// <summary>Cells of questions in the results file of the current session (round, topic row, level).</summary>
        public IReadOnlySet<(int Round, int TopicOrder, int Level)> ResultsPlayedCells() =>
            (_results.Current?.PlayedCells() ?? []).ToHashSet();

        /// <summary>Player names typed in the cockpit are the teams' names of the session (saved a moment after typing).</summary>
        private void WatchPlayerNames()
        {
            foreach (var (player, index) in Players.Select((p, i) => (p, i)))
                player.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(Player.Name) || SessionId == Guid.Empty) return;
                    _renamedTeams.Add(index);
                    _renameTimer.Stop();
                    _renameTimer.Start();
                };
        }

        private void RenameTeams()
        {
            var renamed = _renamedTeams.ToList();
            _renamedTeams.Clear();
            foreach (var i in renamed)
            {
                var name = Players[i].Name;
                if (!string.IsNullOrWhiteSpace(name)) SessionDal($"rename team {i + 1}", s => s.RenameTeamAsync(SessionId, i, name));
            }
        }

        private void OnGameStarted() => SessionDal("start", s => s.MarkStartedAsync(SessionId));

        private void OnGameFinished() => SessionDal("finish", s => s.MarkFinishedAsync(SessionId));

        private void OnCellOpened(Question q)
        {
            if (q.Level > 0) SessionDal("played cell", s => s.MarkPlayedAsync(SessionId, new CellKey(q.Round, q.TopicOrder, q.Level)));
        }

        private async void SessionDal(string what, Func<ISessionSetupService, Task> action)
        {
            if (_sessionSetup == null || SessionId == Guid.Empty) return;
            try { await action(_sessionSetup); }
            catch (Exception e) { Log($"Database ({what}) failed: {e.Message}"); }
        }
    }
}
