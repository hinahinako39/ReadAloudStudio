using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio.Pages;

public partial class WordbookPage : UserControl
{
    private WordbookSnapshot? book;
    private WordbookEntry? card;
    private WordbookGrade? grade;
    private bool listing, idle, recording, hasMic, loading;
    private string? loadError, audioError;
    internal int DueCountValue => book?.Due.Count ?? 0;
    internal string? ReviewWord => !listing && !loading && loadError == null && grade?.Reliable != true ? card?.Word : null;
    internal bool CanUseSpace => Mic.IsEnabled && ReviewWord != null;
    internal event Action? RecordRequested, ReplayRequested, RefreshRequested;
    internal event Action<string>? HearRequested, RemoveRequested;

    public WordbookPage() => InitializeComponent();
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    internal void Reset()
    {
        book = null;
        card = null;
        grade = null;
        listing = false;
        audioError = null;
        BeginLoad();
    }

    internal void BeginLoad()
    {
        loading = true;
        loadError = null;
        Render();
    }

    internal void LoadedBook(WordbookSnapshot snapshot)
    {
        bool newDay = book?.Date != snapshot.Date;
        book = snapshot;
        loading = false;
        loadError = null;
        if (newDay || card == null || grade?.Reliable != true && !snapshot.Due.Any(w => w.Word == card.Word) ||
            !snapshot.Words.Any(w => w.Word == card.Word))
            SelectFirst();
        Render();
    }

    internal void Failed(string message)
    {
        loading = false;
        loadError = message;
        Render();
    }

    internal void Graded(WordbookGrade result)
    {
        grade = result;
        audioError = null;
        Render();
    }

    internal void AudioFailed(string message)
    {
        audioError = message;
        Render();
    }

    internal void AudioState(bool free, bool active, bool microphone)
    {
        idle = free;
        recording = active;
        hasMic = microphone;
        UpdateControls();
    }

    internal void SetLevel(double value) => Level.Value = value;

    private void SelectFirst()
    {
        card = book?.Due.FirstOrDefault();
        grade = null;
        audioError = null;
    }

    internal void Render()
    {
        Notice.Visibility = Show(loading || loadError != null || audioError != null);
        NoticeText.Text = loadError != null ? Diagnostic(loadError) : loading ? Tr("BookLoading") : Diagnostic(audioError ?? "");
        Retry.Visibility = Show(loadError != null);
        Counts.Text = book == null ? "" : Tr("BookCounts", book.Total, book.Mastered);
        ListMode.SetResourceReference(BackgroundProperty, listing ? "Brand.Highlight" : "Surface.Card");
        ReviewMode.SetResourceReference(BackgroundProperty, listing ? "Surface.Card" : "Brand.Highlight");
        ListCard.Visibility = Show(listing && book != null);
        ReviewCard.Visibility = Show(!listing && book != null);
        if (book != null && listing)
        {
            Rows.ItemsSource = book.Words.Select(w => new ListRow(w)).ToArray();
            EmptyList.Visibility = Show(book.Total == 0);
        }
        if (book != null && !listing)
        {
            Exercise.Visibility = Show(card != null);
            Empty.Visibility = Show(card == null);
            if (card != null) RenderCard(card);
            else
            {
                EmptyTitle.Text = Tr(book.ReviewedToday > 0 ? "BookFinished" : book.Total == 0 ? "BookAddedEmpty" : "BookNoDue");
                Tomorrow.Text = Tr("BookTomorrow", book.Tomorrow);
                Tomorrow.Visibility = Show(book.Total > 0 || book.ReviewedToday > 0);
            }
        }
        UpdateControls();
    }

