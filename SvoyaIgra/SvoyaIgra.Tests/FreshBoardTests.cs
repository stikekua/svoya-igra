using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>A board from what its players have not heard.</summary>
public abstract class FreshBoardTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    private static readonly int[] Nobody = [];

    /// <summary>A game with these people in its teams, a person each.</summary>
    private async Task<Guid> GameAsync(string name, int? host, params int[] players)
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", name);
        await Dal.Setup.SetTeamCountAsync(id, Math.Max(2, players.Length));
        if (host != null) await Dal.Setup.SetHostAsync(id, host);
        for (var i = 0; i < players.Length; i++) await Dal.Setup.SetTeamMembersAsync(id, i, [players[i]]);
        return id;
    }

    /// <summary>These topics were on its board, and all their questions, or those of some levels, were opened.</summary>
    private async Task PlayAsync(Guid game, DateTime at, IEnumerable<int> topics, params int[] levels)
    {
        await using var ctx = Db.CreateContext();
        var (row, all) = (0, levels.Length == 0);
        foreach (var topic in topics)
        {
            foreach (var q in (await ctx.Set<Question>().Where(q => q.TopicId == topic).ToListAsync()).DistinctBy(q => q.Difficulty))
                ctx.Add(new GameSessionCell
                {
                    SessionId = game, Round = (int)q.Difficulty == 6 ? 4 : row / 6 + 1, TopicOrder = row % 6, Level = (int)q.Difficulty, TopicId = topic, QuestionId = q.Id,
                    PlayedAt = all || levels.Contains((int)q.Difficulty) ? at : null,
                });
            row++;
        }
        (await ctx.Set<GameSession>().SingleAsync(s => s.Id == game)).StartedAt = at;
        await ctx.SaveChangesAsync();
    }

    private static DateTime Day(int year) => new(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task The_board_has_only_what_these_players_have_not_heard()
    {
        var (anna, boris, host) = (await Seed.PersonAsync("Анна"), await Seed.PersonAsync("Борис"), await Seed.PersonAsync("Ведущий"));
        var topics = await Seed.RoundTopicsAsync(40);
        var finals = new List<int>();
        for (var i = 0; i < 6; i++) finals.Add(await Seed.FinalTopicAsync($"F{i}"));
        await PlayAsync(await GameAsync("Старая", host, anna), Day(2025), topics.Take(18));
        await PlayAsync(await GameAsync("Финал", host, anna), Day(2025), finals.Take(3));
        await PlayAsync(await GameAsync("Чужая", null, host), Day(2025), topics.Skip(18).Take(4)); // the host of today played there
        await PlayAsync(await GameAsync("Smoke 1", null, boris), Day(2025), topics.Skip(22).Take(18)); // no real game

        var game = await GameAsync("Новая", host, anna, boris);
        var stock = await Dal.Fresh.GetStockAsync(game, Nobody);
        Assert.Equal((22, 40, 18, 18), (stock.RoundFresh, stock.RoundAll, stock.Rows, stock.RowsNeeded));
        Assert.Equal((3, 6, 3), (stock.FinalFresh, stock.FinalAll, stock.FinalNeeded));
        Assert.Equal((22 * 5 + 3, 40 * 5 + 6), (stock.Questions, stock.QuestionsAll));
        Assert.Equal([("Анна", 40), ("Борис", 22)], stock.People.Select(p => (p.Name, p.RoundFresh)));

        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);

        var board = await Dal.Setup.GetBoardAsync(game);
        Assert.Equal((90, 3), (board.Count(c => !c.Key.IsFinal), board.Count(c => c.Key.IsFinal)));
        Assert.All(board, c => Assert.NotNull(c.Question));
        Assert.Empty(board.Select(c => c.TopicId).Intersect(topics.Take(18).Concat(finals.Take(3))));
        Assert.Empty(await Dal.Fresh.GetHeardAsync(game, Nobody));
        Assert.DoesNotContain(await Dal.Setup.CheckAsync(game), p => p.IsError);

        // The other way round: who hosted then and plays now has heard it all.
        var other = await GameAsync("С бывшим ведущим", null, host, boris);
        Assert.Equal(18, (await Dal.Fresh.GetStockAsync(other, Nobody)).RoundFresh);
    }

    [Fact]
    public async Task Where_a_price_has_another_question_the_topic_is_still_fresh_with_that_one()
    {
        var anna = await Seed.PersonAsync("Анна");
        var author = await Seed.AuthorAsync("Второй");
        var topic = await Seed.RoundTopicAsync("Кино");
        await PlayAsync(await GameAsync("Старая", null, anna), Day(2025), [topic], levels: [2]); // only the 200 was opened
        var game = await GameAsync("Новая", null, anna);
        Assert.Equal(0, (await Dal.Fresh.GetStockAsync(game, Nobody)).RoundFresh);

        var second = await Seed.QuestionAsync(topic, 2, author, "Другой за 200");
        Assert.Equal(1, (await Dal.Fresh.GetStockAsync(game, Nobody)).RoundFresh);
        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);

        Assert.Equal(second, (await Dal.Setup.GetBoardAsync(game)).Single(c => c.Key.Level == 2).Question!.Id);
        Assert.Equal([false, true], (await Dal.Fresh.GetQuestionOptionsAsync(game, new CellKey(1, 0, 2), Nobody)).Select(q => q.Heard.Count > 0));
    }

    [Fact]
    public async Task Topics_of_players_and_of_unwanted_authors_are_left_out()
    {
        var (writer, tests) = (await Seed.AuthorAsync("Анна"), await Seed.AuthorAsync("Test"));
        var anna = await Seed.PersonAsync("Анна", writer);
        await Seed.RoundTopicByAsync("Её тема", writer);
        var test = await Seed.RoundTopicByAsync("Тема1", tests);
        var good = await Seed.RoundTopicAsync("Море");
        var game = await GameAsync("Новая", null, anna);

        await Dal.Fresh.FillAsync(game, FreshFill.New, [tests]);

        Assert.Equal([good], (await Dal.Setup.GetBoardAsync(game)).Select(c => c.TopicId).Distinct());
        Assert.Equal((1, 1, 5, 5), await Dal.Fresh.GetStockAsync(game, [tests]) is var s ? (s.RoundFresh, s.RoundAll, s.Questions, s.QuestionsAll) : default);
        Assert.Equal(2, (await Dal.Fresh.GetStockAsync(game, Nobody)).RoundFresh);

        // By hand it can be had, and is marked.
        Assert.Equal([(test, true)], (await Dal.Fresh.GetTopicOptionsAsync(game, 1, 1, [tests])).Select(t => (t.TopicId, t.IsUnwanted)));
        await Dal.Fresh.ReplaceTopicAsync(game, 1, 1, test, [tests]);
        Assert.Equal(5, (await Dal.Fresh.GetHeardAsync(game, [tests])).Count(c => c.IsUnwanted));
    }

    [Fact]
    public async Task What_is_missing_stays_empty_until_the_user_wants_it_filled()
    {
        var (anna, boris) = (await Seed.PersonAsync("Анна"), await Seed.PersonAsync("Борис"));
        var topics = await Seed.RoundTopicsAsync(20);
        await PlayAsync(await GameAsync("Оба", null, anna, boris), Day(2022), topics.Take(5));
        await PlayAsync(await GameAsync("Анна недавно", null, anna), Day(2025), topics.Skip(5).Take(5));
        await PlayAsync(await GameAsync("Анна давно", null, anna), Day(2023), topics.Skip(10).Take(6));
        var game = await GameAsync("Новая", null, anna, boris);

        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);
        var fresh = (await Dal.Setup.GetBoardAsync(game)).Select(c => c.TopicId).Distinct().ToList();
        Assert.Equal(topics.Skip(16).Order(), fresh.Order());

        await Dal.Fresh.FillAsync(game, FreshFill.EmptyWithHeard, Nobody);
        var full = (await Dal.Setup.GetBoardAsync(game)).Select(c => c.TopicId).Distinct().ToList();
        Assert.Equal(18, full.Count);
        Assert.Subset(full.ToHashSet(), fresh.ToHashSet());
        Assert.Subset(full.ToHashSet(), topics.Skip(5).Take(11).ToHashSet()); // those one of them heard, before those both did
        var heard = await Dal.Fresh.GetHeardAsync(game, Nobody);
        Assert.Equal(14 * 5, heard.Count);
        Assert.Contains(heard, h => h.Heard.Single() is { People: ["Анна", "Борис"] } game1 && game1.At.Year == 2022);
    }

    [Fact]
    public async Task What_new_players_have_heard_is_replaced_and_the_rest_stays()
    {
        var (anna, boris) = (await Seed.PersonAsync("Анна"), await Seed.PersonAsync("Борис"));
        var author = await Seed.AuthorAsync("Второй");
        var topics = await Seed.RoundTopicsAsync(20);
        var game = await GameAsync("Новая", null, anna);
        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);
        var before = await Dal.Setup.GetBoardAsync(game);
        var (whole, partly, alone) = (before.Single(c => c.Key == new CellKey(1, 0, 1)), before.Single(c => c.Key == new CellKey(1, 1, 3)), before.Single(c => c.Key == new CellKey(2, 0, 1)));
        var second = await Seed.QuestionAsync(partly.TopicId, 3, author, "Другой за 300");
        // Boris comes in; he has heard two topics and one question of a third.
        await PlayAsync(await GameAsync("Борис", null, boris), Day(2025), [whole.TopicId, alone.TopicId]);
        await PlayAsync(await GameAsync("Борис 2", null, boris), Day(2025), [partly.TopicId], levels: [3]);
        await Dal.Setup.SetTeamMembersAsync(game, 1, [boris]);
        Assert.Equal(11, (await Dal.Fresh.GetHeardAsync(game, Nobody)).Count);

        await Dal.Fresh.FillAsync(game, FreshFill.Heard, Nobody);

        var after = await Dal.Setup.GetBoardAsync(game);
        Assert.Equal(second, after.Single(c => c.Key == partly.Key).Question!.Id); // the topic stays, with its other question
        Assert.Equal(topics.Except(before.Select(c => c.TopicId)).Order(), new[] { after.Single(c => c.Key == whole.Key).TopicId, after.Single(c => c.Key == alone.Key).TopicId }.Order());
        Assert.Empty(await Dal.Fresh.GetHeardAsync(game, Nobody));
        Assert.Equal(before.Where(c => c.Key.Round == 3).Select(c => c.Question!.Id), after.Where(c => c.Key.Round == 3).Select(c => c.Question!.Id));

        // Without another topic a heard one stays rather than leave a hole.
        await PlayAsync(await GameAsync("Борис 3", null, boris), Day(2025), [after.Single(c => c.Key == whole.Key).TopicId]);
        await Dal.Fresh.FillAsync(game, FreshFill.Heard, Nobody);
        Assert.Equal(90, (await Dal.Setup.GetBoardAsync(game)).Count(c => c.Question != null && !c.Key.IsFinal));
    }

    [Fact]
    public async Task Specials_stay_when_their_row_gets_another_topic()
    {
        var (anna, boris) = (await Seed.PersonAsync("Анна"), await Seed.PersonAsync("Борис"));
        await Seed.RoundTopicsAsync(22);
        var game = await GameAsync("Новая", null, anna);
        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);
        await Dal.Setup.SetSpecialAsync(game, new CellKey(1, 0, 3), SpecialKind.Auction);
        await Dal.Setup.SetSpecialAsync(game, new CellKey(1, 0, 4), SpecialKind.Cat, (await Dal.Fresh.GetCatQuestionAsync(game, Nobody))!.Id, 200);
        var before = await Dal.Setup.GetBoardAsync(game);
        await PlayAsync(await GameAsync("Борис", null, boris), Day(2025), [before.Single(c => c.Key == new CellKey(1, 0, 1)).TopicId], levels: [1, 3]);
        await Dal.Setup.SetTeamMembersAsync(game, 1, [boris]);

        await Dal.Fresh.FillAsync(game, FreshFill.Heard, Nobody);

        var (was, now) = (before.Where(c => c.Key is { Round: 1, TopicOrder: 0 }).ToList(), (await Dal.Setup.GetBoardAsync(game)).Where(c => c.Key is { Round: 1, TopicOrder: 0 }).ToList());
        Assert.NotEqual(was[0].TopicId, now[0].TopicId);
        Assert.Equal(was.Select(c => (c.Special, c.CatPrice)), now.Select(c => (c.Special, c.CatPrice)));
        Assert.Equal(was[3].Question!.Id, now[3].Question!.Id); // the Cat was not heard
        Assert.DoesNotContain(await Dal.Setup.CheckAsync(game), p => p.IsError && p.Kind != SetupProblemKind.NoFinal);
    }

    [Fact]
    public async Task A_topic_by_somebody_who_comes_in_is_replaced()
    {
        var writer = await Seed.AuthorAsync("Автор");
        var (anna, author) = (await Seed.PersonAsync("Анна"), await Seed.PersonAsync("Автор", writer));
        await Seed.RoundTopicsAsync(17);
        var own = await Seed.RoundTopicByAsync("Его тема", writer);
        var game = await GameAsync("Новая", null, anna);
        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);
        await Dal.Setup.SetTeamMembersAsync(game, 1, [author]);
        var other = await Seed.RoundTopicAsync("Другая");

        await Dal.Fresh.FillAsync(game, FreshFill.Heard, Nobody);

        var topics = (await Dal.Setup.GetBoardAsync(game)).Select(c => c.TopicId).Distinct().ToList();
        Assert.Contains(other, topics);
        Assert.DoesNotContain(own, topics);
    }

    [Fact]
    public async Task A_question_deleted_from_the_bank_leaves_a_cell_to_fill()
    {
        var anna = await Seed.PersonAsync("Анна");
        var author = await Seed.AuthorAsync("Второй");
        await Seed.RoundTopicsAsync(20);
        var game = await GameAsync("Новая", null, anna);
        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);
        await Dal.Setup.SetSpecialAsync(game, new CellKey(2, 1, 1), SpecialKind.Cat, (await Dal.Fresh.GetCatQuestionAsync(game, Nobody))!.Id, 200);
        var board = await Dal.Setup.GetBoardAsync(game);
        var (regular, cat) = (board.Single(c => c.Key == new CellKey(1, 0, 2)), board.Single(c => c.Key == new CellKey(2, 1, 1)));
        var second = await Seed.QuestionAsync(regular.TopicId, 2, author, "Другой за 200");
        await Dal.Questions.DeleteQuestionAsync(regular.Question!.Id);
        await Dal.Questions.DeleteQuestionAsync(cat.Question!.Id);

        await Dal.Fresh.FillAsync(game, FreshFill.Empty, Nobody);

        var after = await Dal.Setup.GetBoardAsync(game);
        Assert.Equal(second, after.Single(c => c.Key == regular.Key).Question!.Id);
        Assert.Equal((SpecialKind.Cat, 200, true), after.Single(c => c.Key == cat.Key) is var now ? (now.Special, now.CatPrice!.Value, now.Question != null) : default);
        Assert.DoesNotContain(await Dal.Setup.CheckAsync(game), p => p is { IsError: true, Kind: SetupProblemKind.DeletedQuestion or SetupProblemKind.EmptyCell });
    }

    [Fact]
    public async Task A_game_past_midnight_is_told_once()
    {
        var anna = await Seed.PersonAsync("Анна");
        var topic = await Seed.RoundTopicAsync("Кино");
        var old = await GameAsync("Новогодняя", null, anna);
        await PlayAsync(old, new DateTime(2025, 12, 31, 23, 30, 0, DateTimeKind.Utc), [topic]);
        await Dal.Setup.GetBoardAsync(old);
        await using (var ctx = Db.CreateContext())
        {
            foreach (var cell in await ctx.Set<GameSessionCell>().Where(c => c.SessionId == old && c.Level > 2).ToListAsync()) cell.PlayedAt = new DateTime(2026, 1, 1, 0, 30, 0, DateTimeKind.Utc);
            await ctx.SaveChangesAsync();
        }

        var heard = Assert.Single(await Dal.Fresh.GetTopicOptionsAsync(await GameAsync("Новая", null, anna), 1, 0, Nobody)).Heard;
        Assert.Equal(new DateTime(2025, 12, 31, 23, 30, 0), Assert.Single(heard).At);
    }

    [Fact]
    public async Task Topics_keep_to_their_rounds_and_the_stock_says_how_many_rows_that_makes()
    {
        var anna = await Seed.PersonAsync("Анна");
        for (var i = 0; i < 9; i++) await Seed.RoundTopicForAsync(TopicRounds.Third, $"Третий {i}");
        await Seed.RoundTopicsAsync(3);
        var game = await GameAsync("Новая", null, anna);

        Assert.Equal((12, 9), await Dal.Fresh.GetStockAsync(game, Nobody) is var s ? (s.RoundFresh, s.Rows) : default);
        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);

        var rows = (await Dal.Setup.GetBoardAsync(game)).Where(c => c.Key.Level == 1).ToList();
        Assert.Equal((9, 6), (rows.Count, rows.Count(c => c.Key.Round == 3)));
        Assert.All(rows.Where(c => c.TopicName.StartsWith("Третий")), c => Assert.Equal(3, c.Key.Round));
        var options = await Dal.Fresh.GetTopicOptionsAsync(game, 1, 5, Nobody);
        Assert.All(options, o => Assert.False(o.FitsRound));
    }

    [Fact]
    public async Task A_cat_takes_a_question_the_players_have_not_heard()
    {
        var anna = await Seed.PersonAsync("Анна");
        var topics = await Seed.RoundTopicsAsync(20);
        var game = await GameAsync("Новая", null, anna);
        await Dal.Fresh.FillAsync(game, FreshFill.New, Nobody);
        var off = topics.Except((await Dal.Setup.GetBoardAsync(game)).Select(c => c.TopicId)).ToList();
        await PlayAsync(await GameAsync("Старая", null, anna), Day(2025), [off[0]]);

        var cat = await Dal.Fresh.GetCatQuestionAsync(game, Nobody);
        Assert.Equal(off[1], cat!.TopicId);
        await Dal.Setup.SetSpecialAsync(game, new CellKey(1, 0, 1), SpecialKind.Cat, cat.Id, 100);
        Assert.Null(await Dal.Fresh.GetCatQuestionAsync(game, Nobody)); // the only one is on the board now

        // Heard meanwhile: the Cat gets another question, not the topic of its row.
        await PlayAsync(await GameAsync("Старая 2", null, anna), Day(2025), [off[1]]);
        var more = await Seed.RoundTopicAsync("Ещё");
        await Dal.Fresh.FillAsync(game, FreshFill.Heard, Nobody);
        var cell = (await Dal.Setup.GetBoardAsync(game)).Single(c => c.Key == new CellKey(1, 0, 1));
        Assert.Equal((SpecialKind.Cat, "Ещё"), (cell.Special, cell.SourceTopicName));
        Assert.NotEqual(more, cell.TopicId);
    }

    [Fact]
    public async Task A_game_that_has_started_or_is_away_is_not_filled()
    {
        await Seed.RoundTopicsAsync(18);
        var (started, away) = (await GameAsync("Идёт", null), await GameAsync("В отъезде", null));
        await Dal.Setup.MarkStartedAsync(started);
        await Seed.AwayAsync(away, Guid.NewGuid());

        foreach (var game in new[] { started, away })
            await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Fresh.FillAsync(game, FreshFill.New, Nobody));

        Assert.Empty(await Dal.Setup.GetBoardAsync(started));
    }

    [Fact]
    public async Task Rows_beyond_the_board_of_an_old_game_do_no_harm()
    {
        var anna = await Seed.PersonAsync("Анна");
        var topics = await Seed.RoundTopicsAsync(3);
        var old = await GameAsync("Рождество", null, anna);
        await PlayAsync(old, Day(2022), topics.Take(1));
        await using (var ctx = Db.CreateContext())
        {
            var question = await ctx.Set<Question>().FirstAsync(q => q.TopicId == topics[1]);
            ctx.Add(new GameSessionCell { SessionId = old, Round = 1, TopicOrder = 13, Level = 1, TopicId = topics[1], QuestionId = question.Id, PlayedAt = Day(2022) });
            await ctx.SaveChangesAsync();
        }

        Assert.Equal(1, (await Dal.Fresh.GetStockAsync(await GameAsync("Новая", null, anna), Nobody)).RoundFresh);
        Assert.Equal(6, (await Dal.Setup.GetBoardAsync(old)).Count);
        Assert.Empty(await Dal.Fresh.GetHeardAsync(old, Nobody)); // its own questions were not heard before it
    }
}

public sealed class FreshBoardTests_SqlServer(SqlServerTestDatabase db) : FreshBoardTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class FreshBoardTests_PostgreSql(PostgreSqlTestDatabase db) : FreshBoardTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
