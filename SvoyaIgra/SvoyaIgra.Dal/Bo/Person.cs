namespace SvoyaIgra.Dal.Bo;

/// <summary>Someone who hosts, plays or writes questions; linked to their <see cref="Author"/> if they write.</summary>
public class Person
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int? AuthorId { get; set; }
}
