using System.IO;
using SvoyaIgra.Agents;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>Gives the agents the questions of the bot, as the screen «На проверку» has them, and keeps their advices. Writes nothing to the bot.</summary>
public sealed class SubmissionReview(SubmissionReader reader, BotMedia botMedia, BankState bank, AdviceStore advices, ISourceChecker sources, IUiThread ui) : IAgentReview
{
    public const int PictureSide = 1600;

    private readonly HashSet<(string Version, MultimediaForEnum Place)> _seen = []; // pictures an agent has looked at

    public bool IsConfigured => reader.IsConfigured;

    public async Task<IReadOnlyList<AgentSubmission>> ListAsync()
    {
        var (topics, versions) = await WaitingAsync();
        return await ui.RunAsync(() => Task.FromResult<IReadOnlyList<AgentSubmission>>(topics.Select(t => new AgentSubmission(t.Id, t.Name, t.Lang,
            t.Rounds == TopicRounds.Any ? null : (int)t.Rounds, t.State == TopicState.InReview ? "in review" : "waiting", t.Questions.Count,
            t.Questions.Count(q => SubmissionCheck.IsOpen(q) && advices.Of(q, versions[q.Id]) == null),
            Enumerable.Range(1, BoardRules.LevelsCount).Except(t.Questions.Where(q => q.Mark != QuestionMark.Rejected).Select(q => (int)SubmissionCheck.NowOf(q).Level)).ToList())).ToList()));
    }

    public async Task<IReadOnlyList<AgentSubmissionQuestion>> ReadAsync(Guid topicId)
    {
        Check();
        var inBank = await ui.RunAsync(async () =>
        {
            if (!bank.IsRead) await bank.LoadAsync();
            return bank.Topics;
        });
        var reading = await SaidAsync(() => reader.ReadAsync(inBank));
        var topic = reading.Topics.FirstOrDefault(t => t.Id == topicId && SubmissionCheck.IsWaiting(t.State)) ?? throw new AgentRefusedException("Эта тема не ждёт проверки");
        return await ui.RunAsync(() => Task.FromResult<IReadOnlyList<AgentSubmissionQuestion>>(topic.Questions.Select(q =>
        {
            var (now, files) = (SubmissionCheck.NowOf(q), reading.Files[q.Id]);
            return new AgentSubmissionQuestion(q.Id, now.Type, (int)now.Level, now.Text, now.Answer, q.Mark.ToString(), q.Note, reading.Versions[q.Id],
                SubmissionCheck.ProblemsOf(now, q, files), reading.SimilarTo(q.Id),
                [.. FileOf(q.File, files.QuestionProblem), .. FileOf(q.AnswerFile, files.AnswerProblem)], advices.Of(q, reading.Versions[q.Id]) != null);
        }).ToList()));
    }

    private static IEnumerable<AgentSubmissionFile> FileOf(BotFile? file, string problem)
    {
        if (file == null) yield break;
        var kind = QuestionMedia.KindOf(file.Name);
        yield return new AgentSubmissionFile(file.For, kind.ToString(), kind == MediaType.Image && problem.Length == 0, problem.Length == 0 ? null : problem);
    }

    public async Task<byte[]> PictureAsync(Guid questionId, MultimediaForEnum place)
    {
        var (question, version) = await FindAsync(questionId);
        var file = SubmissionCheck.FilesOf(question).FirstOrDefault(f => f.For == place) ?? throw new AgentRefusedException("У вопроса нет такого файла");
        if (QuestionMedia.KindOf(file.Name) != MediaType.Image) throw new AgentRefusedException("Это не картинка: видео и звук посмотрит человек");
        if (botMedia.Store is not { } store || file.MultimediaId.Length == 0) throw new AgentRefusedException("Файла нет в хранилище бота");
        byte[] picture;
        try
        {
            picture = await Task.Run(async () => PictureCopy.Small(await store.FetchAsync(file.MultimediaId, file.For, file.Name) ?? throw new FileNotFoundException(), PictureSide));
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            throw new AgentRefusedException("Картинка не читается: её посмотрит человек");
        }
        return await ui.RunAsync(() =>
        {
            _seen.Add((version, place));
            return Task.FromResult(picture);
        });
    }

