namespace SvoyaIgra.Dal.Bo;

public class Author
{
    public int  Id { get; set; }
    public string Name { get; set; }
    /// <summary>The Telegram Id of who writes to the bot under whatever name.</summary>
    public long? ExternalId { get; set; }
    public IEnumerable<Question> Questions { get; set; }
}