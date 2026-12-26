using SvoyaIgra.Dal.Services;

namespace SvoyaIgra.Tests.Infrastructure;

/// <summary>
/// The Dal services wired the way the apps wire them (singletons over a context factory).
/// The only place tests construct services.
/// </summary>
public sealed class DalServices(TestDatabase db)
{
    public IGameService Games { get; } = new GameService(db.ContextFactory);
    public IAuthorService Authors { get; } = new AuthorService(db.ContextFactory);
    public ITopicService Topics { get; } = new TopicService(db.ContextFactory);
    public IQuestionService Questions { get; } = new QuestionService(db.ContextFactory);
    public IGameResultsService Results { get; } = new GameResultsService(db.ContextFactory);
    public ISessionSetupService Setup { get; } = new SessionSetupService(db.ContextFactory);
    public IFreshBoardService Fresh { get; } = new SessionSetupService(db.ContextFactory);
    public IAwayService Away { get; } = new AwayService(db.ContextFactory);
    public IQuestionBankService Bank { get; } = new QuestionBankService(db.ContextFactory);
}

/// <summary>Base for Dal tests: an empty database and fresh services per test.</summary>
public abstract class DalTestBase<TDb>(TDb db) : IAsyncLifetime where TDb : TestDatabase
{
    protected TDb Db { get; } = db;
    protected Seed Seed { get; } = new(db);
    protected DalServices Dal { get; } = new(db);

    public async ValueTask InitializeAsync() => await Db.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
