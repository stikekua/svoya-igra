namespace SvoyaIgra.QuestionTool.Services;

public enum Screen { Summary, Questions, Topics, Authors, Import, Media, Submissions, Agents, Games }

/// <summary>What the tree of questions shows when another screen opens it.</summary>
public sealed record QuestionFilter(string? Topic = null, int? AuthorId = null, string? AuthorName = null, bool WithoutMedia = false, bool Incomplete = false,
    bool Similar = false, bool Patched = false, bool FromAgent = false, bool Fresh = false);

/// <summary>Opens a screen from another one.</summary>
public interface INavigator
{
    Task OpenAsync(Screen screen, QuestionFilter? filter = null);
}

/// <summary>Hands the wish over to the main view model, which holds the screens and so cannot be given to them.</summary>
public sealed class Navigator : INavigator
{
    public Func<Screen, QuestionFilter?, Task> Handler { get; set; } = (_, _) => Task.CompletedTask;

    public Task OpenAsync(Screen screen, QuestionFilter? filter = null) => Handler(screen, filter);
}
