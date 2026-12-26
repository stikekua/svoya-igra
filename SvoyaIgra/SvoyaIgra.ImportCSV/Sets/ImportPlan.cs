using SvoyaIgra.Dal.Dto;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.ImportCSV.Sets;

/// <summary>The files of each Id (in lower case), those beside the CSV and those in the store together.</summary>
/// <param name="NotStored">Ids with files beside the CSV for a place that is empty in the store.</param>
public sealed record SetFiles(IReadOnlyDictionary<string, IReadOnlyList<MediaFile>> ById, IReadOnlySet<string>? NotStored = null)
{
    public bool IsNotStored(string multimediaId) => NotStored?.Contains(multimediaId.ToLowerInvariant()) == true;

    public IReadOnlyList<MediaFile> Of(string? multimediaId) =>
        multimediaId != null && ById.TryGetValue(multimediaId.ToLowerInvariant(), out var files) ? files : [];
}

/// <param name="TopicId">The topic of the bank; null: a new one.</param>
public sealed record ImportTarget(int? TopicId, string Label);

/// <param name="Updated">Questions exported from this bank and changed in the file.</param>
/// <param name="Existing">Questions the topic has already, and repeats in the file.</param>
/// <param name="MediaAdded">Questions the topic has without media, and the file has files for them.</param>
public sealed record ImportPlanTopic(string Name, TopicDifficulty Kind, ImportTarget Target, IReadOnlyList<ImportTarget> Choices,
    int New, int Existing, int MediaAdded, IReadOnlyList<ImportProblem> Problems, int Updated = 0);

/// <summary>What an import of a set would do: shown before anything is written, and then done exactly so.</summary>
public sealed class ImportPlan
{
    public static readonly ImportTarget NewTopic = new(null, "новая тема");

    private readonly string _lang;
    private readonly List<BankImportTopic> _import = [];

    public IReadOnlyList<ImportPlanTopic> Topics { get; private set; } = [];

    /// <summary>Of the whole file: errors first, then by line.</summary>
    public IReadOnlyList<ImportProblem> Problems { get; private set; } = [];

    public int NewQuestions => Topics.Sum(t => t.New);

    public int Updated => Topics.Sum(t => t.Updated);

    /// <summary>Questions changed in the bank and in the file since the export; the user says which text stays.</summary>
    public int Conflicts { get; private set; }

    /// <summary>Updates keep the author of the question.</summary>
    public bool NeedsAuthor => NewQuestions > 0;

    public int MediaAdded => Topics.Sum(t => t.MediaAdded);

    /// <summary>No error and something to write.</summary>
    public bool CanImport => _import.Count > 0 && !Problems.Any(p => p.IsError);

    /// <summary>The Ids of what is written; other media of the set are not copied.</summary>
    public IReadOnlyList<string> MediaIds => _import.SelectMany(t => t.Questions).Select(q => q.MultimediaId).OfType<string>().Distinct().ToList();

    public BankImport ToImport(string authorName) => new(authorName.Trim(), _lang, _import);

    private ImportPlan(string lang) => _lang = lang;

    /// <summary>A topic of the file for <c>targets</c>: a round topic and a final one can have the same name.</summary>
    public static string TargetKey(string topicName, TopicDifficulty kind) => kind == TopicDifficulty.Final ? $"{topicName}\u001ffinal" : topicName;

