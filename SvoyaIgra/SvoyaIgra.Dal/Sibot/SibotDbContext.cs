using Microsoft.EntityFrameworkCore;

namespace SvoyaIgra.Dal.Sibot;

/// <summary>
/// The tables of the Telegram bot, which are made and written by the bot alone. It has no migrations here, and only the columns
/// this program reads.
/// </summary>
public sealed class SibotDbContext(DbContextOptions<SibotDbContext> options) : DbContext(options)
{
    private const string Schema = "Sibot";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SibotUser>().ToTable("Users", Schema).HasKey(u => u.Id);
        modelBuilder.Entity<SibotTopic>().ToTable("Topics", Schema).HasKey(t => t.Id);
        modelBuilder.Entity<SibotTopic>().HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId);
        modelBuilder.Entity<SibotTopic>().HasMany(t => t.Questions).WithOne().HasForeignKey(q => q.TopicId);
        modelBuilder.Entity<SibotQuestion>().ToTable("Questions", Schema).HasKey(q => q.Id);
        modelBuilder.Entity<SibotQuestion>().Property(q => q.CreatedAt).HasColumnType("timestamp without time zone");
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) => throw new NotSupportedException("The bot is only read");

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The bot is only read");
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
    public DateTime CreatedAt { get; set; }
}
