using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>
    /// Away games. At home: Export package (the session is frozen), Cancel away, Import results. On the away PC
    /// (offline mode): Open package, and Export results to take home.
    /// </summary>
    public partial class QuestionsSetupViewModel
    {
        private AwayExporter _exporter;
        private GameResultsRecorder _results;
        private string _mediaRoot;

        /// <summary>(suggested file name, extension) → the chosen path, or null. A save dialog unless a test sets it.</summary>
        public Func<string, string, string> SaveFileAsk { get; set; } = AskSave;

        /// <summary>(extension) → the chosen path, or null. An open dialog unless a test sets it.</summary>
        public Func<string, string> OpenFileAsk { get; set; } = AskOpen;

        /// <summary>At home: the session went away with a package and is frozen here.</summary>
        public bool IsAway => !IsOffline && SelectedSession?.AwayPackageId != null;

        public bool IsHome => !IsOffline;

        public RelayCommand ExportPackageCommand { get; private set; }
        public RelayCommand CancelAwayCommand { get; private set; }
        public RelayCommand ImportResultsCommand { get; private set; }
        public RelayCommand OpenPackageCommand { get; private set; }
        public RelayCommand ExportResultsCommand { get; private set; }

        private void InitAway(AwayExporter exporter, GameResultsRecorder results, string mediaRoot)
        {
            _exporter = exporter;
            _results = results;
            _mediaRoot = mediaRoot;
            // Also while away and not yet played: the same package again (another copy, or after a failed write).
            ExportPackageCommand = new RelayCommand(async _ => await ExportPackageAsync(),
                _ => _exporter != null && SelectedSession is { Status: SessionStatus.Prepared } && !_hasErrors);
            CancelAwayCommand = new RelayCommand(async _ => await CancelAwayAsync(), _ => _away != null && IsAway);
            ImportResultsCommand = new RelayCommand(async _ => await ImportResultsAsync(), _ => _away != null);
            OpenPackageCommand = new RelayCommand(async _ => await OpenPackageAsync(), _ => IsOffline);
            ExportResultsCommand = new RelayCommand(async _ => await ExportResultsAsync(), _ => IsOffline && AwayGameId() != Guid.Empty);
        }

        private void RaiseAwayCommands()
        {
            ExportPackageCommand?.RaiseCanExecuteChanged();
            CancelAwayCommand?.RaiseCanExecuteChanged();
            ExportResultsCommand?.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(IsAway));
        }

        /// <summary>Home: the selected session goes away as a package; it is frozen here until its results come back.</summary>
        public Task ExportPackageAsync() => SafeAsync(async () =>
        {
            var session = SelectedSession ?? throw new InvalidOperationException("Choose a game first.");
            if (ViewModelLocator?.GameViewModel?.SessionId == session.Id)
                throw new SetupRuleException("This game is loaded into the game here, so it could still be played here: load another game (or test questions) first, then export.");
            var path = SaveFileAsk(FileNameOf(session, GamePackageFile.Extension), GamePackageFile.Extension);
            if (path == null) return;
            var missing = await _exporter.ExportAsync(session.Id, path);
            await RefreshSessionsAsync();
            await ReloadSessionAsync();
            SetupMessage = $"Package saved: {path}. The game is away now: it cannot change or be played here until its results are imported or away is cancelled."
                           + (missing.Count > 0 ? $" Media missing or not downloaded for: {string.Join(", ", missing)}. Check them and export again: away there is no way to get them." : "");
        });

        /// <summary>Home: the session can be changed again; the package made before can no longer be imported.</summary>
        public Task CancelAwayAsync() => SafeAsync(async () =>
        {
            await _away.CancelAwayAsync(SelectedSession.Id);
            await RefreshSessionsAsync();
            await ReloadSessionAsync();
            SetupMessage = "Away cancelled: the game can change here again; its earlier package can no longer be imported.";
        });

        /// <summary>Home: what an away game wrote goes into its session; its results file and log go to the results folder.</summary>
        public Task ImportResultsAsync() => SafeAsync(async () =>
        {
            var path = OpenFileAsk(ResultsPackageFile.Extension);
            if (path == null) return;
            var package = ResultsPackageFile.Read(path);
            var summary = await _away.ImportAsync(package.Manifest, package.Journal);
            var placed = ResultsPackageFile.PlaceResults(package, _results.Folder);
            await RefreshSessionsAsync();
            await OpenSessionAsync(package.Manifest.SessionId);
            SetupMessage = $"Imported: {summary.PlayedCells} played cells, {summary.Notes} notes, {summary.Patches} text patches, {summary.TeamNames} team names"
                           + (summary.Started ? ", start" : "") + (summary.Finished ? ", finish" : "")
                           + (placed != null ? $". Results: {placed}" : ". No results file in the package") + ".";
        });

        /// <summary>Away: checks and unpacks a package from home; its media go to the local media folder.</summary>
        public Task OpenPackageAsync() => SafeAsync(async () =>
        {
            var path = OpenFileAsk(GamePackageFile.Extension);
            if (path == null) return;
            var id = await Task.Run(() => _offlineGames.OpenPackage(path, _mediaRoot));
            await RefreshSessionsAsync();
            await OpenSessionAsync(id);
            SetupMessage = $"Package opened: {SelectedSession?.Name}. Load into game when ready.";
        });

        /// <summary>Away: everything this game wrote, in one file to take home.</summary>
        public Task ExportResultsAsync() => SafeAsync(async () =>
        {
            var id = AwayGameId();
            var session = await _setup.GetSessionAsync(id) ?? throw new InvalidOperationException("No away game to export.");
            var path = SaveFileAsk(FileNameOf(session, ResultsPackageFile.Extension), ResultsPackageFile.Extension);
            if (path == null) return;
            var results = _results.Current?.SessionId == id ? _results.Current : GameResultsStore.FindSession(_results.Folder, id);
            var resultsPath = results == null ? null : Path.Combine(_results.Folder, GameResultsStore.FileName(results));
            var logPath = results == null ? null : Path.Combine(_results.Folder, GameResultsStore.LogFileName(results));
            await Task.Run(() => ResultsPackageFile.Write(path, _offlineGames.SnapshotManifest(id), _offlineGames.Journal(id), resultsPath, logPath));
            SetupMessage = $"Results saved: {path}. Import them at home (Question setup, 1 Game, Import results).";
        });

        /// <summary>The away game to export: the one loaded into the game, else the selected one.</summary>
        private Guid AwayGameId()
        {
            if (_offlineGames == null) return Guid.Empty;
            var loaded = ViewModelLocator?.GameViewModel?.SessionId ?? Guid.Empty;
            if (loaded != Guid.Empty && _offlineGames.Has(loaded)) return loaded;
            return SelectedSession?.Id ?? Guid.Empty;
        }

        private static string FileNameOf(SessionSummaryDto session, string extension)
        {
            var name = string.Concat((session.Name ?? "game").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
            return $"{DateTime.Now:yyyy-MM-dd}_{name}{extension}";
        }

        private static string AskSave(string suggestedName, string extension)
        {
            var dialog = new SaveFileDialog { FileName = suggestedName, DefaultExt = extension, Filter = $"{extension} files|*{extension}" };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        private static string AskOpen(string extension)
        {
            var dialog = new OpenFileDialog { DefaultExt = extension, Filter = $"{extension} files|*{extension}" };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }
    }
}
