using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ReadAloudStudio;

internal enum HomeTaskKind { Finish, Retake, NewText, PhoneDrill, ReviewWords }

internal sealed record HomeTarget(string Text, string? AttemptId = null, int Index = 0, string? FirstSentence = null);
internal sealed record HomeExercise(HomeTaskKind Kind, HomeTarget Target, int Sentences, int TotalSections = 1,
    int Low = 0, int Pending = 0, double? Score = null, string Issue = "", string Phone = "", int Hits = 0,
    string Sentence = "", string SetId = "", [property: JsonIgnore] int ReviewCount = 0,
    [property: JsonIgnore] int ReviewedToday = 0);
internal sealed record HomePlan(DateOnly Date, List<HomeExercise> Items, bool IncludesDrillCatalog=false);
internal sealed record HomeReading(string Text, int Sentences, Dictionary<string, int> Phones)
{
    // /prepare supplies each word's joined British scoring IPA. Match whole inventory units before single letters.
    private static readonly Regex Units = new(@"(?:aɪə|aʊə|eɪ|aɪ|ɔɪ|əʊ|aʊ|iə|ɪə|ɛə|eə|ʊə|tʃ|dʒ|[^\sː̃ˈˌ.])(?:ː|̃)*",
        RegexOptions.Compiled);

    internal static HomeReading From(string text, PreparedReference prepared)
    {
        var counts = new Dictionary<string, int>();
        foreach (var word in prepared.Words)
            foreach (Match match in Units.Matches(word.Ipa))
            {
                string phone = match.Value switch { "ɛ" => "e", "g" => "ɡ", "r" => "ɹ", "iə" => "ɪə", "ɛə" => "eə", var raw => raw };
                counts[phone] = counts.GetValueOrDefault(phone) + 1;
            }
        return new(text, Math.Max(1, prepared.Sections.Count), counts);
    }
}

internal sealed record HomeReview(AttemptSummary Take, string? FirstSentence);
internal sealed record HomeDashboard(DateOnly Date, PracticeStats Stats, Attempt? Latest, HomeTarget Resume,
    HomePlan Plan, HashSet<HomeExercise> Completed, HomeReview[] Recent);

internal static class HomePractice
{
    internal const bool DrillsAvailable = true;
    internal static DateOnly LocalDay(AttemptSummary row) => DateOnly.FromDateTime(row.Created.LocalDateTime);
    internal static string Key(string text) => MainWindow.SentenceKey(text);
    private static int LowestSection(Attempt take) => take.Sections.Select((s, i) => (Section: s, Index: i))
        .Where(r => r.Section.Reliable && ScoreText.Value(r.Section.Scores).HasValue)
        .OrderBy(r => r.Section.Scores["total"]).Select(r => r.Index).FirstOrDefault();

    internal static HomeTarget Resume(Attempt? take, string firstSample) =>
        take == null ? new(firstSample) : new(take.Reference, take.Id, LowestSection(take));

    internal static HomePlan BuildPlan(DateOnly day, Attempt? latestPassage, IEnumerable<Attempt> week,
        IReadOnlyList<HomeReading> samples, PracticeStats stats, DrillSummary drills)
    {
        var items = new List<HomeExercise>();
        if (latestPassage != null)
        {
            var sections = latestPassage.Sections;
            int low = sections.Count(s => s.Reliable && ScoreText.Value(s.Scores) < 80);
            int pending = sections.Count(s => !s.Reliable || !ScoreText.Value(s.Scores).HasValue);
            if (low + pending > 0)
            {
                int index = sections.FindIndex(s => !s.Reliable || !ScoreText.Value(s.Scores).HasValue);
                var target = new HomeTarget(latestPassage.Reference, latestPassage.Id,
                    index >= 0 ? index : LowestSection(latestPassage), sections[0].Reference);
                items.Add(new(HomeTaskKind.Finish, target, low + pending, sections.Count, Low: low, Pending: pending));
            }
        }

        var retake = week.Where(t => LocalDay(t) >= day.AddDays(-6) && LocalDay(t) <= day)
            .OrderByDescending(t => t.Created).SelectMany(RetakeCandidates).OrderBy(task => task.Score).FirstOrDefault();
        if (retake != null) items.Add(retake);

        var weak = stats.Weakest.Take(3).ToArray();
        var best = samples.OrderByDescending(sample => weak.Sum(phone => sample.Phones.GetValueOrDefault(phone))).FirstOrDefault();
        if (best != null)
        {
            var phone = weak.Where(p => best.Phones.GetValueOrDefault(p) > 0).OrderByDescending(p => best.Phones[p]).FirstOrDefault();
            items.Add(new(HomeTaskKind.NewText, new(best.Text), best.Sentences, best.Sentences,
                Phone: phone ?? "", Hits: phone == null ? 0 : best.Phones[phone]));
        }
        return WithDrill(new(day,items),stats,drills);
    }

