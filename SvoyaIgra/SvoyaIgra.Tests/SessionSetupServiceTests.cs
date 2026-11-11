using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

public abstract class SessionSetupServiceTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    // ---- sessions, people, teams ----

    [Fact]
    public async Task A_new_session_is_prepared_with_four_teams()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", "Пятница");

        var session = await Dal.Setup.GetSessionAsync(id);

        Assert.NotNull(session);
        Assert.Equal("Пятница", session.Name);
        Assert.Equal("ru", session.Lang);
        Assert.Equal(SessionStatus.Prepared, session.Status);
        Assert.Null(session.Host);
        Assert.Equal(["Red", "Green", "Blue", "Yellow"], session.Teams.Select(t => t.Name));
        Assert.Equal([0, 1, 2, 3], session.Teams.Select(t => t.Index));
        Assert.All(session.Teams, t => Assert.Empty(t.Members));
    }

    [Fact]
    public async Task Sessions_are_listed_newest_first_with_status()
    {
        var prepared = await Dal.Setup.CreateSessionAsync("ru", "prepared");
        var playing = await Dal.Setup.CreateSessionAsync("ru", "playing");
        var played = await Dal.Setup.CreateSessionAsync("ru", "played");
        await using (var ctx = Db.CreateContext())
        {
            var now = DateTime.UtcNow;
            var sessions = await ctx.Set<GameSession>().ToListAsync();
            sessions.Single(s => s.Id == prepared).CreatedAt = now.AddDays(-3);
            var p = sessions.Single(s => s.Id == playing);
            p.CreatedAt = now.AddDays(-2); p.StartedAt = now;
            var f = sessions.Single(s => s.Id == played);
            f.CreatedAt = now.AddDays(-1); f.StartedAt = now; f.FinishedAt = now;
            await ctx.SaveChangesAsync();
        }

        var list = await Dal.Setup.GetSessionsAsync();

        Assert.Equal([played, playing, prepared], list.Select(s => s.Id));
        Assert.Equal([SessionStatus.Played, SessionStatus.Playing, SessionStatus.Prepared], list.Select(s => s.Status));
    }

    [Fact]
    public async Task A_person_can_be_linked_to_an_author_once()
    {
        var author = await Seed.AuthorAsync("Иван");

        var ivan = await Dal.Setup.CreatePersonAsync("Ваня", author);
        var olga = await Dal.Setup.CreatePersonAsync("Ольга", null);

        Assert.Equal(author, ivan.AuthorId);
        Assert.Equal("Иван", ivan.AuthorName);
        Assert.Null(olga.AuthorId);
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.CreatePersonAsync("Иван 2", author));
        Assert.Equal(["Ваня", "Ольга"], (await Dal.Setup.GetPeopleAsync()).Select(p => p.Name));
    }

    [Fact]
    public async Task Host_and_team_members_are_stored()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        var host = await Seed.PersonAsync("Ведущий");
        var anna = await Seed.PersonAsync("Анна");
        var boris = await Seed.PersonAsync("Борис");

        await Dal.Setup.SetHostAsync(id, host);
        await Dal.Setup.SetTeamMembersAsync(id, 2, [anna, boris]);
        await Dal.Setup.RenameTeamAsync(id, 2, "Синие");

        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal(host, session.Host!.Id);
        Assert.Equal("Синие", session.Teams[2].Name);
        Assert.Equal(["Анна", "Борис"], session.Teams[2].Members.Select(m => m.Name).Order());

        await Dal.Setup.SetTeamMembersAsync(id, 2, [boris]);
        Assert.Equal(["Борис"], (await Dal.Setup.GetSessionAsync(id))!.Teams[2].Members.Select(m => m.Name));
    }

    [Fact]
    public async Task A_person_cannot_be_in_two_teams_or_host_and_player()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        var anna = await Seed.PersonAsync("Анна");
        var host = await Seed.PersonAsync("Ведущий");
        await Dal.Setup.SetTeamMembersAsync(id, 0, [anna]);
        await Dal.Setup.SetHostAsync(id, host);

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetTeamMembersAsync(id, 1, [anna]));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetTeamMembersAsync(id, 1, [host]));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetHostAsync(id, anna));
    }

    [Fact]
    public async Task Members_cannot_change_after_start_but_names_can()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        var anna = await Seed.PersonAsync("Анна");
        await Dal.Setup.SetTeamMembersAsync(id, 0, [anna]);
        await StartAsync(id);

        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.SetTeamMembersAsync(id, 0, []));
        await Dal.Setup.RenameTeamAsync(id, 0, "Красные");

        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal("Красные", session.Teams[0].Name);
        Assert.Equal(["Анна"], session.Teams[0].Members.Select(m => m.Name));
    }

    // ---- board ----

    [Fact]
    public async Task Fill_puts_18_topics_and_5_final_topics_with_one_question_each()
    {
        var id = await SessionWithBoardAsync();

        var board = await Dal.Setup.GetBoardAsync(id);

        var rounds = board.Where(c => c.Key.Round <= 3).ToList();
        Assert.Equal(90, rounds.Count);
        Assert.Equal(18, rounds.Select(c => c.TopicId).Distinct().Count());
        Assert.All(rounds.GroupBy(c => (c.Key.Round, c.Key.TopicOrder)), g =>
        {
            Assert.Equal([1, 2, 3, 4, 5], g.Select(c => c.Key.Level));
            Assert.Single(g.Select(c => c.TopicId).Distinct());
        });
        Assert.All(rounds, c =>
        {
            Assert.NotNull(c.Question);
            Assert.Equal(c.TopicId, c.Question.TopicId);
            Assert.Equal(c.Key.Level, (int)c.Question.Difficulty);
            Assert.Equal(CellSpecial.None, c.Special);
        });
        var final = board.Where(c => c.Key.Round == 4).ToList();
        Assert.Equal(5, final.Count);
        Assert.All(final, c => Assert.Equal(6, c.Key.Level));
        Assert.Equal([0, 1, 2, 3, 4], final.Select(c => c.Key.TopicOrder));
        Assert.Equal(0, final.Single(c => c.IsChosen).Key.TopicOrder);
        Assert.Equal(95, board.Count);
    }

    [Fact]
    public async Task Fill_skips_topics_of_playing_authors_but_not_of_the_host()
    {
        await Seed.RoundTopicsAsync(20);
        await Seed.FinalTopicAsync("Final A"); await Seed.FinalTopicAsync("Final B"); await Seed.FinalTopicAsync("Final C");
        await Seed.FinalTopicAsync("Final D"); await Seed.FinalTopicAsync("Final E");
        var annaAuthor = await Seed.AuthorAsync("Анна автор");
        var hostAuthor = await Seed.AuthorAsync("Ведущий автор");
        // One question of Anna's in a topic that is otherwise someone else's: the whole topic goes.
        var mixed = await Seed.RoundTopicAsync("Смешанная");
        await Seed.QuestionAsync(mixed, 3, annaAuthor, "Anna's question");
        var annaFinal = await Seed.FinalTopicByAsync("Финал Анны", annaAuthor);
        var hostTopic = await Seed.RoundTopicByAsync("Тема ведущего", hostAuthor);
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        await Dal.Setup.SetTeamMembersAsync(id, 1, [await Seed.PersonAsync("Анна", annaAuthor)]);
        await Dal.Setup.SetHostAsync(id, await Seed.PersonAsync("Ведущий", hostAuthor));

        var hostSeen = false;
        for (var i = 0; i < 20; i++)
        {
            await Dal.Setup.FillRandomAsync(id, onlyEmpty: false);
            var topics = (await Dal.Setup.GetBoardAsync(id)).Select(c => c.TopicId).ToHashSet();
            Assert.DoesNotContain(mixed, topics);
            Assert.DoesNotContain(annaFinal, topics);
            hostSeen |= topics.Contains(hostTopic);
        }
        Assert.True(hostSeen, "the host's own topic may be played");
        var options = await Dal.Setup.GetTopicOptionsAsync(id, 1, 0);
        Assert.DoesNotContain(options.Options, o => o.TopicId == mixed);
        Assert.True(options.HiddenCount >= 1);
    }

    [Fact]
    public async Task Fill_only_empty_keeps_the_existing_cells()
    {
        var id = await SessionWithBoardAsync();
        var before = await Dal.Setup.GetBoardAsync(id);
        await using (var ctx = Db.CreateContext())
        {
            var cell = await ctx.Set<GameSessionCell>().SingleAsync(c => c.SessionId == id && c.Round == 2 && c.TopicOrder == 3 && c.Level == 4);
            cell.QuestionId = null;
            await ctx.SaveChangesAsync();
        }

        await Dal.Setup.FillRandomAsync(id, onlyEmpty: true);

        var after = await Dal.Setup.GetBoardAsync(id);
        Assert.Equal(before.Select(c => (c.Key, c.TopicId)), after.Select(c => (c.Key, c.TopicId)));
        Assert.Equal(before.Where(c => c.Key != new CellKey(2, 3, 4)).Select(c => c.Question!.Id),
            after.Where(c => c.Key != new CellKey(2, 3, 4)).Select(c => c.Question!.Id));
        Assert.NotNull(after.Single(c => c.Key == new CellKey(2, 3, 4)).Question);
    }

    [Fact]
    public async Task The_board_is_the_same_on_every_read()
    {
        var id = await SessionWithBoardAsync();

        var first = await Dal.Setup.GetBoardAsync(id);
        var second = await Dal.Setup.GetBoardAsync(id);

        Assert.Equal(first.Select(c => (c.Key, c.TopicId, c.Question?.Id)), second.Select(c => (c.Key, c.TopicId, c.Question?.Id)));
    }

    [Fact]
    public async Task Replace_question_offers_the_same_topic_and_level()
    {
        var id = await SessionWithBoardAsync();
        var cell = (await Dal.Setup.GetBoardAsync(id)).First(c => c.Key == new CellKey(1, 2, 3));
        var other = await Seed.QuestionAsync(cell.TopicId, 3, await Seed.AuthorAsync("Ольга"), "Другой вопрос");
        await Seed.QuestionAsync(cell.TopicId, 4, await Seed.AuthorAsync("Пётр"), "Не тот уровень");

        var options = await Dal.Setup.GetQuestionOptionsAsync(id, cell.Key);

        Assert.Equal(new[] { cell.Question!.Id, other }.Order(), options.Options.Select(o => o.Question.Id).Order());
        Assert.Equal("Ольга", options.Options.Single(o => o.Question.Id == other).AuthorName);
        Assert.Equal(0, options.HiddenCount);

        await Dal.Setup.ReplaceQuestionAsync(id, cell.Key, other);

        Assert.Equal(other, (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == cell.Key).Question!.Id);
    }

    [Fact]
    public async Task Replace_question_of_another_topic_is_refused()
    {
        var id = await SessionWithBoardAsync();
        var board = await Dal.Setup.GetBoardAsync(id);
        var cell = board.First(c => c.Key == new CellKey(1, 0, 1));
        var foreign = board.First(c => c.Key == new CellKey(1, 1, 1)).Question!.Id;
        var wrongLevel = board.First(c => c.Key == new CellKey(1, 0, 2)).Question!.Id;

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.ReplaceQuestionAsync(id, cell.Key, foreign));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.ReplaceQuestionAsync(id, cell.Key, wrongLevel));
    }

    [Fact]
    public async Task Replace_topic_offers_only_free_valid_topics()
    {
        var id = await SessionWithBoardAsync(roundTopics: 21);
        await Seed.RoundTopicAsync("Неполная", "ru", 1, 2, 3);
        await Seed.RoundTopicAsync("English", "en");
        var board = await Dal.Setup.GetBoardAsync(id);
        var onBoard = board.Select(c => c.TopicId).ToHashSet();

        var options = await Dal.Setup.GetTopicOptionsAsync(id, 2, 5);

        Assert.Equal(3, options.Options.Count);
        Assert.All(options.Options, o => Assert.DoesNotContain(o.TopicId, onBoard));
        var replacement = options.Options[0].TopicId;
        await Dal.Setup.ReplaceTopicAsync(id, 2, 5, replacement);
        var cells = (await Dal.Setup.GetBoardAsync(id)).Where(c => c.Key.Round == 2 && c.Key.TopicOrder == 5).ToList();
        Assert.All(cells, c => Assert.Equal(replacement, c.TopicId));
        Assert.All(cells, c => Assert.Equal(replacement, c.Question!.TopicId));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.ReplaceTopicAsync(id, 2, 4, board.First().TopicId));

        var finals = await Dal.Setup.GetTopicOptionsAsync(id, 4, 0);
        Assert.Single(finals.Options); // 6 final topics, 5 on the board
        Assert.Equal(5, (await Dal.Setup.GetTopicLevelCountsAsync(replacement)).Count);
    }

    [Fact]
    public async Task Move_topic_swaps_cells_between_rounds()
    {
        var id = await SessionWithBoardAsync();
        var board = await Dal.Setup.GetBoardAsync(id);
        var a = board.Where(c => c.Key.Round == 1 && c.Key.TopicOrder == 2).ToList();
        var b = board.Where(c => c.Key.Round == 3 && c.Key.TopicOrder == 0).ToList();

        await Dal.Setup.MoveTopicAsync(id, 1, 2, 3, 0);

        var after = await Dal.Setup.GetBoardAsync(id);
        Assert.Equal(a.Select(c => c.Question!.Id), after.Where(c => c.Key.Round == 3 && c.Key.TopicOrder == 0).Select(c => c.Question!.Id));
        Assert.Equal(b.Select(c => c.Question!.Id), after.Where(c => c.Key.Round == 1 && c.Key.TopicOrder == 2).Select(c => c.Question!.Id));
        Assert.Equal(95, after.Count);
    }

    [Fact]
    public async Task Played_before_shows_date_and_people_of_a_started_session()
    {
        var earlier = await SessionWithBoardAsync();
        await Dal.Setup.SetTeamMembersAsync(earlier, 0, [await Seed.PersonAsync("Анна")]);
        await StartAsync(earlier);
        var played = (await Dal.Setup.GetBoardAsync(earlier)).First(c => c.Key == new CellKey(1, 0, 1));
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        await Dal.Setup.FillRandomAsync(id, onlyEmpty: false);
        await using (var ctx = Db.CreateContext())
        {
            var cell = await ctx.Set<GameSessionCell>().Where(c => c.SessionId == id && c.Round == 1 && c.TopicOrder == 0).ToListAsync();
            ctx.RemoveRange(cell);
            ctx.AddRange(Enumerable.Range(1, 5).Select(l => new GameSessionCell
            {
                SessionId = id, Round = 1, TopicOrder = 0, Level = l, TopicId = played.TopicId,
                QuestionId = l == 1 ? played.Question!.Id : null,
            }));
            await ctx.SaveChangesAsync();
        }

        var now = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(1, 0, 1));
        var options = await Dal.Setup.GetQuestionOptionsAsync(id, now.Key);

        var info = Assert.Single(now.PlayedBefore);
        Assert.Equal(earlier, info.SessionId);
        Assert.Equal(["Анна"], info.People);
        Assert.Single(options.Options.Single(o => o.Question.Id == played.Question!.Id).PlayedBefore);
        var unplayed = await Dal.Setup.GetBoardAsync(earlier);
        Assert.All(unplayed, c => Assert.Empty(c.PlayedBefore)); // a session is not "before" itself
    }

    [Fact]
    public async Task Old_played_sessions_are_not_played_before()
    {
        await using (var ctx = Db.CreateContext())
        {
            var t = DateTime.UtcNow.AddYears(-1);
            ctx.Add(new GameSession { CreatedAt = t, StartedAt = t, FinishedAt = t });
            await ctx.SaveChangesAsync();
        }
        var id = await SessionWithBoardAsync();

        Assert.All(await Dal.Setup.GetBoardAsync(id), c => Assert.Empty(c.PlayedBefore));
    }

    // ---- helpers ----

    /// <summary>A prepared session with a filled board: 20 round topics and 6 final topics in the bank.</summary>
    protected async Task<Guid> SessionWithBoardAsync(int roundTopics = 20)
    {
        await Seed.RoundTopicsAsync(roundTopics);
        for (var i = 1; i <= 6; i++) await Seed.FinalTopicAsync($"Final {i}");
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        await Dal.Setup.FillRandomAsync(id, onlyEmpty: false);
        return id;
    }

    protected async Task StartAsync(Guid id)
    {
        await using var ctx = Db.CreateContext();
        var session = await ctx.Set<GameSession>().SingleAsync(s => s.Id == id);
        session.StartedAt = DateTime.UtcNow;
        await ctx.SaveChangesAsync();
    }
}

public sealed class SessionSetupServiceTests_SqlServer(SqlServerTestDatabase db)
    : SessionSetupServiceTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class SessionSetupServiceTests_PostgreSql(PostgreSqlTestDatabase db)
    : SessionSetupServiceTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