    public async Task<AgentAdviceTaken> AdviseAsync(Guid questionId, string version, AdviceVerdict verdict, string? note, string? forReviewer, AgentCorrection? correction, IReadOnlyList<AgentClaim> claims)
    {
        if (!Enum.IsDefined(verdict) || claims.Any(c => c == null || !Enum.IsDefined(c.Kind) || !Enum.IsDefined(c.Result))) throw new AgentRefusedException("Такого итога нет");
        var (question, versionNow) = await FindAsync(questionId);
        if (!SubmissionCheck.IsOpen(question)) throw new AgentRefusedException("Этот вопрос человек уже отметил");
        if (versionNow != version) throw new AgentRefusedException("Вопрос с тех пор изменился: прочитайте тему ещё раз");

        var now = SubmissionCheck.NowOf(question);
        var corrected = correction == null ? now : new Correction(correction.Type ?? now.Type, (QuestionDifficulty?)correction.Level ?? now.Level, correction.Text?.Trim() ?? now.Text, correction.Answer?.Trim() ?? now.Answer);
        var problems = corrected == now ? [] : QuestionCheck.ProblemsOf(TopicDifficulty.Round, corrected.Type, corrected.Level, corrected.Text, corrected.Answer).Select(p => $"исправленный вопрос: {p}").ToList();
        var said = claims.Select(c => new Claim(c.Kind, c.Text ?? "", c.Result, (c.Sources ?? []).Select(s => new ClaimSource(s.Url ?? "", s.Quote ?? "")).ToList())).ToList();
        var isUnseen = await ui.RunAsync(() => Task.FromResult(SubmissionCheck.FilesOf(question).Any(f => !_seen.Contains((version, f.For)))));
        problems.AddRange(AdviceRules.ProblemsOf(verdict, note, forReviewer, said, isUnseen));
        if (note?.Trim().Length > MaxNote || forReviewer?.Trim().Length > MaxNote) problems.Add($"замечание длиннее {MaxNote} символов");
        if (problems.Count > 0) throw new AgentRefusedException(string.Join("; ", problems));

        var (settled, found) = AdviceRules.Settle(verdict, await sources.CheckAsync(said));
        return await ui.RunAsync(() =>
        {
            advices.Put(new Advice(questionId, version, settled, note?.Trim() ?? "", forReviewer?.Trim() ?? "", corrected == now ? null : corrected, found, DateTime.Now));
            return Task.FromResult(new AgentAdviceTaken(settled, found));
        });
    }

    public async Task<IReadOnlyList<ClaimSource>> TryAsync(IReadOnlyList<AgentSource> tried)
    {
        if (tried.Count is 0 or > MaxTried || tried.Any(s => s == null || AdviceRules.SiteOf(s.Url) == null)) throw new AgentRefusedException($"От 1 до {MaxTried} источников, полный адрес https");
        return (await sources.CheckAsync([new Claim(ClaimKind.Fact, "", ClaimResult.Unclear, tried.Select(s => new ClaimSource(s.Url, s.Quote ?? "")).ToList())]))[0].Sources;
    }

    private const int MaxTried = 8;

    /// <summary>What the bot keeps of a note.</summary>
    private const int MaxNote = 1000;

    private void Check()
    {
        if (!reader.IsConfigured) throw new AgentRefusedException("Этот компьютер не знает, где бот");
    }

    /// <summary>A message for the user of the program is one for the agent too.</summary>
    private static async Task<T> SaidAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (BankRuleException e)
        {
            throw new AgentRefusedException(e.Message);
        }
    }

    private async Task<(IReadOnlyList<BotTopic> Topics, IReadOnlyDictionary<Guid, string> Versions)> WaitingAsync()
    {
        Check();
        var reading = await SaidAsync(() => reader.ReadAsync(null));
        return (reading.Topics.Where(t => SubmissionCheck.IsWaiting(t.State)).ToList(), reading.Versions);
    }

    private async Task<(BotQuestion Question, string Version)> FindAsync(Guid questionId)
    {
        var (topics, versions) = await WaitingAsync();
        return topics.SelectMany(t => t.Questions).FirstOrDefault(q => q.Id == questionId) is { } question ? (question, versions[questionId])
            : throw new AgentRefusedException("Этого вопроса нет среди тех, что ждут проверки");
    }
}
