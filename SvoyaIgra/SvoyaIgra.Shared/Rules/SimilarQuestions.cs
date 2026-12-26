using System.Text.RegularExpressions;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Shared.Rules;

/// <summary>What of a question of the bank says whether it is like another one.</summary>
public sealed record BankItem(int Id, string Lang, QuestionType Type, string Text, string Answer);

public enum SimilarReason { Answer, Text }

public sealed record SimilarQuestion(int Id, SimilarReason Reason);

/// <summary>
/// Questions of one language with the same answer or nearly the same text: whoever heard one knows the other. A hint, so it
/// rather shows one too many; only what says nothing by itself is left out.
/// </summary>
public static partial class SimilarQuestions
{
    /// <summary>
    /// The share of common words that makes two texts the same question. "The capital of France" and "the capital of Italy"
    /// have many too: where the answers have nothing in common the texts must be all but equal.
    /// </summary>
    private const double SameWords = 0.6, SameWordsOfOtherAnswers = 0.85;
    /// <summary>How many words it takes to judge.</summary>
    private const int FewestWords = 3;

    private static readonly HashSet<string> SaysNothing = ["да", "нет", "yes", "no", "true", "false", "правда", "ложь"];

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex InBrackets();

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")]
    private static partial Regex Word();

    /// <summary>For every question that has some: the others like it.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<SimilarQuestion>> Find(IReadOnlyList<BankItem> items)
    {
        var found = new Dictionary<int, List<SimilarQuestion>>();
        foreach (var lang in items.GroupBy(i => i.Lang))
        {
            var group = lang.ToList();
            var pairs = new HashSet<(int, int)>();
            foreach (var same in group.GroupBy(i => AnswerKey(i.Answer)).Where(g => g.Key.Length > 1 && !SaysNothing.Contains(g.Key)))
                AddPairs(same.ToList(), pairs, found);

            var texts = group.Where(i => !QuestionFiles.NeedsQuestionFile(i.Type)).Select(i => (Item: i, Words: WordsOf(i), Answer: Stems(i.Answer))).Where(t => t.Words.Count >= FewestWords).ToList();
            var withWord = new Dictionary<string, List<int>>();
            for (var i = 0; i < texts.Count; i++)
            {
                var common = new Dictionary<int, int>();
                foreach (var word in texts[i].Words)
                {
                    if (!withWord.TryGetValue(word, out var others)) withWord[word] = others = [];
                    foreach (var other in others) common[other] = common.GetValueOrDefault(other) + 1;
                    others.Add(i);
                }
                foreach (var (other, count) in common)
                {
                    var share = texts[i].Answer.Overlaps(texts[other].Answer) ? SameWords : SameWordsOfOtherAnswers;
                    if (count >= share * (texts[i].Words.Count + texts[other].Words.Count - count)) Add(texts[other].Item.Id, texts[i].Item.Id, SimilarReason.Text, pairs, found);
                }
            }
        }
        return found.ToDictionary(f => f.Key, f => (IReadOnlyList<SimilarQuestion>)f.Value.OrderBy(s => s.Reason).ThenBy(s => s.Id).ToList());
    }

    private static void AddPairs(List<BankItem> same, HashSet<(int, int)> pairs, Dictionary<int, List<SimilarQuestion>> found)
    {
        for (var i = 0; i < same.Count; i++)
            for (var j = i + 1; j < same.Count; j++) Add(same[i].Id, same[j].Id, SimilarReason.Answer, pairs, found);
    }

    private static void Add(int a, int b, SimilarReason reason, HashSet<(int, int)> pairs, Dictionary<int, List<SimilarQuestion>> found)
    {
        if (!pairs.Add((Math.Min(a, b), Math.Max(a, b)))) return;
        foreach (var (one, other) in new[] { (a, b), (b, a) })
        {
            if (!found.TryGetValue(one, out var list)) found[one] = list = [];
            list.Add(new SimilarQuestion(other, reason));
        }
    }

    private static string Plain(string text) => text.ToLowerInvariant().Replace('ё', 'е');

    /// <summary>"«Денди» (Dendy)" and "денди" are one answer.</summary>
    private static string AnswerKey(string answer) => string.Join(' ', Word().Matches(InBrackets().Replace(Plain(answer), " ")).Select(m => m.Value));

    /// <summary>Of the first letters of each word: its ending changes from text to text.</summary>
    private static HashSet<string> WordsOf(BankItem item)
    {
        var text = item.Type == QuestionType.Choice ? ChoiceQuestion.Parse(item.Text, item.Answer, out _)?.Text ?? item.Text : item.Text;
        return Stems(text);
    }

    private static HashSet<string> Stems(string text) =>
        Word().Matches(Plain(text)).Select(m => m.Value).Where(w => w.Length > 2).Select(w => w[..Math.Min(w.Length, 5)]).ToHashSet();
}
