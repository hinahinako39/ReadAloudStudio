namespace ReadAloudStudio;

internal sealed class PassageReport
{
    internal sealed record Problem(string Phone, int Count, string[] Words);
    internal sealed record TrendPoint(DateTimeOffset Created, double Total);

    internal Attempt Take { get; }
    internal int LowestSection { get; }
    internal string[] FlaggedWords { get; }
    internal Problem[] Problems { get; }

    internal static bool Available(Attempt? take) => take is { SentencePractice: null, Sections.Count: >= 2 };
    internal static int ScoredSections(Attempt? take) =>
        take?.Sections.Count(s => s.Reliable && ScoreText.Value(s.Scores).HasValue) ?? 0;
    internal static bool Complete(Attempt? take) => Available(take) && take!.Reliable &&
        ScoreText.Value(take.Scores).HasValue && ScoredSections(take) == take.Sections.Count;
    internal static bool IsWhole(AttemptSummary take) => take.SentencePractice == null && take.SentenceCount >= 2;

    internal const int RpVowelCount = 20;
    internal static IReadOnlyList<string> RpPhones { get; } = Array.AsReadOnly(
        "iː ɪ e æ ɑː ɒ ɔː ʊ uː ʌ ɜː ə eɪ aɪ ɔɪ əʊ aʊ ɪə eə ʊə p b t d k ɡ f v θ ð s z ʃ ʒ h tʃ dʒ m n ŋ l ɹ j w".Split(' '));

    private static string? ExpectedPhone(Word word)
    {
        string? value = word.Candidate?.Expected switch
        {
            "ɛ" => "e", "g" => "ɡ", "r" => "ɹ", "iə" => "ɪə", "ɛə" => "eə", var phone => phone
        };
        return value != null && RpPhones.Contains(value) ? value : null;
    }

    internal PassageReport(Attempt take)
    {
        Take = take;
        var reliable = take.Sections.Select((section, index) => (section, index))
            .Where(row => row.section.Reliable).ToArray();
        LowestSection = reliable.Where(row => ScoreText.Value(row.section.Scores).HasValue)
            .OrderBy(row => row.section.Scores["total"]).Select(row => row.index).FirstOrDefault(-1);

        var marked = take.Words.Where(w => w.NeedsReview && reliable.Any(row => row.section.Contains(w.Index))).ToArray();
        FlaggedWords = marked.Select(w => w.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Problems = marked.Select(w => (Phone: ExpectedPhone(w), w.Text)).Where(w => w.Phone != null)
            .GroupBy(w => w.Phone!).Select(group => new Problem(group.Key, group.Count(),
                group.Select(w => w.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))
            .OrderByDescending(p => p.Count).ThenBy(p => p.Phone, StringComparer.Ordinal).Take(5).ToArray();
    }

    internal static double? Score(Attempt? take, string metric = "total") =>
        take is { Reliable: true } && take.Sections.Any(s => s.Reliable) ? ScoreText.Value(take.Scores, metric) : null;

    internal AttemptSummary[] EarlierTakes(IEnumerable<AttemptSummary> history)
    {
        string key = Key(Take);
        return history.Where(row => IsWhole(row) && row.Reliable && row.Total is double total && double.IsFinite(total)
                && row.Id != Take.Id && row.Created < Take.Created && Key(row) == key)
            .OrderByDescending(row => row.Created).Take(6).ToArray();
    }

    private static string Key(AttemptSummary row) => string.IsNullOrWhiteSpace(row.SentenceKey)
        ? MainWindow.SentenceKey(row.Reference) : row.SentenceKey;

    internal TrendPoint[] Trend(AttemptSummary[] earlier)
    {
        double? current = Score(Take);
        var points = earlier.Take(current.HasValue ? 5 : 6).Reverse()
            .Select(row => new TrendPoint(row.Created, row.Total!.Value)).ToList();
        if (current.HasValue) points.Add(new(Take.Created, current.Value));
        return points.ToArray();
    }
}
