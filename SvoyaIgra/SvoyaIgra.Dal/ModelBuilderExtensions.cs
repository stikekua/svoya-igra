using SvoyaIgra.Shared.Entities;
using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Shared.Constants;

namespace SvoyaIgra.Dal
{
    public static class ModelBuilderExtensions
    {
        public static ModelBuilder AddQBankModel(this ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Author>().ToTable("Author", DbConstants.SchemaQBank).HasKey(x => x.Id);
            modelBuilder.Entity<Author>().Property(x => x.Name).IsRequired().HasMaxLength(DbConstants.StringLength);
            modelBuilder.Entity<Author>().HasIndex(x => x.ExternalId).IsUnique();

            modelBuilder.Entity<Topic>().ToTable("Topic", DbConstants.SchemaQBank).HasKey(x => x.Id);
            modelBuilder.Entity<Topic>().Property(x => x.Name).IsRequired().HasMaxLength(DbConstants.StringLength);
            modelBuilder.Entity<Topic>().Property(x => x.Lang).HasMaxLength(DbConstants.LangCodeLength);
            modelBuilder.Entity<Topic>().Property(x => x.Rounds).HasDefaultValue(TopicRounds.Any);

            modelBuilder.Entity<Question>().ToTable("Question", DbConstants.SchemaQBank).HasKey(x => x.Id);
            modelBuilder.Entity<Question>().HasOne(q => q.Topic).WithMany(t => t.Questions).HasForeignKey(q => q.TopicId);
            modelBuilder.Entity<Question>().HasOne(q => q.Author).WithMany(a => a.Questions).HasForeignKey(q => q.AuthorId);
            modelBuilder.Entity<Question>().Property(q => q.MultimediaId).IsRequired().HasMaxLength(DbConstants.GuidLength).IsFixedLength();

            // Decisions about the questions of the Telegram bot; one deleted from the bank stays decided.
            var review = modelBuilder.Entity<SibotReview>();
            review.ToTable("SibotReview", DbConstants.SchemaQBank).HasKey(x => x.SibotQuestionId);
            review.Property(x => x.SibotQuestionId).ValueGeneratedNever();
            review.Property(x => x.ContentHash).IsRequired().HasMaxLength(DbConstants.HashLength);
            review.Property(x => x.Note).HasMaxLength(DbConstants.LongLongStringLength);
            review.HasOne(x => x.Question).WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.SetNull);

            // A person who hosts, plays or writes; one person per author (SQL Server filters out NULLs itself).
            var person = modelBuilder.Entity<Person>();
            person.ToTable("Person", DbConstants.SchemaQBank).HasKey(x => x.Id);
            person.Property(x => x.Name).IsRequired().HasMaxLength(DbConstants.StringLength);
            person.HasOne<Author>().WithMany().HasForeignKey(x => x.AuthorId);
            person.HasIndex(x => x.AuthorId).IsUnique();

            return modelBuilder;
        }

        public static ModelBuilder AddGameModel(this ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<GameSession>().ToTable("GameSessions", DbConstants.SchemaGame).HasKey(x => x.Id);
            modelBuilder.Entity<GameSession>().Property(x => x.Name).HasMaxLength(DbConstants.StringLength);

            // Preparation of a game: teams, their people, the board per cell and notes; removed with their session.
            // Ids of QBank rows (people, topics, questions) have no foreign key: the schemas migrate separately.
            var team = modelBuilder.Entity<GameSessionTeam>();
            team.ToTable("GameSessionTeams", DbConstants.SchemaGame).HasKey(x => new { x.SessionId, x.Index });
            team.Property(x => x.Name).IsRequired().HasMaxLength(DbConstants.StringLength);
            team.HasOne<GameSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);

            var member = modelBuilder.Entity<GameSessionTeamMember>();
            member.ToTable("GameSessionTeamMembers", DbConstants.SchemaGame).HasKey(x => new { x.SessionId, x.Index, x.PersonId });
            member.HasOne<GameSessionTeam>().WithMany().HasForeignKey(x => new { x.SessionId, x.Index }).OnDelete(DeleteBehavior.Cascade);

            var cell = modelBuilder.Entity<GameSessionCell>();
            cell.ToTable("GameSessionCells", DbConstants.SchemaGame).HasKey(x => new { x.SessionId, x.Round, x.TopicOrder, x.Level });
            cell.Property(x => x.TextOverride).HasMaxLength(DbConstants.LongLongStringLength);
            cell.Property(x => x.AnswerOverride).HasMaxLength(DbConstants.LongLongStringLength);
            cell.HasIndex(x => x.QuestionId);
            cell.HasIndex(x => x.TopicId);
            cell.HasOne<GameSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);

            var note = modelBuilder.Entity<GameSessionNote>();
            note.ToTable("GameSessionNotes", DbConstants.SchemaGame).HasKey(x => new { x.SessionId, x.Seq });
            note.Property(x => x.Text).IsRequired().HasMaxLength(DbConstants.LongLongStringLength);
            note.HasOne<GameSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            note.HasIndex(x => new { x.SessionId, x.ExternalId }).IsUnique();

            // Results of a played game (the results file); removed with their session.
            var player = modelBuilder.Entity<GameSessionPlayer>();
            player.ToTable("GameSessionPlayers", DbConstants.SchemaGame).HasKey(x => new { x.SessionId, x.Index });
            player.Property(x => x.Name).IsRequired().HasMaxLength(DbConstants.StringLength);
            player.Property(x => x.Color).IsRequired().HasMaxLength(DbConstants.ColorLength);
            player.HasOne<GameSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);

            var scoreEvent = modelBuilder.Entity<GameScoreEvent>();
            scoreEvent.ToTable("GameScoreEvents", DbConstants.SchemaGame).HasKey(x => new { x.SessionId, x.Seq });
            scoreEvent.Property(x => x.Topic).HasMaxLength(DbConstants.StringLength);
            scoreEvent.Property(x => x.QuestionType).HasMaxLength(DbConstants.ShortStringLength);
            scoreEvent.Property(x => x.Special).HasMaxLength(DbConstants.ShortStringLength);
            scoreEvent.HasOne<GameSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);

            return modelBuilder;
        }
    }
}
