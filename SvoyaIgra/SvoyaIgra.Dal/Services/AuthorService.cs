using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;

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

    public Task<AuthorDto?> UpdateAuthorAsync(int id, string name)
    {
        throw new NotImplementedException();
    }

    public Task<AuthorDto?> DeleteAuthorAsync(int id)
    {
        throw new NotImplementedException();
    }

}
