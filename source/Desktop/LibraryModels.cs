using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

internal sealed record LibraryLabel(string Zh, string En)
{
    public string Display => LanguageCode == Chinese ? Zh : En;
}

internal sealed record LibraryText(string Id, LibraryLabel Title, string Body, string Category, int Level,
    string SourceType, LibraryLabel? Source, string? Sample, int SentenceCount, int WordCount, string FirstSentence,
    string Demo, double? BestTotal, DateTimeOffset? LastPracticed, Dictionary<string,int> PhoneCounts)
{
    public int Occurrences(IEnumerable<string> phones) => phones.Sum(p => PhoneCounts.GetValueOrDefault(p));
    internal static IOrderedEnumerable<LibraryText> Recommended(IEnumerable<LibraryText> texts, IReadOnlyList<string> weak) =>
        texts.OrderByDescending(t => t.Occurrences(weak)).ThenBy(t => t.Level);
}

// The single desktop window presents these titles in the library, daily sheet, history and reports.
internal static class LibraryCatalog
{
    private static Dictionary<string, LibraryText> byBody = [];
    public static string Key(string body) => body.ReplaceLineEndings("\n").Trim();
    public static void Replace(IEnumerable<LibraryText> texts) =>
        byBody = texts.GroupBy(t => Key(t.Body)).ToDictionary(g => g.Key, g => g.First());
    public static LibraryText? Find(string body) => byBody.GetValueOrDefault(Key(body));
}

internal sealed record LibrarySaved(string Id);
internal sealed record LibraryPreview(int SentenceCount, int WordCount, bool Valid);
