using System.Text.RegularExpressions;
using MoodNewsGrid.Core.Interfaces;

namespace MoodNewsGrid.Infrastructure.Services;

/// <summary>Conservative textual checks, not external fact verification or semantic entailment.</summary>
public sealed partial class RegexFactChecker : IFactChecker
{
    [GeneratedRegex(@"(?<!\p{Nd})\d+(?:[.,:/–-]\d+)*(?:\s?%)?(?!\p{Nd})", RegexOptions.CultureInvariant, 100)]
    private static partial Regex NumberRegex();
    [GeneratedRegex("[«\"]([^»\"]{3,120})[»\"]", RegexOptions.CultureInvariant, 100)]
    private static partial Regex QuoteRegex();
    [GeneratedRegex(@"(?<!^)(?<![.!?]\s)\b[А-ЯЁA-Z][а-яёa-z]{2,}\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex ProperNounRegex();

    public FactCheckResult Check(string originalText, string rewrittenText)
    {
        try
        {
            var missing = new List<string>();
            var origNumbers = NumberRegex().Matches(originalText).Select(m => m.Value.Replace(" ", "")).ToHashSet();
            var newNumbers = NumberRegex().Matches(rewrittenText).Select(m => m.Value.Replace(" ", "")).ToHashSet();
            missing.AddRange(origNumbers.Except(newNumbers).Select(n => $"не найдено число: {n}"));
            missing.AddRange(newNumbers.Except(origNumbers).Select(n => $"новое число: {n}"));
            var originalQuotes = QuoteRegex().Matches(originalText).Select(m => m.Groups[1].Value.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var rewrittenQuotes = QuoteRegex().Matches(rewrittenText).Select(m => m.Groups[1].Value.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            missing.AddRange(originalQuotes.Except(rewrittenQuotes, StringComparer.OrdinalIgnoreCase).Select(q => $"не найдена цитата: «{q}»"));
            missing.AddRange(rewrittenQuotes.Except(originalQuotes, StringComparer.OrdinalIgnoreCase).Select(q => $"новая цитата: «{q}»"));
            foreach (var noun in ProperNounRegex().Matches(originalText).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!Regex.IsMatch(rewrittenText, @"\b" + Regex.Escape(noun) + @"\b",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
                    missing.Add($"не найдено имя/место: {noun}");
            return new FactCheckResult(missing.Count == 0, missing.Distinct().Take(50).ToArray());
        }
        catch (RegexMatchTimeoutException)
        {
            return new FactCheckResult(false, new[] { "Проверка текста не завершилась в допустимое время." });
        }
    }
}