    /// <param name="targets">Topics the user sent elsewhere, by <see cref="TargetKey"/>; a target that cannot be chosen is ignored.</param>
    /// <param name="takeConflicts">Of <see cref="Conflicts"/> the text of the file is written; false: that of the bank stays.</param>
    public static ImportPlan Build(CsvSet set, IReadOnlyList<BankTopicDto> bank, string lang, SetFiles files,
        IReadOnlyDictionary<string, int?> targets, bool takeConflicts = false)
    {
        var chosen = targets.GroupBy(t => t.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
        var plan = new ImportPlan(lang);
        var topics = new List<ImportPlanTopic>();
        var questions = bank.SelectMany(t => t.Questions.Select(q => (Topic: t, Question: q))).ToDictionary(q => q.Question.Id);
        var elsewhere = bank.Where(t => t.Lang == lang).SelectMany(t => t.Questions.Select(q => (Topic: t, Key: QuestionKey.Of(q.Text, q.Answer)))).ToLookup(q => q.Key, q => q.Topic);
        var content = new Dictionary<int, TopicContent>(); // two topics of the file may go to one of the bank
        foreach (var rows in set.Rows.GroupBy(r => TargetKey(r.Topic, r.Kind), StringComparer.OrdinalIgnoreCase))
        {
            var (name, kind) = (rows.First().Topic, rows.First().Kind);
            var named = bank.Where(t => string.Equals(t.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)).ToList();
            var possible = bank.Where(t => t.Lang == lang && t.Difficulty == kind).ToList();
            var same = named.Where(possible.Contains).MinBy(t => t.Id);
            // A second topic of the same name would only hide the first one.
            List<ImportTarget> choices = [.. same == null ? [NewTopic] : Array.Empty<ImportTarget>(), .. possible.Select(t => new ImportTarget(t.Id, t.Name))];
            var target = chosen.TryGetValue(rows.Key, out var id) && choices.FirstOrDefault(c => c.TopicId == id) is { } choice ? choice
                : same != null ? choices.First(c => c.TopicId == same.Id) : NewTopic;

            var problems = new List<ImportProblem>();
            if (target.TopicId == null && named.Count > 0)
                problems.Add(new ImportProblem(null, false, $"тема «{name}» уже есть в другом языке или виде, будет ещё одна", name));

            var known = target.TopicId is { } topicId
                ? content.TryGetValue(topicId, out var seen) ? seen : content[topicId] = new TopicContent(bank.First(t => t.Id == topicId).Questions)
                : new TopicContent([]);
            var rounds = rows.Select(r => r.Rounds).FirstOrDefault(r => r != null);
            if (target.TopicId is { } bankTopicId && rounds != null && bank.First(t => t.Id == bankTopicId).Rounds != rounds)
                problems.Add(new ImportProblem(null, false, $"у темы «{target.Label}» в базе другие раунды, они не меняются", name));

            var (added, existing, media, updated) = (new List<BankImportQuestion>(), 0, new List<BankImportQuestion>(), 0);
            var mediaByKey = 0;
            foreach (var row in rows)
            {
                var question = new BankImportQuestion(row.Type, row.Level, row.Text, row.Answer, row.MultimediaId);
                var key = QuestionKey.Of(row.Text, row.Answer);
                if (row.Key != null && questions.TryGetValue(row.Key.QuestionId, out var exported))
                {
                    var (home, q) = exported;
                    var (inBank, inFile) = (QuestionKey.Fingerprint(q.Type, q.Difficulty, q.Text, q.Answer), QuestionKey.Fingerprint(row.Type, row.Level, row.Text, row.Answer));
                    var isBankUntouched = row.Key.Fingerprint == inBank;
                    // In another database the Id is somebody else's; under the name of its topic it is this question, changed since.
                    if (isBankUntouched || inFile == inBank || string.Equals(home.Name.Trim(), name, StringComparison.OrdinalIgnoreCase))
                    {
                        known.Levels.Add(q.Difficulty);
                        var brings = BringsMedia(row, q.MultimediaId) ? row.MultimediaId : null;
                        if (brings == null && q.MultimediaId != null && !q.MultimediaId.Equals(row.MultimediaId, StringComparison.OrdinalIgnoreCase) && files.Of(row.MultimediaId).Count > 0)
                            problems.Add(new ImportProblem(row.Line, false, "у вопроса уже есть другие файлы: их меняют в карточке", name));

                        var isFileUntouched = inFile == row.Key.Fingerprint || inFile == inBank;
                        var isConflict = !isBankUntouched && !isFileUntouched;
                        if (isConflict) plan.Conflicts++;
                        if (isFileUntouched || (isConflict && !takeConflicts))
                        {
                            if (isConflict) problems.Add(new ImportProblem(row.Line, false, $"вопрос изменился и в базе: там «{q.Text}» — «{q.Answer}»", name));
                            else if (brings == null) existing++;
                            if (brings == null) continue;
                            mediaByKey++;
                            plan._import.Add(new BankImportTopic(home.Id, home.Name, home.Difficulty, [new(q.Type, q.Difficulty, q.Text, q.Answer, brings)]));
                            continue;
                        }
                        if (home.Difficulty != row.Kind)
                        {
                            problems.Add(new ImportProblem(row.Line, true, $"вопрос из темы «{home.Name}»: раунд и финал не меняются", name));
                            continue;
                        }
                        problems.Add(new ImportProblem(row.Line, false, $"обновится вопрос «{q.Text}» — «{q.Answer}»" + (home.Id == target.TopicId ? "" : $", он останется в теме «{home.Name}»"), name));
                        plan._import.Add(new BankImportTopic(home.Id, home.Name, home.Difficulty, [question with { MultimediaId = brings, UpdateId = q.Id }]));
                        updated++;
                        continue;
                    }
                }
                if (known.MediaOf.TryGetValue(key, out var own))
                {
                    if (BringsMedia(row, own))
                    {
                        media.Add(question);
                        known.MediaOf[key] = Added;
                    }
                    else existing++;
                    continue;
                }
                // Questions with files often share their text ("Name the toy"): that says nothing.
                if (!known.Texts.Add(QuestionKey.OfText(row.Text)) && !QuestionFiles.NeedsQuestionFile(row.Type))
                    problems.Add(new ImportProblem(row.Line, false, "такой вопрос уже есть с другим ответом", name));
                if (elsewhere[key].FirstOrDefault(t => t.Id != target.TopicId) is { } twin)
                    problems.Add(new ImportProblem(row.Line, false, $"такой же вопрос есть в теме «{twin.Name}»", name));
                known.MediaOf[key] = Added; // a repeat in the file adds nothing to it
                known.Levels.Add(row.Level);
                problems.AddRange(FileProblems(row, files.Of(row.MultimediaId)).Select(m => new ImportProblem(row.Line, false, m, name)));
                added.Add(question);
            }

            var missing = Enumerable.Range(1, BoardRules.LevelsCount).Where(l => !known.Levels.Contains((QuestionDifficulty)l)).ToList();
            if (kind == TopicDifficulty.Round && added.Count > 0 && missing.Count > 0)
                problems.Add(new ImportProblem(null, false, $"тема «{name}» неполная: нет вопросов за {string.Join(", ", missing.Select(l => l * 100))}", name));

            topics.Add(new ImportPlanTopic(name, kind, target, choices, added.Count, existing, media.Count + mediaByKey,
                [.. set.Problems.Where(p => string.Equals(p.Topic, name, StringComparison.OrdinalIgnoreCase)), .. problems], updated));
            if (added.Count + media.Count > 0) plan._import.Add(new BankImportTopic(target.TopicId, name, kind, [.. added, .. media],
                target.TopicId == null ? rounds ?? TopicRounds.Any : TopicRounds.Any));
        }

        // An Id without its files, from an import before the files were there, is no media either.
        bool BringsMedia(CsvSetRow row, string? own) => files.Of(row.MultimediaId).Count > 0
            && (own == null || (own.Equals(row.MultimediaId, StringComparison.OrdinalIgnoreCase) && files.IsNotStored(own)));

        plan.Topics = topics;
        plan.Problems = set.Problems.Concat(topics.SelectMany(t => t.Problems)).Distinct()
            .OrderByDescending(p => p.IsError).ThenBy(p => p.Line ?? int.MaxValue).ToList();
        return plan;
    }

    private static IEnumerable<string> FileProblems(CsvSetRow row, IReadOnlyList<MediaFile> files)
    {
        var shown = QuestionFiles.Shown(row.Type, MultimediaForEnum.Question, files.Where(f => f.For == MultimediaForEnum.Question).Select(f => (f.Name, f.Kind)));
        if (QuestionFiles.NeedsQuestionFile(row.Type) && shown.Count == 0) yield return $"{row.Type} без медиа: файла вопроса нет";
        else if (row.MultimediaId != null && files.Count == 0) yield return "есть MultimediaId, но файлов нет";
        foreach (var file in files.Where(f => !QuestionFiles.Accepts(row.Type, f.For, f.Kind)))
            yield return $"файл {file.Name} не того вида, игра его не покажет";
    }

    /// <summary>In place of an Id: the file has given the question its media already.</summary>
    private const string Added = "";

    /// <summary>What a topic has, with what the file adds to it.</summary>
    private sealed class TopicContent(IReadOnlyList<BankQuestionDto> questions)
    {
        public Dictionary<string, string?> MediaOf { get; } =
            questions.GroupBy(q => QuestionKey.Of(q.Text, q.Answer)).ToDictionary(g => g.Key, g => g.First().MultimediaId);
        public HashSet<string> Texts { get; } = questions.Select(q => QuestionKey.OfText(q.Text)).ToHashSet();
        public HashSet<QuestionDifficulty> Levels { get; } = questions.Select(q => q.Difficulty).ToHashSet();
    }
}
