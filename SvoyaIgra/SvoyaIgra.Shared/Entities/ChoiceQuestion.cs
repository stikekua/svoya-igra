using System.Text.RegularExpressions;

namespace SvoyaIgra.Shared.Entities;

/// <summary>Why the options of a question cannot be played.</summary>
public enum ChoiceFault { NoText, OptionCount, SameOptions, AnswerFitsTwo, AnswerFitsNone }

/// <summary>
/// The options of a Choice question. They are written in its text, as the last lines, so that everything that carries a
/// text (the bank, CSV, a text patch, an away package) carries them too:
/// <code>
/// Самая длинная река?
/// A) Нил
/// B) Амазонка
/// C) Волга
/// </code>
/// A line starts with a letter or a digit and ")" or ". ", or with "- ". The answer is the text of the right option or its mark.
/// </summary>
public sealed partial record ChoiceQuestion(string Text, IReadOnlyList<string> Options, int RightIndex)
{
    public const int MinOptions = 3, MaxOptions = 4;

    /// <summary>The letter of an option on the screens, whatever mark its line has.</summary>
    public static string Letter(int index) => ((char)('A' + index)).ToString();

    [GeneratedRegex(@"^\s*(?:(?<mark>\p{L}|\d)(?:\)|\.(?=\s))|[-–—•])\s*(?<text>\S.*?)\s*$")]
    private static partial Regex OptionLine();

    /// <summary>The question and its options, or null with the reason why they cannot be played.</summary>
    public static ChoiceQuestion? Parse(string? text, string? answer, out string? problem) => Parse(text, answer, out problem, out _, out _);

    /// <summary>The same with the kind of the reason, for a message in another language.</summary>
    public static ChoiceQuestion? Parse(string? text, string? answer, out string? problem, out ChoiceFault? fault, out int optionCount)
    {
        var lines = (text ?? "").ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var options = new List<(string Mark, string Text)>();
        while (lines.Count > 0 && OptionLine().Match(lines[^1]) is { Success: true } m)
        {
            options.Insert(0, (m.Groups["mark"].Value, m.Groups["text"].Value));
            lines.RemoveAt(lines.Count - 1);
        }
        var question = string.Join("\n", lines).Trim();

        optionCount = options.Count;
        fault = question.Length == 0 && options.Count > 0 ? ChoiceFault.NoText
            : options.Count is < MinOptions or > MaxOptions ? ChoiceFault.OptionCount
            : options.Select(o => o.Text).Distinct(StringComparer.CurrentCultureIgnoreCase).Count() < options.Count ? ChoiceFault.SameOptions
            : null;
        problem = question.Length == 0 && options.Count > 0 ? "no question text above the options"
            : options.Count is < MinOptions or > MaxOptions
                ? $"{MinOptions} or {MaxOptions} options are needed as the last lines of the text (\"A) …\"), it has {options.Count}"
            : fault == ChoiceFault.SameOptions ? "two options are the same"
            : null;
        if (problem != null) return null;

        var right = RightOption(options, (answer ?? "").Trim(), out problem);
        if (problem != null) fault = right >= 0 ? ChoiceFault.AnswerFitsTwo : ChoiceFault.AnswerFitsNone;
        return problem != null ? null : new ChoiceQuestion(question, options.Select(o => o.Text).ToList(), right);
    }

    /// <summary>What keeps a question of this type from being played; null if nothing (always for the other types).</summary>
    public static string? ProblemOf(QuestionType type, string? text, string? answer)
    {
        if (type != QuestionType.Choice) return null;
        Parse(text, answer, out var problem);
        return problem;
    }

    private static int RightOption(List<(string Mark, string Text)> options, string answer, out string? problem)
    {
        bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);
        int ByText(string t) => options.FindIndex(o => Same(o.Text, t) || Same(o.Text.TrimEnd('.'), t.TrimEnd('.')));
        int ByMark(string t) => t.Length == 0 ? -1 : options.FindIndex(o => Same(o.Mark, t));

        problem = null;
        var byText = ByText(answer);
        var byMark = ByMark(answer.TrimEnd(')', '.'));
        if (byText < 0 && byMark < 0 && OptionLine().Match(answer) is { Success: true } m) // the whole line: "B) Амазонка"
        {
            byText = ByText(m.Groups["text"].Value);
            byMark = ByMark(m.Groups["mark"].Value);
            if (byText < 0) byMark = -1; // the mark of one option with the text of none
        }
        if (byText >= 0 && byMark >= 0 && byText != byMark)
            problem = $"the answer \"{answer}\" fits two options: write the whole line of the right one";
        else if (byText < 0 && byMark < 0) problem = $"the answer \"{answer}\" is none of the options";
        return byText >= 0 ? byText : byMark;
    }
}