    internal static HomePlan WithDrill(HomePlan plan, PracticeStats stats, DrillSummary drills)
    {
        var items=plan.Items.Where(t=>t.Kind is not (HomeTaskKind.PhoneDrill or HomeTaskKind.ReviewWords)).ToList();
        var ranked=drills.Ranked(stats);
        var phone=stats.Weakest.FirstOrDefault(p=>ranked.Any(r=>r.Set.Contains(p)));
        if(DrillsAvailable && phone!=null && items.Count<4)
            items.Add(new(HomeTaskKind.PhoneDrill,new(""),0,Phone:phone,SetId:ranked.First(r=>r.Set.Contains(phone)).Set.Id));
        return new(plan.Date,items,true);
    }

    internal static HomePlan WithWordbook(HomePlan plan, WordbookSnapshot book)
    {
        var items = plan.Items.Where(item => item.Kind != HomeTaskKind.ReviewWords).ToList();
        if (book.Due.Count > 0 || book.ReviewedToday > 0)
            items.Add(new(HomeTaskKind.ReviewWords, new(""), 0, ReviewCount: book.Due.Count, ReviewedToday: book.ReviewedToday));
        return plan with { Items = items };
    }

    private static IEnumerable<HomeExercise> RetakeCandidates(Attempt take)
    {
        if (PassageReport.Available(take))
        {
            for (int i = 0; i < take.Sections.Count; i++)
            {
                var s = take.Sections[i];
                if (s.Reliable && ScoreText.Value(s.Scores) is double score && score < 70)
                    yield return Retake(new(take.Reference, take.Id, i, take.Sections[0].Reference), s.Reference, score,
                        take.Words.Skip(s.FirstWord).Take(s.WordCount));
            }
        }
        else if (take.Reliable && ScoreText.Value(take.Scores) is double score && score < 70)
        {
            var origin = take.SentencePractice;
            yield return Retake(new(origin?.Passage ?? take.Reference, take.Id, origin?.SectionIndex ?? 0),
                take.Reference, score, take.Words);
        }
    }

    private static HomeExercise Retake(HomeTarget target, string sentence, double score, IEnumerable<Word> words)
    {
        var issues = words.Where(w => w.NeedsReview).OrderByDescending(w => w.ReviewPriority)
            .Select(w => w.Text).Distinct(StringComparer.OrdinalIgnoreCase).Take(2);
        return new(HomeTaskKind.Retake, target, 1, Score: score, Issue: string.Join(", ", issues), Sentence: sentence);
    }

    internal static HashSet<HomeExercise> Completed(HomePlan plan, IEnumerable<AttemptSummary> history, IEnumerable<Attempt> passages,
        DrillSummary drills)
    {
        var texts = new HashSet<string>();
        var standalone = new HashSet<string>();
        var sections = new HashSet<(string Text, int Index)>();
        foreach (var row in history.Where(r => LocalDay(r) == plan.Date && r.Reliable))
        {
            string key = Key(row.Reference);
            texts.Add(key);
            if (row.SentencePractice is { } source) sections.Add((Key(source.Passage), source.SectionIndex));
            else if (!PassageReport.IsWhole(row)) standalone.Add(key);
        }
        foreach (var take in passages.Where(t => LocalDay(t) == plan.Date))
        {
            string key = Key(take.Reference);
            for (int i = 0; i < take.Sections.Count; i++)
            {
                var section = take.Sections[i];
                if (!section.Reliable) continue;
                sections.Add((key, i));
                texts.Add(Key(section.Reference));
            }
        }
        return plan.Items.Where(task =>
        {
            var key = Key(task.Target.Text);
            return task.Kind switch
            {
                HomeTaskKind.PhoneDrill => drills.Sets.Any(s=>s.Id==task.SetId && s.CompletedToday),
                HomeTaskKind.ReviewWords => task.ReviewCount == 0 && task.ReviewedToday > 0,
                HomeTaskKind.Retake => sections.Contains((key, task.Target.Index)) || standalone.Contains(Key(task.Sentence)),
                HomeTaskKind.NewText or HomeTaskKind.Finish => texts.Contains(key) ||
                    Enumerable.Range(0, task.TotalSections).All(i => sections.Contains((key, i))),
                _ => false
            };
        }).ToHashSet();
    }
}
