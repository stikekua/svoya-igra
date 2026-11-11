using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Offline;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>Going away with a package, cancelling, and importing what the away game wrote.</summary>
public abstract class AwayServiceTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    private static readonly DateTime T = new DateTime(2026, 11, 14, 18, 0, 0, DateTimeKind.Utc).AddTicks(1_234_560);

    [Fact]
    public async Task Go_away_returns_the_board_and_freezes()
    {
        var id = await SessionWithBoardAsync();
        await Dal.Setup.SetOverrideAsync(id, new CellKey(1, 0, 1), "Patched", null);
        var board = await Dal.Setup.GetBoardAsync(id);

        var export = await Dal.Away.GoAwayAsync(id);

        Assert.Equal(id, export.SessionId);
        Assert.Equal("ru", export.Lang);
        Assert.Equal(board.Count, export.Game.Cells.Count);
        foreach (var cell in board)
        {
            var p = export.Game.Cells.Single(c => (c.Round, c.TopicOrder, c.Level) == (cell.Key.Round, cell.Key.TopicOrder, cell.Key.Level));
            Assert.Equal((cell.TopicId, cell.TopicName, cell.Question?.Id, cell.Question?.Text, cell.Question?.Answer, (int)cell.Special, cell.CatPrice,
                    cell.TextOverride, cell.AnswerOverride, cell.IsChosen),
                (p.TopicId, p.TopicName, p.QuestionId, p.BankText, p.BankAnswer, p.Special, p.CatPrice, p.TextOverride, p.AnswerOverride, p.IsChosen));
        }
        Assert.Equal(["Red", "Green", "Blue", "Yellow"], export.Game.Teams.Select(t => t.Name));
        Assert.Equal(BoardHash.Compute(export.Game.Cells), export.BoardHash);
        Assert.Equal(export.PackageId, (await Dal.Setup.GetSessionAsync(id))!.AwayPackageId);
        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.RenameTeamAsync(id, 0, "Львы"));
    }

    [Fact]
    public async Task Go_away_twice_is_the_same_package()
    {
        var id = await SessionWithBoardAsync();

        var first = await Dal.Away.GoAwayAsync(id);
        var second = await Dal.Away.GoAwayAsync(id);

        Assert.Equal(first.PackageId, second.PackageId);
        Assert.Equal(first.BoardHash, second.BoardHash);
    }

    [Fact]
    public async Task Go_away_with_check_errors_is_refused()
    {
        var id = await SessionWithBoardAsync();
        await using (var ctx = Db.CreateContext())
        {
            var cell = await ctx.Set<GameSessionCell>().FirstAsync(c => c.SessionId == id && c.Round == 1);
            cell.QuestionId = null;
            await ctx.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Away.GoAwayAsync(id));
        Assert.Null((await Dal.Setup.GetSessionAsync(id))!.AwayPackageId);
    }

    [Fact]
    public async Task Cancel_away_unfreezes_and_the_old_package_cannot_be_imported()
    {
        var id = await SessionWithBoardAsync();
        var export = await Dal.Away.GoAwayAsync(id);

        await Dal.Away.CancelAwayAsync(id);

        Assert.Null((await Dal.Setup.GetSessionAsync(id))!.AwayPackageId);
        await Dal.Setup.RenameTeamAsync(id, 0, "Львы");
        var error = await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Away.ImportAsync(Manifest(export), Journal(export)));
        Assert.Contains("cancel", error.Message);
    }

    [Fact]
    public async Task Cancel_away_after_an_import_is_refused()
    {
        var id = await SessionWithBoardAsync();
        var export = await Dal.Away.GoAwayAsync(id);
        await Dal.Away.ImportAsync(Manifest(export), Journal(export));

        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Away.CancelAwayAsync(id));
        Assert.Equal(export.PackageId, (await Dal.Setup.GetSessionAsync(id))!.AwayPackageId);
    }

    [Fact]
    public async Task Import_writes_times_cells_notes_patches_names()
    {
        var id = await SessionWithBoardAsync();
        var export = await Dal.Away.GoAwayAsync(id);
        var cell = export.Game.Cells.First(c => c.Round == 2);

        var summary = await Dal.Away.ImportAsync(Manifest(export), Journal(export));

        Assert.Equal(new ImportSummaryDto(2, 2, 1, 1, true, true), summary);
        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal(SessionStatus.Played, session.Status);
        Assert.Equal("Львы", session.Teams[0].Name);
        var board = await Dal.Setup.GetBoardAsync(id);
        Assert.NotNull(board.Single(c => c.Key == new CellKey(1, 0, 1)).PlayedAt);
        Assert.NotNull(board.Single(c => c.Key == new CellKey(1, 0, 2)).PlayedAt);
        Assert.Null(board.Single(c => c.Key == new CellKey(1, 0, 3)).PlayedAt);
        Assert.Equal("Patched away", board.Single(c => c.Key == new CellKey(cell.Round, cell.TopicOrder, cell.Level)).TextOverride);
        var notes = await Dal.Setup.GetNotesAsync(id);
        Assert.Equal(["Loud room", "patched"], notes.Select(n => n.Text));
        Assert.Equal([NoteKind.Host, NoteKind.Auto], notes.Select(n => n.Kind));
        Assert.Equal(new CellKey(1, 0, 1), notes[0].Cell);
    }

    [Fact]
    public async Task Import_twice_adds_nothing_and_is_not_refused()
    {
        var id = await SessionWithBoardAsync();
        var export = await Dal.Away.GoAwayAsync(id);
        await Dal.Away.ImportAsync(Manifest(export), Journal(export));
        var started = (await Dal.Setup.GetSessionsAsync()).Single(s => s.Id == id);

        var again = await Dal.Away.ImportAsync(Manifest(export), Journal(export));

        Assert.Equal(new ImportSummaryDto(0, 0, 0, 0, false, false), again);
        Assert.Equal(2, (await Dal.Setup.GetNotesAsync(id)).Count);
        Assert.Equal(started.Status, (await Dal.Setup.GetSessionAsync(id))!.Status);
    }

    [Fact]
    public async Task A_later_snapshot_adds_only_the_new_records()
    {
        var id = await SessionWithBoardAsync();
        var export = await Dal.Away.GoAwayAsync(id);
        var early = Journal(export);
        early.FinishedAt = null;
        early.Played = early.Played.Take(1).ToList();
        early.Notes = early.Notes.Take(1).ToList();
        early.Patches = [];
        await Dal.Away.ImportAsync(Manifest(export), early);

        var summary = await Dal.Away.ImportAsync(Manifest(export), Journal(export));

        Assert.Equal(new ImportSummaryDto(1, 1, 1, 0, false, true), summary);
        Assert.Equal(SessionStatus.Played, (await Dal.Setup.GetSessionAsync(id))!.Status);
    }

    [Fact]
    public async Task Import_into_another_database_is_refused()
    {
        var id = await SessionWithBoardAsync();
        var export = await Dal.Away.GoAwayAsync(id);
        var foreign = Manifest(export) with { SessionId = Guid.NewGuid() };
        var journal = Journal(export);
        journal.SessionId = foreign.SessionId;

        var error = await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Away.ImportAsync(foreign, journal));

        Assert.Contains("another database", error.Message);
    }

    [Fact]
    public async Task Import_with_a_changed_board_hash_is_refused_and_writes_nothing()
    {
        var id = await SessionWithBoardAsync();
        var export = await Dal.Away.GoAwayAsync(id);

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Away.ImportAsync(Manifest(export) with { BoardHash = "other" }, Journal(export)));

        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal(SessionStatus.Prepared, session.Status);
        Assert.Equal("Red", session.Teams[0].Name);
        Assert.Empty(await Dal.Setup.GetNotesAsync(id));
    }

    [Fact]
    public async Task A_question_deleted_from_the_bank_while_away_does_not_block_the_import()
    {
        var id = await SessionWithBoardAsync();
        var export = await Dal.Away.GoAwayAsync(id);
        var deleted = export.Game.Cells.First(c => c.Round == 3).QuestionId!.Value;
        await using (var ctx = Db.CreateContext())
        {
            ctx.Remove(await ctx.Set<Question>().SingleAsync(q => q.Id == deleted));
            await ctx.SaveChangesAsync();
        }

        var summary = await Dal.Away.ImportAsync(Manifest(export), Journal(export));

        Assert.True(summary.Started);
    }

    // ---- helpers ----

    private static ResultsManifest Manifest(AwayExportDto export) =>
        new(ResultsManifest.CurrentFormat, export.SessionId, export.PackageId, export.BoardHash, T.AddHours(3));

    /// <summary>An away game: started, two cells of round 1 played, a host note, a patch with its note, Red renamed, finished.</summary>
    private static AwayJournal Journal(AwayExportDto export)
    {
        var patched = export.Game.Cells.First(c => c.Round == 2);
        return new AwayJournal
        {
            SessionId = export.SessionId,
            PackageId = export.PackageId,
            StartedAt = T,
            FinishedAt = T.AddHours(2),
            Played = [new AwayPlayed(1, 0, 1, T.AddMinutes(1)), new AwayPlayed(1, 0, 2, T.AddMinutes(2))],
            Notes =
            [
                new AwayNote(Guid.Parse("11111111-1111-1111-1111-111111111111"), T.AddMinutes(3), 0, "Loud room", 1, 0, 1, null),
                new AwayNote(Guid.Parse("22222222-2222-2222-2222-222222222222"), T.AddMinutes(4), 1, "patched",
                    patched.Round, patched.TopicOrder, patched.Level, patched.QuestionId),
            ],
            Patches = [new AwayPatch(Guid.NewGuid(), T.AddMinutes(4), patched.Round, patched.TopicOrder, patched.Level, patched.QuestionId, "Patched away", null)],
            TeamNames = [new AwayTeamName(0, "Львы")],
        };
    }

    /// <summary>A prepared session with a filled board: 20 round topics and 6 final topics in the bank.</summary>
    private async Task<Guid> SessionWithBoardAsync()
    {
        await Seed.RoundTopicsAsync(20);
        for (var i = 1; i <= 6; i++) await Seed.FinalTopicAsync($"Final {i}");
        var id = await Dal.Setup.CreateSessionAsync("ru", "Away game");
        await Dal.Setup.FillRandomAsync(id, onlyEmpty: false);
        return id;
    }
}

public sealed class AwayServiceTests_SqlServer(SqlServerTestDatabase db)
    : AwayServiceTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class AwayServiceTests_PostgreSql(PostgreSqlTestDatabase db)
    : AwayServiceTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
