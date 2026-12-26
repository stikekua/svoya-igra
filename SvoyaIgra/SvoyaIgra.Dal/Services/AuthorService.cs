using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Constants;

namespace SvoyaIgra.Dal.Services;

public class AuthorService : IAuthorService
{
    private readonly IDbContextFactory<SvoyaIgraDbContext> _dbContextFactory;

    public AuthorService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<IEnumerable<AuthorDto>> GetAllAuthorsAsync()
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var authors = await db.Set<Author>()
            .AsNoTracking()
            .ToListAsync();

        return authors.Select(t => t.ToDto()).ToList();
    }

    public async Task<AuthorDto?> GetAuthorAsync(int id)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var author = await db.Set<Author>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id);

        return author?.ToDto();
    }

    public async Task<AuthorDto?> GetAuthorAsync(string name)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        //case-insensitive on every provider (SQL Server already is by default, PostgreSQL is not)
        var author = await db.Set<Author>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Name.ToLower() == name.ToLower());

        return author?.ToDto();
    }

    public async Task<AuthorDto?> CreateAuthorAsync(string name)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var author = new Author
        {
            Name = name
        };
        db.Set<Author>().Add(author);
        await db.SaveChangesAsync();
        return author.ToDto();
    }

    public async Task UpdateAuthorAsync(int id, string name)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var author = await AuthorAsync(db, id);
        name = name.Trim();
        if (name.Length is 0 or > DbConstants.StringLength) throw new BankRuleException($"Имя автора: от 1 до {DbConstants.StringLength} символов");
        if (await db.Set<Author>().AnyAsync(a => a.Id != id && a.Name.ToLower() == name.ToLower())) throw new BankRuleException($"Автор «{name}» уже есть");
        author.Name = name;
        await db.SaveChangesAsync();
    }

    public async Task DeleteAuthorAsync(int id)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var author = await AuthorAsync(db, id);
        if (await db.Set<Question>().AnyAsync(q => q.AuthorId == id)) throw new BankRuleException($"У автора «{author.Name}» есть вопросы");
        foreach (var person in await db.Set<Person>().Where(p => p.AuthorId == id).ToListAsync()) person.AuthorId = null;
        db.Remove(author);
        await db.SaveChangesAsync();
    }

    private static async Task<Author> AuthorAsync(SvoyaIgraDbContext db, int id) =>
        await db.Set<Author>().FirstOrDefaultAsync(a => a.Id == id) ?? throw new BankRuleException("Этого автора больше нет в базе");

}
