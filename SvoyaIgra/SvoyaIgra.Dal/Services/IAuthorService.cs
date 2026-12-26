using SvoyaIgra.Dal.Dto;

namespace SvoyaIgra.Dal.Services;

public interface IAuthorService
{
    public Task<IEnumerable<AuthorDto>> GetAllAuthorsAsync();

    public Task<AuthorDto?> GetAuthorAsync(int id);
    public Task<AuthorDto?> GetAuthorAsync(string name);
    public Task<AuthorDto?> CreateAuthorAsync(string name);
    /// <exception cref="BankRuleException">The name is empty, too long or taken.</exception>
    public Task UpdateAuthorAsync(int id, string name);
    /// <summary>A person who is this author stays, without the link.</summary>
    /// <exception cref="BankRuleException">There are questions by the author.</exception>
    public Task DeleteAuthorAsync(int id);
}