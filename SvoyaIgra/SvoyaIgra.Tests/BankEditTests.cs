using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>Changes of the bank by hand, and what the games say about its questions.</summary>
public abstract class BankEditTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    private async Task<BankQuestionDto> QuestionAsync(int id) => (await Dal.Bank.GetBankAsync()).SelectMany(t => t.Questions).Single(q => q.Id == id);

    private static UpdateQuestionRequestDto Edit(BankQuestionDto q) => new()
    {
        Id = q.Id, TopicId = q.TopicId, AuthorId = q.AuthorId, Type = q.Type, Difficulty = q.Difficulty, Text = q.Text, Answer = q.Answer,
    };

    /// <summary>A board of its own rows: round 1, topic 0 has the levels of the topic.</summary>
    private async Task<Guid> GameAsync(string? name, params (int TopicId, int QuestionId)[] cells)
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", name);
        await using var ctx = Db.CreateContext();
        var row = 0;
        foreach (var (topicId, questionId) in cells)
            ctx.Add(new GameSessionCell { SessionId = id, Round = 1, TopicOrder = row++, Level = 1, TopicId = topicId, QuestionId = questionId });
        await ctx.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task A_question_is_changed_and_keeps_its_media()
    {
        var topic = await Seed.RoundTopicAsync("A", levels: [1]);
        var other = await Seed.EmptyRoundTopicAsync("B");
        var author = await Seed.AuthorAsync("Second");
        var before = (await Dal.Bank.GetBankAsync()).Single(t => t.Id == topic).Questions[0];
        await Dal.Questions.SetQuestionMultimediaIdAsync(before.Id, "abcdef01-0000-0000-0000-000000000001");

        await Dal.Questions.UpdateQuestionAsync(new UpdateQuestionRequestDto
        {
            Id = before.Id, TopicId = other, AuthorId = author, Type = QuestionType.Picture, Difficulty = QuestionDifficulty.Level4, Text = " New ", Answer = " Answer ",
        });

        Assert.Equal(new BankQuestionDto(before.Id, other, QuestionType.Picture, QuestionDifficulty.Level4, "New", "Answer", author, "Second",
            "abcdef01-0000-0000-0000-000000000001"), await QuestionAsync(before.Id));
    }

    [Fact]
    public async Task A_change_that_cannot_be_played_is_refused()
    {
        await Seed.RoundTopicAsync("A", levels: [1]);
        var q = (await Dal.Bank.GetBankAsync())[0].Questions[0];

        var empty = Edit(q);
        empty.Text = " ";
        Assert.Contains("нет вопроса", (await Assert.ThrowsAsync<BankRuleException>(() => Dal.Questions.UpdateQuestionAsync(empty))).Message);
        var level = Edit(q);
        level.Difficulty = QuestionDifficulty.LevelFinal;
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Questions.UpdateQuestionAsync(level));
        var gone = Edit(q);
        gone.Id = int.MaxValue;
        Assert.Null(await Dal.Questions.UpdateQuestionAsync(gone));

        Assert.Equal(q, await QuestionAsync(q.Id));
    }

    [Fact]
    public async Task A_new_topic_comes_with_its_first_question_and_only_once()
    {
        var author = await Seed.AuthorAsync("Me");
        CreateQuestionRequestDto New(string text, string topic) => new()
        {
            NewTopic = new NewTopicDto(topic, "ru", TopicDifficulty.Round, TopicRounds.SecondOrThird), AuthorId = author, Type = QuestionType.Text,
            Difficulty = QuestionDifficulty.Level1, Text = text, Answer = "A", MultimediaId = "abcdef01-0000-0000-0000-000000000001",
        };

        var first = await Dal.Questions.CreateQuestionAsync(New("1", " Гиннесс "));
        var second = await Dal.Questions.CreateQuestionAsync(New("2", "гиннесс")); // the case does not make it another one

        var topic = Assert.Single(await Dal.Bank.GetBankAsync());
        Assert.Equal(("Гиннесс", "ru", TopicDifficulty.Round, TopicRounds.SecondOrThird), (topic.Name, topic.Lang, topic.Difficulty, topic.Rounds));
        Assert.Equal((topic.Id, topic.Id), (first!.TopicId, second!.TopicId));
        Assert.Equal(["abcdef01-0000-0000-0000-000000000001", "abcdef01-0000-0000-0000-000000000001"], topic.Questions.Select(q => q.MultimediaId));

        // Another language or kind is another topic.
        var other = New("3", "Гиннесс");
        other.NewTopic = other.NewTopic! with { Lang = "en" };
        Assert.NotEqual(topic.Id, (await Dal.Questions.CreateQuestionAsync(other))!.TopicId);
    }

    [Fact]
    public async Task Without_its_question_there_is_no_new_topic()
    {
        var author = await Seed.AuthorAsync("Me");
        CreateQuestionRequestDto New(NewTopicDto topic, int by) => new()
        {
            NewTopic = topic, AuthorId = by, Type = QuestionType.Text, Difficulty = QuestionDifficulty.Level1, Text = "1", Answer = "A", MultimediaId = MultimediaIds.Empty,
        };

        await Assert.ThrowsAsync<DbUpdateException>(() => Dal.Questions.CreateQuestionAsync(New(new NewTopicDto("T", "ru", TopicDifficulty.Round), int.MaxValue)));
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Questions.CreateQuestionAsync(New(new NewTopicDto(" ", "ru", TopicDifficulty.Round), author)));
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Questions.CreateQuestionAsync(New(new NewTopicDto(new string('x', 51), "ru", TopicDifficulty.Round), author)));
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Questions.CreateQuestionAsync(New(new NewTopicDto("T", "ru", TopicDifficulty.Final, TopicRounds.First), author)));

        Assert.Empty(await Dal.Bank.GetBankAsync());
    }

    [Fact]
    public async Task A_question_goes_into_a_new_topic_with_other_files()
    {
        await Seed.RoundTopicAsync("A", levels: [1]);
        var q = (await Dal.Bank.GetBankAsync())[0].Questions[0];
        var change = Edit(q);
        (change.NewTopic, change.MultimediaId) = (new NewTopicDto("B", "ru", TopicDifficulty.Round), "abcdef01-0000-0000-0000-000000000002");

        var stored = await Dal.Questions.UpdateQuestionAsync(change);

        Assert.Equal(q with { TopicId = stored!.TopicId, MultimediaId = "abcdef01-0000-0000-0000-000000000002" }, await QuestionAsync(q.Id));
        Assert.Equal(["A", "B"], (await Dal.Bank.GetBankAsync()).Select(t => t.Name));
    }

    [Fact]
    public async Task A_question_is_deleted()
    {
        await Seed.RoundTopicAsync("A", levels: [1, 2]);
        var q = (await Dal.Bank.GetBankAsync())[0].Questions[0];

        Assert.Equal(q.Id, (await Dal.Questions.DeleteQuestionAsync(q.Id))?.Id);
        Assert.Null(await Dal.Questions.DeleteQuestionAsync(q.Id));

        Assert.Single((await Dal.Bank.GetBankAsync())[0].Questions);
    }

    [Fact]
    public async Task A_topic_is_changed_but_not_into_another_one()
    {
        var id = await Seed.RoundTopicAsync("Кино");
        await Seed.RoundTopicAsync("Музыка");
        await Seed.RoundTopicAsync("Cinema", "en");

        await Dal.Topics.UpdateTopicAsync(id, " Фильмы ", "ru", TopicRounds.SecondOrThird);
        await Dal.Topics.UpdateTopicAsync(id, "фильмы", "ru", TopicRounds.SecondOrThird); // its own name in another case

        var topic = (await Dal.Bank.GetBankAsync()).Single(t => t.Id == id);
        Assert.Equal(("фильмы", TopicRounds.SecondOrThird), (topic.Name, topic.Rounds));
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.UpdateTopicAsync(id, "МУЗЫКА", "ru", TopicRounds.Any));
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.UpdateTopicAsync(id, "Cinema", "en", TopicRounds.Any));
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.UpdateTopicAsync(id, " ", "ru", TopicRounds.Any));
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.UpdateTopicAsync(id, new string('я', 51), "ru", TopicRounds.Any));
    }

    [Fact]
    public async Task Only_an_empty_topic_no_open_game_has_is_deleted()
    {
        var full = await Seed.RoundTopicAsync("Full", levels: [1]);
        var empty = await Seed.EmptyRoundTopicAsync("Empty");
        var onBoard = await Seed.EmptyRoundTopicAsync("On a board");
        await GameAsync("Пятница", (onBoard, 0));

        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.DeleteTopicAsync(full));
        Assert.Contains("Пятница", (await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.DeleteTopicAsync(onBoard))).Message);
        await Dal.Topics.DeleteTopicAsync(empty);

        Assert.Equal([full, onBoard], (await Dal.Bank.GetBankAsync()).Select(t => t.Id).Order());
    }

    [Fact]
    public async Task Merged_topics_are_one_also_on_the_boards()
    {
        var from = await Seed.RoundTopicAsync("Фильмы", levels: [1, 2]);
        var into = await Seed.RoundTopicAsync("Кино", levels: [1]);
        var question = (await Dal.Bank.GetBankAsync()).Single(t => t.Id == from).Questions[0].Id;
        var game = await GameAsync("Пятница", (from, question));

        await Dal.Topics.MergeTopicsAsync(from, into);

        var topic = Assert.Single(await Dal.Bank.GetBankAsync());
        Assert.Equal((into, 3), (topic.Id, topic.Questions.Count));
        Assert.Equal("Кино", (await Dal.Setup.GetBoardAsync(game)).Single(c => c.Question?.Id == question).TopicName);
    }

    [Fact]
    public async Task Topics_that_do_not_fit_together_are_not_merged()
    {
        var round = await Seed.RoundTopicAsync("A", levels: [1]);
        var second = await Seed.RoundTopicAsync("B", levels: [1]);
        var bank = await Dal.Bank.GetBankAsync();
        await GameAsync("Пятница", (round, bank[0].Questions[0].Id), (second, bank[1].Questions[0].Id));

        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.MergeTopicsAsync(round, round));
        foreach (var other in new[] { await Seed.RoundTopicAsync("C", "en"), await Seed.FinalTopicAsync("D") })
            await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.MergeTopicsAsync(round, other));
        Assert.Contains("Пятница", (await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.MergeTopicsAsync(round, second))).Message);

        Assert.Equal(4, (await Dal.Bank.GetBankAsync()).Count);
    }

    [Fact]
    public async Task An_author_is_renamed_and_an_empty_one_deleted_with_the_link_of_its_person()
    {
        await Seed.RoundTopicAsync("A"); // by the seed author
        var empty = await Seed.AuthorAsync("Иван");
        await Seed.PersonAsync("Иван", empty);
        var writes = (await Dal.Authors.GetAllAuthorsAsync()).Single(a => a.Id != empty);

        await Dal.Authors.UpdateAuthorAsync(writes.Id, " Kuanysh ");
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Authors.UpdateAuthorAsync(empty, "KUANYSH"));
        await Assert.ThrowsAsync<BankRuleException>(() => Dal.Authors.DeleteAuthorAsync(writes.Id));
        await Dal.Authors.DeleteAuthorAsync(empty);

        Assert.Equal("Kuanysh", Assert.Single(await Dal.Authors.GetAllAuthorsAsync()).Name);
        Assert.Null(Assert.Single(await Dal.Setup.GetPeopleAsync()).AuthorId);
    }

    [Fact]
    public async Task The_games_say_who_heard_a_question_and_what_was_patched()
    {
        var topic = await Seed.RoundTopicAsync("A", levels: [1, 2]);
        var questions = (await Dal.Bank.GetBankAsync())[0].Questions;
        var (host, player) = (await Seed.PersonAsync("Ведущий"), await Seed.PersonAsync("Игрок"));
        var played = await GameAsync("Пятница", (topic, questions[0].Id), (topic, questions[1].Id));
        await Dal.Setup.SetHostAsync(played, host);
        await Dal.Setup.SetTeamMembersAsync(played, 0, [player]);
        await Dal.Setup.SetOverrideAsync(played, new CellKey(1, 0, 1), "Patched", null);
        await Dal.Setup.MarkStartedAsync(played);
        await Dal.Setup.MarkPlayedAsync(played, new CellKey(1, 0, 1));
        await Dal.Setup.AddNoteAsync(played, "Опечатка", new CellKey(1, 0, 1), questions[0].Id);
        await Dal.Setup.MarkFinishedAsync(played);
        var prepared = await GameAsync(null, (topic, questions[0].Id));

        var games = await Dal.Bank.GetGamesAsync();

        var finished = games.Games.Single(g => g.Id == played);
        Assert.Equal(("Пятница", true), (finished.Name, finished.IsFinished));
        Assert.Equal(["Ведущий", "Игрок"], finished.People.Select(p => p.Name));
        Assert.Equal((false, false), (games.Games.Single(g => g.Id == prepared).IsFinished, string.IsNullOrEmpty(games.Games.Single(g => g.Id == prepared).Name)));
        var uses = games.Uses.Where(u => u.GameId == played).OrderBy(u => u.QuestionId).ToList();
        Assert.Equal([(questions[0].Id, true, "Patched", null), (questions[1].Id, false, null, null)],
            uses.Select(u => (u.QuestionId, u.PlayedAt != null, u.TextPatch, u.AnswerPatch)));
        Assert.Equal((questions[0].Id, "Опечатка"), (Assert.Single(games.Notes).QuestionId, games.Notes[0].Text)); // not the automatic one of the patch
    }

    [Fact]
    public async Task A_patch_nobody_needs_is_remembered_with_its_game()
    {
        var topic = await Seed.RoundTopicAsync("A", levels: [1]);
        var question = (await Dal.Bank.GetBankAsync())[0].Questions[0].Id;
        var (one, two) = (await GameAsync("1", (topic, question)), await GameAsync("2", (topic, question)));
        foreach (var game in new[] { one, two }) await Dal.Setup.SetOverrideAsync(game, new CellKey(1, 0, 1), "Patched", null);

        await Dal.Bank.DismissPatchAsync(one, question);
        await Dal.Bank.DismissPatchAsync(one, question); // twice is once

        var games = await Dal.Bank.GetGamesAsync();
        Assert.Equal([(one, true), (two, false)], games.Uses.Select(u => (u.GameId, u.IsPatchDismissed)).OrderByDescending(u => u.IsPatchDismissed));
        Assert.Empty(games.Notes); // it is none of the host's
        Assert.Single((await Dal.Setup.GetNotesAsync(one)), n => n.Kind == NoteKind.Bank);
    }

    [Fact]
    public async Task A_game_says_which_topics_are_on_its_board_and_which_players_write_questions()
    {
        var topic = await Seed.RoundTopicAsync("A", levels: [1]);
        var question = (await Dal.Bank.GetBankAsync())[0].Questions[0].Id;
        var author = await Seed.AuthorAsync("Пишет");
        var (host, player) = (await Seed.PersonAsync("Ведущий"), await Seed.PersonAsync("Пишет", author));
        var game = await GameAsync("1", (topic, question));
        await Dal.Setup.SetHostAsync(game, host);
        await Dal.Setup.SetTeamMembersAsync(game, 0, [player]);

        var found = Assert.Single((await Dal.Bank.GetGamesAsync()).Games);

        Assert.Equal([topic], found.TopicIds!);
        Assert.Equal([author], found.PlayerAuthorIds!); // the host may know the questions
    }

    [Fact]
    public async Task An_update_alone_creates_no_author()
    {
        await Seed.RoundTopicAsync("Known", levels: [1]);
        var known = (await Dal.Bank.GetBankAsync())[0].Questions[0];

        await Dal.Bank.ImportAsync(new BankImport("", "ru", [new(known.TopicId, "Known", TopicDifficulty.Round, [new(QuestionType.Text, QuestionDifficulty.Level1, "Better", "A", null, known.Id)])]));

        Assert.Single(await Dal.Authors.GetAllAuthorsAsync());
    }

    [Fact]
    public async Task A_game_says_whether_it_runs_or_is_away()
    {
        var topic = await Seed.RoundTopicAsync("A", levels: [1]);
        var question = (await Dal.Bank.GetBankAsync())[0].Questions[0].Id;
        var (prepared, running, away) = (await GameAsync("P", (topic, question)), await GameAsync("R", (topic, question)), await GameAsync("W", (topic, question)));
        await Dal.Setup.MarkStartedAsync(running);
        await Seed.AwayAsync(away, Guid.NewGuid());

        var games = (await Dal.Bank.GetGamesAsync()).Games.ToDictionary(g => g.Id);

        Assert.Equal([(false, false), (true, false), (false, true)], new[] { prepared, running, away }.Select(id => (games[id].IsStarted, games[id].IsAway)));
    }

    [Theory]
    [InlineData("Smoke", false)]
    [InlineData("Smoke away 0028", false)]
    [InlineData("Smokey night", true)]
    [InlineData("Рождество 2026", true)]
    public async Task Games_of_the_automatic_run_nobody_played_do_not_count(string name, bool counts)
    {
        var (a, b) = (await Seed.RoundTopicAsync("A", levels: [1]), await Seed.RoundTopicAsync("B", levels: [1]));
        var bank = await Dal.Bank.GetBankAsync();
        await GameAsync(name, (a, bank[0].Questions[0].Id), (b, bank[1].Questions[0].Id));

        var games = await Dal.Bank.GetGamesAsync();

        Assert.Equal((counts, counts), (games.Games.Count == 1, games.Uses.Count == 2));
        if (counts) await Assert.ThrowsAsync<BankRuleException>(() => Dal.Topics.MergeTopicsAsync(a, b));
        else await Dal.Topics.MergeTopicsAsync(a, b);
    }

    [Fact]
    public async Task An_import_brings_the_rounds_of_a_new_topic_and_updates_a_question()
    {
        await Seed.RoundTopicAsync("Known", levels: [1]);
        var known = (await Dal.Bank.GetBankAsync())[0].Questions[0];

        var result = await Dal.Bank.ImportAsync(new BankImport("Other", "ru",
        [
            new(known.TopicId, "Known", TopicDifficulty.Round, [new(QuestionType.Text, QuestionDifficulty.Level3, "Better", "A2", null, known.Id)], TopicRounds.Third),
            new(null, "Fresh", TopicDifficulty.Round, [new(QuestionType.Text, QuestionDifficulty.Level1, "Q", "A", null)], TopicRounds.FirstOrSecond),
        ]));

        Assert.Equal((1, 1, 1), (result.Added, result.Updated, result.TopicsCreated));
        var bank = await Dal.Bank.GetBankAsync();
        Assert.Equal([TopicRounds.FirstOrSecond, TopicRounds.Any], bank.Select(t => t.Rounds));
        Assert.Equal(known with { Text = "Better", Answer = "A2", Difficulty = QuestionDifficulty.Level3 }, Assert.Single(bank[1].Questions)); // its author stays
    }
}

public sealed class BankEditTests_SqlServer(SqlServerTestDatabase db) : BankEditTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class BankEditTests_PostgreSql(PostgreSqlTestDatabase db) : BankEditTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
