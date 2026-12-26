using Microsoft.EntityFrameworkCore;

namespace SvoyaIgra.Dal.Sibot;

/// <summary>
/// The tables of the Telegram bot, made by its own migrations. Here are only the columns this program needs, and it writes only
/// <see cref="SibotReview"/>.
/// </summary>
public sealed class SibotDbContext(DbContextOptions<SibotDbContext> options) : DbContext(options)
{
    private const string Schema = "Sibot", Timestamp = "timestamp without time zone";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SibotUser>().ToTable("Users", Schema).HasKey(u => u.Id);
        modelBuilder.Entity<SibotTopic>().ToTable("Topics", Schema).HasKey(t => t.Id);
        modelBuilder.Entity<SibotTopic>().HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId);
        modelBuilder.Entity<SibotTopic>().HasMany(t => t.Questions).WithOne().HasForeignKey(q => q.TopicId);
        modelBuilder.Entity<SibotQuestion>().ToTable("Questions", Schema).HasKey(q => q.Id);
        modelBuilder.Entity<SibotQuestion>().Property(q => q.CreatedAt).HasColumnType(Timestamp);
        modelBuilder.Entity<SibotQuestion>().HasOne(q => q.Review).WithOne().HasForeignKey<SibotReview>(r => r.QuestionId);
        modelBuilder.Entity<SibotReview>().ToTable("Reviews", Schema).HasKey(r => r.QuestionId);
        modelBuilder.Entity<SibotReview>().Property(r => r.QuestionId).ValueGeneratedNever();
        modelBuilder.Entity<SibotReview>().Property(r => r.ReviewedAt).HasColumnType(Timestamp).IsConcurrencyToken();
        modelBuilder.Entity<SibotReview>().Property(r => r.NotifiedAt).HasColumnType(Timestamp);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        CheckOnlyReviews();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        CheckOnlyReviews();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void CheckOnlyReviews()
    {
        if (ChangeTracker.Entries().Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is not SibotReview))
            throw new NotSupportedException("The questions of the bot are only read");
    }
}

/// <summary>A decision about a question; without one the question waits.</summary>
public sealed class SibotReview
{
    public const string Waiting = "waiting", Returned = "returned", Approved = "approved", Rejected = "rejected";

    public Guid QuestionId { get; set; }
    public string Status { get; set; } = null!;
    public string? Note { get; set; }
    /// <summary>UTC, like every time of the bot.</summary>
    public DateTime ReviewedAt { get; set; }
    /// <summary>When the bot told the author; null: it still has to.</summary>
    public DateTime? NotifiedAt { get; set; }
}

public sealed class SibotUser
{
    public long Id { get; set; }
    public string? Username { get; set; }
    public string? Fullname { get; set; }
}

public sealed class SibotTopic
{
    public Guid Id { get; set; }
    public long UserId { get; set; }
    public SibotUser User { get; set; } = null!;
    public string Name { get; set; } = null!;
    public short Difficulty { get; set; }
    public string Language { get; set; } = null!;
    public List<SibotQuestion> Questions { get; set; } = [];
}

public sealed class SibotQuestion
{
    public Guid Id { get; set; }
    public Guid TopicId { get; set; }
    public string Type { get; set; } = null!;
    public string? Text { get; set; }
    public short Difficulty { get; set; }
    public string Answer { get; set; } = null!;
    public string? MediaPath { get; set; }
    public string? AnswerMediaPath { get; set; }
    public string? MediaFileId { get; set; }
    public string? AnswerMediaFileId { get; set; }
    public SibotReview? Review { get; set; }
    public DateTime CreatedAt { get; set; }
}
