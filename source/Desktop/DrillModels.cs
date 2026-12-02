namespace ReadAloudStudio;

internal sealed record DrillPair(string Target, string Contrast, string TargetIpa, string ContrastIpa);
internal sealed record DrillSet(string Id, string Target, string Contrast, List<DrillPair> Pairs,
    double? ListenAccuracy, double? ReadAccuracy, DateOnly? LastPractised, bool CompletedToday)
{
    public string Label => Id == "final-td" ? UiText.Tr("DrillFinal") : $"/{Target}/ ↔ /{Contrast}/";
    internal bool Contains(string? phone) => Target == phone || Contrast == phone || Id == "final-td" && phone is "t" or "d";
}
internal sealed record DrillGrade(bool? Correct, double? Risk, string Heard, string? SoundsLike, bool Reliable, List<string> Reasons);
internal sealed record DrillTurn(DrillSet Set, DrillPair Pair, string SessionId, int Slot);
internal sealed record DrillSummary(List<DrillSet> Sets)
{
    private static readonly Dictionary<string, int> DefaultOrder = new[] { "th-s", "dh-z", "v-w", "l-n", "r-l", "long-i", "final-td" }
        .Select((id, rank) => (id, rank)).ToDictionary(entry => entry.id, entry => entry.rank);
    internal (DrillSet Set, int Count)[] Ranked(PracticeStats stats)
    {
        static string Canonical(string phone) => phone switch
        {
            "r" => "ɹ",
            "ɛ" => "e",
            _ => phone
        };
        static bool Matches(DrillSet set, string expected, string heard) =>
            set.Id == "final-td" ? expected is "t" or "d" && heard is "∅" or "sil" or "<blank>" or "missing" :
            (expected == set.Target && heard == set.Contrast) || (expected == set.Contrast && heard == set.Target);
        int Count(DrillSet set) => stats.Phonemes.Sum(phone => phone.Confusions
            .Where(c => Matches(set, Canonical(phone.Phone), Canonical(c.Heard))).Sum(c => c.Count));
        return Sets.Select(set => (Set: set, Count: Count(set))).OrderByDescending(row => row.Count)
            .ThenBy(row => DefaultOrder.GetValueOrDefault(row.Set.Id, DefaultOrder.Count)).ToArray();
    }
}
