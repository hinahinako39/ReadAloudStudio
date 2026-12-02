namespace ReadAloudStudio;

internal sealed record WordbookEntry(string Word, int Box, DateOnly? Due, DateTimeOffset Added,
    DateTimeOffset? LastReviewed, int Reviews, int Lapses, int Flagged, string Sentence, int Position, string Ipa, string? Phone);

internal sealed record WordbookSnapshot(DateOnly Date, List<WordbookEntry> Words, List<WordbookEntry> Due,
    int Total, int Mastered, int Tomorrow, int ReviewedToday);

internal sealed record WordbookGrade(string Word, bool Reliable, bool? Correct, int Box, DateOnly? Due,
    int? Interval, bool Mastered, List<string> Reasons);
