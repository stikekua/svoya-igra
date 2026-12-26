using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Shared.Rules;

/// <summary>What keeps a question from being stored in the bank; the messages are for the user of the Question tool, in Russian.</summary>
public static class QuestionCheck
{
    public static IReadOnlyList<string> ProblemsOf(TopicDifficulty kind, QuestionType type, QuestionDifficulty level, string? text, string? answer)
    {
        var problems = new List<string>();
        var (hasText, hasAnswer) = (!string.IsNullOrWhiteSpace(text), !string.IsNullOrWhiteSpace(answer));
        if (!hasText) problems.Add("нет вопроса");
        if (!hasAnswer) problems.Add("нет ответа");
        if (kind == TopicDifficulty.Final && level != QuestionDifficulty.LevelFinal) problems.Add("у вопроса финала нет цены");
        if (kind == TopicDifficulty.Round && (int)level is < 1 or > BoardRules.LevelsCount) problems.Add($"в раунде цена от 100 до {BoardRules.LevelsCount * 100}");
        if (hasText && hasAnswer && ChoiceProblem(type, text, answer) is { } problem) problems.Add(problem);
        return problems;
    }

    /// <summary>Why the options of a Choice question cannot be played; null if they can, and for the other types.</summary>
    public static string? ChoiceProblem(QuestionType type, string? text, string? answer)
    {
        if (type != QuestionType.Choice) return null;
        ChoiceQuestion.Parse(text, answer, out _, out var fault, out var optionCount);
        return fault switch
        {
            null => null,
            ChoiceFault.NoText => "над вариантами нет текста вопроса",
            ChoiceFault.OptionCount => $"вариантов {optionCount}, нужно от {ChoiceQuestion.MinOptions} до {ChoiceQuestion.MaxOptions}, каждый с новой строки: «A) …»",
            ChoiceFault.SameOptions => "два варианта одинаковые",
            ChoiceFault.AnswerFitsTwo => $"ответ «{answer?.Trim()}» подходит к двум вариантам: напишите строку правильного целиком",
            _ => $"ответ «{answer?.Trim()}» не совпадает ни с одним вариантом",
        };
    }
}
