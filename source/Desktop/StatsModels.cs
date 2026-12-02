namespace ReadAloudStudio;

internal sealed class PracticeStats
{
    public DateTimeOffset Generated { get; set; }
    public int Days { get; set; }
    public PracticeVolume Practice { get; set; } = new();
    public List<PhonemeStats> Phonemes { get; set; } = [];
    public List<string> Weakest { get; set; } = [];
    public List<PracticeWordStats> Words { get; set; } = [];
}

internal sealed class PracticeVolume
{
    public List<PracticeDay> Daily { get; set; } = [];
    public TodayPractice Today { get; set; } = new(0, 0);
    public int Streak { get; set; }
    public int Attempts { get; set; }
    public double? AverageTotal { get; set; }
    public double? PreviousAverageTotal { get; set; }
}

internal sealed record PracticeDay(DateOnly Date, int Attempts, double Seconds, int Sentences = 0);
internal sealed record TodayPractice(int Attempts, int Sentences);
internal sealed record PhonemeConfusion(string Heard, int Count);
internal sealed record PhonemeWord(string Word, int Count);

internal sealed class PhonemeStats
{
    public string Phone { get; set; } = "";
    public int Occurrences { get; set; }
    public int Problems { get; set; }
    public double? Accuracy { get; set; }
    public double? PreviousAccuracy { get; set; }
    public double? Delta { get; set; }
    public bool Reliable { get; set; }
    public List<PhonemeConfusion> Confusions { get; set; } = [];
    public List<PhonemeWord> Words { get; set; } = [];
}

internal sealed record PracticeWordStats(string Word, int Seen, int Flagged, DateOnly LastFlagged, string? Phone);
