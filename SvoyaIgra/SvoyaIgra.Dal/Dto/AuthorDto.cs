namespace SvoyaIgra.Dal.Dto;

public class AuthorDto
{
    public int Id { get; set; }
    public string Name { get; set; }
    /// <summary>The Telegram Id, if this author sent questions to the bot.</summary>
    public long? ExternalId { get; set; }
    public IEnumerable<QuestionDto>? Questions { get; set; }
}