using SvoyaIgra.Shared.Rules;
using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;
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
            Assert.Equal(SpecialKind.None, c.Special);
        });
        var final = board.Where(c => c.Key.Round == 4).ToList();
        Assert.Equal(5, final.Count);
        Assert.All(final, c => Assert.Equal(6, c.Key.Level));
        Assert.Equal([0, 1, 2, 3, 4], final.Select(c => c.Key.TopicOrder));
        Assert.DoesNotContain(final, c => c.IsChosen);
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
    public async Task The_fill_puts_a_topic_only_in_a_round_it_is_for()
    {
        // Exactly 18, and only one way to share them out: every 12 and 23 has to give way.
        var kinds = new[] { (TopicRounds.First, 3), (TopicRounds.FirstOrSecond, 5), (TopicRounds.SecondOrThird, 7), (TopicRounds.Third, 3) };
        var rounds = new Dictionary<int, TopicRounds>();
        foreach (var (kind, count) in kinds)
            for (var i = 0; i < count; i++) rounds.Add(await Seed.RoundTopicForAsync(kind, $"{kind} {i}"), kind);
        for (var i = 0; i < 5; i++) await Seed.FinalTopicAsync($"Final {i}");
        var id = await Dal.Setup.CreateSessionAsync("ru", null);

        await Dal.Setup.FillRandomAsync(id, onlyEmpty: false);

        var board = await Dal.Setup.GetBoardAsync(id);
        Assert.Equal(95, board.Count);
        Assert.All(board.Where(c => !c.Key.IsFinal), c => Assert.True(TopicRoundRules.Fits(rounds[c.TopicId], c.Key.Round)));
        Assert.DoesNotContain(await Dal.Setup.CheckAsync(id), p => p.Text.Contains("for round"));
    }

    [Fact]
    public async Task Too_few_topics_for_a_round_leave_it_short_and_the_check_says_so()
    {
        for (var i = 0; i < 20; i++) await Seed.RoundTopicForAsync(TopicRounds.FirstOrSecond, $"Early {i}");
        await Seed.RoundTopicForAsync(TopicRounds.Any, "Any");
        var id = await Dal.Setup.CreateSessionAsync("ru", null);

        await Dal.Setup.FillRandomAsync(id, onlyEmpty: false);

        var board = await Dal.Setup.GetBoardAsync(id);
        Assert.Equal([6, 6, 1], new[] { 1, 2, 3 }.Select(r => board.Where(c => c.Key.Round == r).Select(c => c.TopicId).Distinct().Count()));
        Assert.Equal(5, (await Dal.Setup.CheckAsync(id)).Count(p => p.IsError && p.Cell?.Round == 3 && p.Text.Contains("too few free topics for this round")));

        // One more for round 3: only the empty rows are filled, the others stay.
        var late = await Seed.RoundTopicForAsync(TopicRounds.Third, "Late");
        await Dal.Setup.FillRandomAsync(id, onlyEmpty: true);
        var after = await Dal.Setup.GetBoardAsync(id);
        Assert.Contains(after, c => c.TopicId == late && c.Key.Round == 3);
        Assert.Equal(board.Select(c => (c.Key, c.TopicId)), after.Where(c => c.TopicId != late).Select(c => (c.Key, c.TopicId)));
    }

    [Fact]
    public async Task By_hand_a_topic_can_be_in_any_round_and_the_check_only_warns()
    {
        var id = await SessionWithBoardAsync();
        var early = await Seed.RoundTopicForAsync(TopicRounds.FirstOrSecond, "Я early");
        var late = await Seed.RoundTopicForAsync(TopicRounds.Third, "А late");

        var first = (await Dal.Setup.GetTopicOptionsAsync(id, 1, 0)).Options;
        var third = (await Dal.Setup.GetTopicOptionsAsync(id, 3, 0)).Options;
        Assert.Equal((late, TopicRounds.Third), (first[^1].TopicId, first[^1].Rounds)); // the first by name, but not for round 1
        Assert.Equal(early, third[^1].TopicId);

        await Dal.Setup.ReplaceTopicAsync(id, 3, 0, early);
        var warning = Assert.Single(await Dal.Setup.CheckAsync(id), p => p.Text.Contains("for round"));
        Assert.Equal((false, "Я early is for round 1, 2, not 3."), (warning.IsError, warning.Text));
        await Dal.Setup.MoveTopicAsync(id, 3, 0, 2, 0);
        Assert.DoesNotContain(await Dal.Setup.CheckAsync(id), p => p.Text.Contains("for round"));
    }

    [Fact]
    public async Task A_Cat_can_come_from_a_topic_for_another_round()
    {
        for (var i = 0; i < 18; i++) await Seed.RoundTopicForAsync(TopicRounds.Any, $"Any {i}");
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        await Dal.Setup.FillRandomAsync(id, onlyEmpty: false);
        var late = await Seed.RoundTopicForAsync(TopicRounds.Third, "Late");

        var question = await Dal.Setup.RandomCatQuestionAsync(id);
        Assert.Equal(late, question!.TopicId);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(1, 0, 1), SpecialKind.Cat, question.Id, 100);

        Assert.DoesNotContain(await Dal.Setup.CheckAsync(id), p => p.Text.Contains("for round"));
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

    // ---- specials and the final ----

    [Fact]
    public async Task A_third_cat_in_a_round_is_refused()
    {
        var id = await SessionWithBoardAsync(roundTopics: 24);
        var cat = await OffBoardQuestionAsync(id);

        await Dal.Setup.SetSpecialAsync(id, new CellKey(1, 0, 2), SpecialKind.Cat, cat, 300);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(1, 1, 3), SpecialKind.Cat, await OffBoardQuestionAsync(id), 300);
        var refused = await Assert.ThrowsAsync<SetupRuleException>(() =>
            Dal.Setup.SetSpecialAsync(id, new CellKey(1, 2, 4), SpecialKind.Cat, cat, 300));

        Assert.Contains("2", refused.Message);
        Assert.Equal(2, (await Dal.Setup.GetBoardAsync(id)).Count(c => c.Special == SpecialKind.Cat));
        await Dal.Setup.SetSpecialAsync(id, new CellKey(2, 0, 1), SpecialKind.Cat, await OffBoardQuestionAsync(id), 200);
    }

    [Fact]
    public async Task A_second_auction_in_a_topic_is_refused()
    {
        var id = await SessionWithBoardAsync();

        await Dal.Setup.SetSpecialAsync(id, new CellKey(3, 4, 1), SpecialKind.Auction);

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetSpecialAsync(id, new CellKey(3, 4, 5), SpecialKind.Auction));
        await Dal.Setup.SetSpecialAsync(id, new CellKey(3, 5, 5), SpecialKind.Auction);
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetSpecialAsync(id, new CellKey(3, 0, 5), SpecialKind.Auction));
        var auction = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(3, 4, 1));
        Assert.Equal(auction.TopicId, auction.Question!.TopicId); // an Auction keeps its own question
    }

    [Fact]
    public async Task Daily_doubles_have_the_limits_of_auctions_and_their_own_question()
    {
        var id = await SessionWithBoardAsync();
        var before = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(2, 1, 4)).Question!.Id;

        await Dal.Setup.SetSpecialAsync(id, new CellKey(2, 1, 4), SpecialKind.DailyDouble);

        Assert.Contains("Daily Doubles", (await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetSpecialAsync(id, new CellKey(2, 1, 5), SpecialKind.DailyDouble))).Message);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(2, 1, 5), SpecialKind.Auction); // another kind in the same topic is fine
        await Dal.Setup.SetSpecialAsync(id, new CellKey(2, 3, 5), SpecialKind.DailyDouble);
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetSpecialAsync(id, new CellKey(2, 4, 5), SpecialKind.DailyDouble));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetSpecialAsync(id, new CellKey(4, 0, 6), SpecialKind.DailyDouble));
        var cell = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(2, 1, 4));
        Assert.Equal((SpecialKind.DailyDouble, before), (cell.Special, cell.Question!.Id));
        Assert.DoesNotContain(await Dal.Setup.CheckAsync(id), p => p.IsError);
    }

    [Fact]
    public async Task A_cat_and_an_auction_in_one_topic_are_allowed()
    {
        var id = await SessionWithBoardAsync(roundTopics: 22);

        await Dal.Setup.SetSpecialAsync(id, new CellKey(2, 2, 1), SpecialKind.Auction);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(2, 2, 4), SpecialKind.Cat, await OffBoardQuestionAsync(id), 800);

        var row = (await Dal.Setup.GetBoardAsync(id)).Where(c => c.Key.Round == 2 && c.Key.TopicOrder == 2).ToList();
        Assert.Equal([SpecialKind.Auction, SpecialKind.None, SpecialKind.None, SpecialKind.Cat, SpecialKind.None], row.Select(c => c.Special));
    }

    [Fact]
    public async Task A_cat_takes_a_question_from_a_topic_off_the_board()
    {
        var id = await SessionWithBoardAsync(roundTopics: 22);
        var options = await Dal.Setup.GetCatTopicOptionsAsync(id);
        Assert.Equal(4, options.Options.Count);
        var random = await Dal.Setup.RandomCatQuestionAsync(id);
        Assert.NotNull(random);
        Assert.Contains(options.Options, o => o.TopicId == random.TopicId);

        await Dal.Setup.SetSpecialAsync(id, new CellKey(1, 3, 2), SpecialKind.Cat, random.Id, 400);

        var cell = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(1, 3, 2));
        Assert.Equal(random.Id, cell.Question!.Id);
        Assert.Equal(options.Options.Single(o => o.TopicId == random.TopicId).Name, cell.SourceTopicName);
        Assert.Equal(400, cell.CatPrice);
        Assert.DoesNotContain((await Dal.Setup.GetCatTopicOptionsAsync(id)).Options, o => o.TopicId == random.TopicId);
        Assert.DoesNotContain((await Dal.Setup.GetTopicOptionsAsync(id, 1, 0)).Options, o => o.TopicId == random.TopicId);
        Assert.Equal([100, 200, 300, 400, 500], SessionSetupService.CatPrices(1));
        Assert.Equal([300, 600, 900, 1200, 1500], SessionSetupService.CatPrices(3));

        await Dal.Setup.SetSpecialAsync(id, cell.Key, SpecialKind.None);
        var back = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == cell.Key);
        Assert.Equal(back.TopicId, back.Question!.TopicId);
        Assert.Equal(2, (int)back.Question.Difficulty);
        Assert.Null(back.CatPrice);
    }

    [Fact]
    public async Task A_cat_from_a_board_topic_or_a_playing_author_is_refused()
    {
        var id = await SessionWithBoardAsync(roundTopics: 18);
        var board = await Dal.Setup.GetBoardAsync(id);
        var annaAuthor = await Seed.AuthorAsync("Анна");
        var annaTopic = await Seed.RoundTopicByAsync("Тема Анны", annaAuthor);
        await Dal.Setup.SetTeamMembersAsync(id, 0, [await Seed.PersonAsync("Анна", annaAuthor)]);
        int annaQuestion;
        await using (var ctx = Db.CreateContext())
            annaQuestion = await ctx.Set<Question>().Where(q => q.TopicId == annaTopic).Select(q => q.Id).FirstAsync();

        await Assert.ThrowsAsync<SetupRuleException>(() =>
            Dal.Setup.SetSpecialAsync(id, new CellKey(1, 0, 1), SpecialKind.Cat, board.Single(c => c.Key == new CellKey(2, 0, 3)).Question!.Id, 100));
        await Assert.ThrowsAsync<SetupRuleException>(() =>
            Dal.Setup.SetSpecialAsync(id, new CellKey(1, 0, 1), SpecialKind.Cat, annaQuestion, 100));
        await Assert.ThrowsAsync<SetupRuleException>(() =>
            Dal.Setup.SetSpecialAsync(id, new CellKey(1, 0, 1), SpecialKind.Cat, null, 100));
        Assert.Null(await Dal.Setup.RandomCatQuestionAsync(id)); // the only free topic is Anna's
        Assert.Equal(1, (await Dal.Setup.GetCatTopicOptionsAsync(id)).HiddenCount);
    }

    [Fact]
    public async Task Moving_a_topic_into_a_round_with_two_cats_is_refused()
    {
        var id = await SessionWithBoardAsync(roundTopics: 24);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(1, 0, 1), SpecialKind.Cat, await OffBoardQuestionAsync(id), 100);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(1, 1, 1), SpecialKind.Cat, await OffBoardQuestionAsync(id), 100);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(2, 0, 1), SpecialKind.Cat, await OffBoardQuestionAsync(id), 200);
        var before = await Dal.Setup.GetBoardAsync(id);

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.MoveTopicAsync(id, 2, 0, 1, 5));

        Assert.Equal(before.Select(c => (c.Key, c.TopicId)), (await Dal.Setup.GetBoardAsync(id)).Select(c => (c.Key, c.TopicId)));
        await Dal.Setup.MoveTopicAsync(id, 2, 0, 1, 1); // a swap of two Cat topics keeps two in each round
    }

    [Fact]
    public async Task Moving_a_cat_resets_its_price_to_the_new_round()
    {
        var id = await SessionWithBoardAsync(roundTopics: 22);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(1, 2, 3), SpecialKind.Cat, await OffBoardQuestionAsync(id), 500);

        await Dal.Setup.MoveTopicAsync(id, 1, 2, 3, 4);

        var cat = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Special == SpecialKind.Cat);
        Assert.Equal(new CellKey(3, 4, 3), cat.Key);
        Assert.Equal(900, cat.CatPrice);
    }

    [Fact]
    public async Task A_final_cell_cannot_be_special()
    {
        var id = await SessionWithBoardAsync();

        var final = (await Dal.Setup.GetBoardAsync(id)).Where(c => c.Key.IsFinal).ToList();

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetSpecialAsync(id, final[0].Key, SpecialKind.Auction));
    }

    // ---- player count ----

    [Fact]
    public async Task Fewer_teams_drop_the_last_teams_their_people_and_extra_final_topics()
    {
        var id = await SessionWithBoardAsync();
        var anna = await Seed.PersonAsync("Анна");
        var boris = await Seed.PersonAsync("Борис");
        await Dal.Setup.SetTeamMembersAsync(id, 1, [anna]);
        await Dal.Setup.SetTeamMembersAsync(id, 3, [boris]);

        await Dal.Setup.SetTeamCountAsync(id, 3);

        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal(["Red", "Green", "Blue"], session.Teams.Select(t => t.Name));
        Assert.Equal(["Анна"], session.Teams[1].Members.Select(m => m.Name));
        var final = (await Dal.Setup.GetBoardAsync(id)).Where(c => c.Key.IsFinal).ToList();
        Assert.Equal([0, 1, 2, 3], final.Select(c => c.Key.TopicOrder));
        Assert.DoesNotContain(await Dal.Setup.CheckAsync(id), p => p.Cell == null && p.Text.Contains("final", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task More_teams_add_default_teams_and_fill_adds_the_missing_final_topic()
    {
        var id = await SessionWithBoardAsync();
        await Dal.Setup.SetTeamCountAsync(id, 2);

        await Dal.Setup.SetTeamCountAsync(id, 3);

        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal(["Red", "Green", "Blue"], session.Teams.Select(t => t.Name));
        Assert.Equal([0, 1, 2], session.Teams.Select(t => t.Index));
        Assert.Contains(await Dal.Setup.CheckAsync(id), p => p.Text.Contains("should have 4 topics"));
        await Dal.Setup.FillRandomAsync(id, onlyEmpty: true);
        Assert.Equal(4, (await Dal.Setup.GetBoardAsync(id)).Count(c => c.Key.IsFinal));
    }

    [Fact]
    public async Task Removing_a_team_frees_the_topics_its_author_excluded()
    {
        var id = await SessionWithBoardAsync();
        var board = await Dal.Setup.GetBoardAsync(id);
        var topic = board.First(c => c.Key == new CellKey(1, 0, 1));
        var author = await Seed.AuthorAsync("Автор");
        await Seed.QuestionAsync(topic.TopicId, 1, author, "Вопрос автора");
        var person = await Seed.PersonAsync("Автор", author);
        await Dal.Setup.SetTeamMembersAsync(id, 3, [person]);
        Assert.Contains(await Dal.Setup.CheckAsync(id), p => p.IsError && p.Cell?.Round == 1 && p.Cell?.TopicOrder == 0);

        await Dal.Setup.SetTeamCountAsync(id, 3);

        Assert.DoesNotContain(await Dal.Setup.CheckAsync(id), p => p.IsError && p.Cell?.Round == 1 && p.Cell?.TopicOrder == 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task A_team_count_outside_two_to_four_is_refused(int count)
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", null);

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetTeamCountAsync(id, count));
        Assert.Equal(4, (await Dal.Setup.GetSessionAsync(id))!.Teams.Count);
    }

    [Fact]
    public async Task The_team_count_cannot_change_after_the_start()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        await Dal.Setup.MarkStartedAsync(id);

        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.SetTeamCountAsync(id, 3));
    }

    // ---- lock, played cells, text patches, notes, check ----

    [Fact]
    public async Task After_start_moves_and_specials_are_refused()
    {
        var id = await SessionWithBoardAsync(roundTopics: 22);
        await Dal.Setup.MarkStartedAsync(id);

        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.MoveTopicAsync(id, 1, 0, 2, 0));
        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.SetSpecialAsync(id, new CellKey(1, 0, 1), SpecialKind.Auction));
        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.FillRandomAsync(id, onlyEmpty: true));
        var options = await Dal.Setup.GetTopicOptionsAsync(id, 1, 0);
        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.ReplaceTopicAsync(id, 1, 0, options.Options[0].TopicId));
        Assert.Equal(SessionStatus.Playing, (await Dal.Setup.GetSessionAsync(id))!.Status);
    }

    [Fact]
    public async Task After_start_an_unplayed_cell_can_be_replaced_and_leaves_a_note()
    {
        var id = await SessionWithBoardAsync();
        var cell = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(2, 1, 3));
        var other = await Seed.QuestionAsync(cell.TopicId, 3, await Seed.AuthorAsync("Ольга"), "Запасной вопрос");
        await Dal.Setup.MarkStartedAsync(id);

        await Dal.Setup.ReplaceQuestionAsync(id, cell.Key, other);

        Assert.Equal(other, (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == cell.Key).Question!.Id);
        var note = Assert.Single(await Dal.Setup.GetNotesAsync(id));
        Assert.Equal(NoteKind.Auto, note.Kind);
        Assert.Equal(cell.Key, note.Cell);
        Assert.Equal(other, note.QuestionId);
        Assert.Equal($"Round 2 · {cell.TopicName} · 600: question {cell.Question!.Id} → {other}", note.Text);
    }

    [Fact]
    public async Task A_played_cell_cannot_be_replaced_or_patched()
    {
        var id = await SessionWithBoardAsync();
        var cell = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(1, 4, 5));
        await Dal.Setup.MarkStartedAsync(id);
        await Dal.Setup.MarkPlayedAsync(id, cell.Key);

        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.ReplaceQuestionAsync(id, cell.Key, cell.Question!.Id));
        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.SetOverrideAsync(id, cell.Key, "x", null));
        Assert.NotNull((await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == cell.Key).PlayedAt);
    }

    [Fact]
    public async Task An_override_is_stored_in_the_cell_and_leaves_a_note()
    {
        var id = await SessionWithBoardAsync();
        var key = new CellKey(4, 1, 6);

        await Dal.Setup.SetOverrideAsync(id, key, "Исправленный текст", "  ");

        var cell = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == key);
        Assert.Equal("Исправленный текст", cell.TextOverride);
        Assert.Null(cell.AnswerOverride);
        Assert.NotEqual("Исправленный текст", cell.Question!.Text); // the bank keeps its text
        var note = Assert.Single(await Dal.Setup.GetNotesAsync(id));
        Assert.Equal($"Final · {cell.TopicName}: text patched", note.Text);
        Assert.Equal(NoteKind.Auto, note.Kind);
    }

    [Fact]
    public async Task A_choice_question_must_have_its_options_and_its_answer_among_them()
    {
        var id = await SessionWithBoardAsync();
        var cell = (await Dal.Setup.GetBoardAsync(id)).First(c => c.Key.Round == 1);
        var question = await Seed.QuestionAsync(cell.TopicId, cell.Key.Level, await Seed.AuthorAsync(),
            "Самая длинная река?\nA) Нил\nB) Амазонка\nC) Волга", QuestionType.Choice, "Дунай");
        await Dal.Setup.ReplaceQuestionAsync(id, cell.Key, question);

        var error = Assert.Single(await Dal.Setup.CheckAsync(id), p => p.IsError);
        Assert.Equal(cell.Key, error.Cell);
        Assert.Contains("answer", error.Text);

        // A patch may not break it either: the game would have nothing to choose from.
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetOverrideAsync(id, cell.Key, "Самая длинная река?", "Амазонка"));
        await Dal.Setup.SetOverrideAsync(id, cell.Key, null, "Амазонка");
        Assert.DoesNotContain(await Dal.Setup.CheckAsync(id), p => p.IsError);
        await Dal.Setup.SetOverrideAsync(id, cell.Key, null, null); // back to the text of the bank, as it is
    }

    [Fact]
    public async Task Start_and_finish_are_set_once()
    {
        var id = await SessionWithBoardAsync();

        await Dal.Setup.MarkStartedAsync(id);
        var first = await StartedAtAsync(id);
        await Task.Delay(20);
        await Dal.Setup.MarkStartedAsync(id);
        await Dal.Setup.MarkFinishedAsync(id);
        await Dal.Setup.MarkFinishedAsync(id);
        await Dal.Setup.MarkPlayedAsync(id, new CellKey(1, 0, 1));
        var played = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(1, 0, 1)).PlayedAt;
        await Task.Delay(20);
        await Dal.Setup.MarkPlayedAsync(id, new CellKey(1, 0, 1));

        Assert.Equal(first, await StartedAtAsync(id));
        Assert.Equal(SessionStatus.Played, (await Dal.Setup.GetSessionAsync(id))!.Status);
        Assert.Equal(played, (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(1, 0, 1)).PlayedAt);
    }

    [Fact]
    public async Task Host_notes_are_numbered_and_can_point_to_a_question()
    {
        var id = await SessionWithBoardAsync();
        var cell = (await Dal.Setup.GetBoardAsync(id)).First();

        var a = await Dal.Setup.AddNoteAsync(id, "Проверить ответ", cell.Key, cell.Question!.Id);
        var b = await Dal.Setup.AddNoteAsync(id, "Свет мигал");

        Assert.Equal([1, 2], (await Dal.Setup.GetNotesAsync(id)).Select(n => n.Seq));
        Assert.Equal((NoteKind.Host, cell.Key, cell.Question.Id), (a.Kind, a.Cell, a.QuestionId));
        Assert.Null(b.Cell);
        Assert.Null(b.QuestionId);
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.AddNoteAsync(id, " "));
    }

    [Fact]
    public async Task Question_notes_come_from_all_sessions()
    {
        var first = await SessionWithBoardAsync();
        var cell = (await Dal.Setup.GetBoardAsync(first)).First();
        var second = await Dal.Setup.CreateSessionAsync("ru", null);
        await Dal.Setup.AddNoteAsync(first, "Опечатка", cell.Key, cell.Question!.Id);
        await Dal.Setup.AddNoteAsync(second, "Спорный ответ", null, cell.Question.Id);
        await Dal.Setup.AddNoteAsync(second, "Про другое");

        var notes = await Dal.Setup.GetQuestionNotesAsync(cell.Question.Id);

        Assert.Equal(["Спорный ответ", "Опечатка"], notes.Select(n => n.Text));
        Assert.Equal([second, first], notes.Select(n => n.SessionId));
    }

    [Fact]
    public async Task Check_reports_an_empty_cell_and_a_deleted_question()
    {
        var id = await SessionWithBoardAsync();
        var board = await Dal.Setup.GetBoardAsync(id);
        await using (var ctx = Db.CreateContext())
        {
            var empty = await ctx.Set<GameSessionCell>().SingleAsync(c => c.SessionId == id && c.Round == 1 && c.TopicOrder == 1 && c.Level == 2);
            empty.QuestionId = null;
            var deleted = board.Single(c => c.Key == new CellKey(3, 2, 5)).Question!.Id;
            ctx.Remove(await ctx.Set<Question>().SingleAsync(q => q.Id == deleted));
            await ctx.SaveChangesAsync();
        }

        var problems = await Dal.Setup.CheckAsync(id);

        var errors = problems.Where(p => p.IsError).ToList();
        Assert.Equal([new CellKey(1, 1, 2), new CellKey(3, 2, 5)], errors.Select(p => p.Cell));
        Assert.Contains("empty", errors[0].Text);
        Assert.Contains("deleted", errors[1].Text);
    }

    [Fact]
    public async Task Check_reports_a_topic_whose_author_joined_a_team_later()
    {
        var id = await SessionWithBoardAsync();
        var cell = (await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == new CellKey(2, 3, 1));
        var author = await Seed.AuthorAsync("Борис");
        await Seed.QuestionAsync(cell.TopicId, 2, author, "Вопрос Бориса");

        await Dal.Setup.SetTeamMembersAsync(id, 3, [await Seed.PersonAsync("Борис", author)]);

        var error = Assert.Single(await Dal.Setup.CheckAsync(id), p => p.IsError);
        Assert.Equal(new CellKey(2, 3, 1), error.Cell);
        Assert.Contains("plays", error.Text);
        Assert.True((await Dal.Setup.GetBoardAsync(id)).Single(c => c.Key == cell.Key).AuthorPlays);
    }

    [Fact]
    public async Task Check_of_a_filled_board_has_no_errors()
    {
        var id = await SessionWithBoardAsync(roundTopics: 22);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(1, 0, 3), SpecialKind.Cat, await OffBoardQuestionAsync(id), 300);
        await Dal.Setup.SetSpecialAsync(id, new CellKey(2, 0, 3), SpecialKind.Auction);

        var problems = await Dal.Setup.CheckAsync(id);

        Assert.DoesNotContain(problems, p => p.IsError);
        Assert.Contains(problems, p => !p.IsError && p.Text.Contains("host")); // no host yet: a warning
        await using (var ctx = Db.CreateContext())
        {
            ctx.Remove(await ctx.Set<GameSessionCell>().SingleAsync(c => c.SessionId == id && c.Round == 4 && c.TopicOrder == 4));
            await ctx.SaveChangesAsync();
        }
        // Fewer final topics than teams + 1 (a small bank) is a warning: the game can still be played.
        var afterRemove = await Dal.Setup.CheckAsync(id);
        Assert.Contains(afterRemove, p => !p.IsError && p.Text.Contains("final"));
        Assert.DoesNotContain(afterRemove, p => p.IsError);
    }

    [Fact]
    public async Task Check_reports_topic_rows_the_fill_could_not_place()
    {
        // 17 valid topics: one row of the board stays without a topic.
        var id = await SessionWithBoardAsync(roundTopics: 17);

        var errors = (await Dal.Setup.CheckAsync(id)).Where(p => p.IsError).ToList();

        var missing = Assert.Single(errors);
        Assert.Equal(new CellKey(3, 5, 1), missing.Cell);
        Assert.Contains("no topic", missing.Text);
        Assert.Equal(85, (await Dal.Setup.GetBoardAsync(id)).Count(c => c.Key.Round <= 3));
    }

    // ---- away (a package was exported: the session is frozen at home) ----

    [Fact]
    public async Task An_away_session_refuses_every_change()
    {
        var id = await SessionWithBoardAsync(roundTopics: 22);
        var anna = await Seed.PersonAsync("Анна");
        var board = await Dal.Setup.GetBoardAsync(id);
        var cell = board.First(c => c.Key == new CellKey(1, 0, 1));
        var topic = (await Dal.Setup.GetTopicOptionsAsync(id, 1, 0)).Options[0].TopicId;
        await Seed.AwayAsync(id, Guid.NewGuid());

        Func<Task>[] changes =
        [
            () => Dal.Setup.SetHostAsync(id, anna),
            () => Dal.Setup.SetTeamMembersAsync(id, 0, [anna]),
            () => Dal.Setup.RenameTeamAsync(id, 0, "Львы"),
            () => Dal.Setup.FillRandomAsync(id, onlyEmpty: false),
            () => Dal.Setup.ReplaceQuestionAsync(id, cell.Key, cell.Question!.Id),
            () => Dal.Setup.ReplaceTopicAsync(id, 1, 0, topic),
            () => Dal.Setup.MoveTopicAsync(id, 1, 0, 2, 0),
            () => Dal.Setup.SetSpecialAsync(id, cell.Key, SpecialKind.Auction),
            () => Dal.Setup.SetTeamCountAsync(id, 3),
            () => Dal.Setup.SetOverrideAsync(id, cell.Key, "x", null),
            () => Dal.Setup.AddNoteAsync(id, "note"),
            () => Dal.Setup.MarkStartedAsync(id),
            () => Dal.Setup.MarkFinishedAsync(id),
            () => Dal.Setup.MarkPlayedAsync(id, cell.Key),
        ];
        foreach (var change in changes)
            Assert.Contains("away", (await Assert.ThrowsAsync<SetupLockedException>(change)).Message);

        static object Shape(BoardCellDto c) => (c.Key, c.Question?.Id, c.Special, c.CatPrice, c.TextOverride, c.IsChosen, c.PlayedAt);
        Assert.Equal(board.Select(Shape), (await Dal.Setup.GetBoardAsync(id)).Select(Shape));
        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal(SessionStatus.Prepared, session.Status);
        Assert.Null(session.Host);
        Assert.Equal("Red", session.Teams[0].Name);
        Assert.Empty(await Dal.Setup.GetNotesAsync(id));
    }

    [Fact]
    public async Task The_session_list_shows_the_away_package()
    {
        var away = await Dal.Setup.CreateSessionAsync("ru", "away");
        var home = await Dal.Setup.CreateSessionAsync("ru", "home");
        var package = Guid.NewGuid();
        await Seed.AwayAsync(away, package);

        var list = await Dal.Setup.GetSessionsAsync();

        Assert.Equal(package, list.Single(s => s.Id == away).AwayPackageId);
        Assert.Null(list.Single(s => s.Id == home).AwayPackageId);
        Assert.Equal(package, (await Dal.Setup.GetSessionAsync(away))!.AwayPackageId);
    }

    // ---- helpers ----

    protected async Task<DateTime?> StartedAtAsync(Guid id)
    {
        await using var ctx = Db.CreateContext();
        return await ctx.Set<GameSession>().Where(s => s.Id == id).Select(s => s.StartedAt).SingleAsync();
    }

    /// <summary>A question of a round topic that is neither on the board nor already a Cat's.</summary>
    protected async Task<int> OffBoardQuestionAsync(Guid id)
    {
        var options = await Dal.Setup.GetCatTopicOptionsAsync(id);
        await using var ctx = Db.CreateContext();
        var topic = options.Options[0].TopicId;
        return await ctx.Set<Question>().Where(q => q.TopicId == topic).Select(q => q.Id).FirstAsync();
    }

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