    private void RenderCard(WordbookEntry word)
    {
        Word.Text = word.Word;
        DueCount.Text = grade?.Reliable == true
            ? Tr("BookHomeProgress", book!.ReviewedToday, book.ReviewedToday + book.Due.Count)
            : Tr("BookDueCount", book!.Due.Count);
        Ipa.Text = word.Ipa.Length > 0 ? "/" + word.Ipa.Trim('/') + "/" : "";
        Phone.Text = "/" + word.Phone + "/";
        Problem.Visibility = Show(!string.IsNullOrEmpty(word.Phone));
        Context.Visibility = Show(word.Sentence.Length > 0);
        Sentence.Inlines.Clear();
        var matches = MainWindow.Tokens.Matches(word.Sentence);
        if (word.Position >= 0 && word.Position < matches.Count)
        {
            var hit = matches[word.Position];
            Sentence.Inlines.Add(new Run(word.Sentence[..hit.Index]));
            var marked = new Run(hit.Value);
            marked.SetResourceReference(Inline.TextDecorationsProperty, "PaperPronunciationUnderline");
            marked.SetResourceReference(TextElement.ForegroundProperty, "Feedback.Error");
            Sentence.Inlines.Add(marked);
            Sentence.Inlines.Add(new Run(word.Sentence[(hit.Index + hit.Length)..]));
        }
        else Sentence.Text = word.Sentence;
        Feedback.Visibility = AfterRecording.Visibility = Show(grade != null);
        Check.Visibility = Show(grade?.Correct == true);
        Ink.Visibility = Show(grade?.Correct == false);
        Ink.Text = word.Word + "?";
        if (grade?.Correct == false)
            Word.SetResourceReference(TextBlock.TextDecorationsProperty, "PaperPronunciationUnderline");
        else Word.ClearValue(TextBlock.TextDecorationsProperty);
        Result.Text = grade switch {
            { Reliable: false } => Tr("DrillUncertain") + " " + Reasons(grade.Reasons),
            { Mastered: true } => Tr("BookMastered"),
            { Correct: true } => Tr("BookNextReview", grade.Interval),
            { Correct: false } => Tr("BookLapse"),
            _ => ""
        };
        Result.SetResourceReference(TextBlock.ForegroundProperty, grade?.Correct switch {
            true => "Feedback.Good", false => "Feedback.Error", _ => "Feedback.Review"
        });
        Next.Visibility = Show(grade?.Reliable == true);
        Next.Content = Tr(book.Due.Any(w => w.Word != word.Word) ? "BookNext" : "BookFinish");
    }

    private void UpdateControls()
    {
        Modes.IsEnabled = Rows.IsEnabled = idle && !loading;
        Hear.IsEnabled = Replay.IsEnabled = idle;
        Next.IsEnabled = idle && !loading && loadError == null;
        Mic.IsEnabled = ReviewWord != null && (recording || idle && hasMic);
        Mic.Content = Tr(recording ? "StopAndScore" : "StartRecording");
        Mic.Tag = FindResource(recording ? "IconStop" : "IconMic");
        Mic.ToolTip = hasMic ? null : Tr("NoMicSelected");
        ToolTipService.SetShowOnDisabled(Mic, true);
        Level.Visibility = Show(recording);
    }

    private sealed record ListRow(WordbookEntry Entry)
    {
        public IEnumerable<int> Dots => Enumerable.Range(1, Entry.Box);
        public string BoxLabel => Tr("BookBox", Entry.Box);
        public string DueLabel => Entry.Due is DateOnly date ? Tr("BookDate", date.ToString("d", CultureInfo.CurrentUICulture)) : Tr("BookMastered");
        public string Mistakes => Tr("BookFlags", Entry.Flagged, Entry.Lapses);
        public string RemoveName => Tr("BookRemoveWord", Entry.Word);
    }

    private void ShowReview(object s, RoutedEventArgs e) { listing = false; Render(); }
    private void ShowList(object s, RoutedEventArgs e) { listing = true; Render(); }
    private void NextClick(object s, RoutedEventArgs e) { SelectFirst(); Render(); }
    private void RecordClick(object s, RoutedEventArgs e) => RecordRequested?.Invoke();
    private void ReplayClick(object s, RoutedEventArgs e) => ReplayRequested?.Invoke();
    private void HearClick(object s, RoutedEventArgs e) { if (card != null) HearRequested?.Invoke(card.Word); }
    private void RetryClick(object s, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ListRow row }) RemoveRequested?.Invoke(row.Entry.Word);
    }
}
