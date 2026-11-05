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

            modelBuilder.Entity<Topic>().ToTable("Topic", DbConstants.SchemaQBank).HasKey(x => x.Id);
            modelBuilder.Entity<Topic>().Property(x => x.Name).IsRequired().HasMaxLength(DbConstants.StringLength);
            modelBuilder.Entity<Topic>().Property(x => x.Lang).HasMaxLength(DbConstants.LangCodeLength);

            modelBuilder.Entity<Question>().ToTable("Question", DbConstants.SchemaQBank).HasKey(x => x.Id);
            modelBuilder.Entity<Question>().HasOne(q => q.Topic).WithMany(t => t.Questions).HasForeignKey(q => q.TopicId);
            modelBuilder.Entity<Question>().HasOne(q => q.Author).WithMany(a => a.Questions).HasForeignKey(q => q.AuthorId);
            modelBuilder.Entity<Question>().Property(q => q.MultimediaId).IsRequired().HasMaxLength(DbConstants.GuidLength).IsFixedLength();

            return modelBuilder;
        }

        public static ModelBuilder AddGameModel(this ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<GameSession>().ToTable("GameSessions", DbConstants.SchemaGame).HasKey(x => x.Id);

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
