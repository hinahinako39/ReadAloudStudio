using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class CoachWindow : Window
{
    private readonly string source;
    private bool running;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<GrammarEdit> chosen = [];
    private CoachConnection? connection;
    private GrammarReview? review;
    public string? EditedDraft { get; private set; }

    internal CoachWindow(string source)
    {
        this.source = source;
        InitializeComponent();
        Title = Heading.Text = Tr("CoachGrammar");
        RunButton.Content = Title;
        SourceLabel.Text = Tr("CoachDraft");
        Source.Text = source;
        RefreshConnection();
        Loaded += async (_, _) => { if (connection != null) await Run(); };
        Closed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
    }

    private void RefreshConnection()
    {
        connection = null;
        review = null;
        chosen.Clear();
        Suggestions.ItemsSource = null;
        Source.Text = source;
        SourceLabel.Text = Tr("CoachDraft");
        ApplyButton.Visibility = Visibility.Collapsed;
        Notice.Foreground = (Brush)FindResource("Muted");
        Notice.Visibility = Visibility.Visible;
        Notice.Text = Tr("CoachSetupFirst");
        try { connection = CoachSettings.Read().Current(); }
        catch (InvalidOperationException ex) { Notice.Text = ex.Message; }
        Destination.Text = connection == null ? Tr("CoachUnconfigured") : connection.Provider == CoachProvider.BuiltIn ?
            connection.Provider.Label : Tr("CoachDestination", connection.Provider.Label, connection.Model, connection.ApiAddress.Authority);
        RunButton.Visibility = connection == null ? Visibility.Collapsed : Visibility.Visible;
        RunButton.Content = Title;
        if (connection != null) Notice.Text = Tr("CoachDraftScope");
    }


    private async void RunClick(object sender, RoutedEventArgs e) => await Run();

    private async Task Run()
    {
        if (connection == null || running) return;
        var token = lifetime.Token;
        running = true;
        RunButton.Visibility = Visibility.Collapsed;
        BusyBar.Visibility = Notice.Visibility = Visibility.Visible;
        Notice.Foreground = (Brush)FindResource("Muted");
        Notice.Text = Tr("CoachChecking");
        if (connection.Provider == CoachProvider.BuiltIn) Notice.Text += " " + Tr("CoachLoadingBuiltIn");
        try
        {
            var result = await ReadingCoach.Check(connection, source, LanguageCode, token);
            if (token.IsCancellationRequested) return;
            review = result;
            Suggestions.ItemsSource = result.Edits;
            ApplyButton.Visibility = result.Edits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdatePreview();
            var summary = result.Edits.Count > 0 ? Tr("CoachSelectEdits", result.Edits.Count) :
                result.Skipped == 0 ? Tr("CoachClean") : "";
            Notice.Text = (summary + (result.Skipped > 0 ? " " + Tr("CoachSkipped", result.Skipped) : "")).Trim();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (InvalidOperationException ex)
        {
            if (token.IsCancellationRequested) return;
            Notice.Text = ex.Message;
            Notice.Foreground = (Brush)FindResource("PronunciationInk");
            RunButton.Content = Tr("CoachRetry");
            RunButton.Visibility = Visibility.Visible;
        }
        finally
        {
            if (!token.IsCancellationRequested) { running = false; BusyBar.Visibility = Visibility.Collapsed; }
        }
    }

    private void ChoiceChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: GrammarEdit edit } box || review == null) return;
        if (box.IsChecked == true) chosen.Add(edit); else chosen.Remove(edit);
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (review == null) return;
        Source.Inlines.Clear();
        SourceLabel.Text = Tr(chosen.Count == 0 ? "CoachDraft" : "CoachDraftPreview");
        int cursor = 0;
        foreach (var edit in review.Edits)
        {
            Source.Inlines.Add(new Run(source[cursor..edit.Start]));
            bool apply = chosen.Contains(edit);
            Source.Inlines.Add(new Run(apply ? edit.Replacement : edit.Original) {
                Foreground = (Brush)FindResource(apply ? "Accent" : "ReviewInk"),
                Background = (Brush)FindResource(apply ? "AccentSoft" : "ReviewFill"),
                TextDecorations = TextDecorations.Underline
            });
            cursor = edit.Start + edit.Original.Length;
        }
        Source.Inlines.Add(new Run(source[cursor..]));
        ApplyButton.IsEnabled = chosen.Count > 0;
    }

    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (review == null || chosen.Count == 0) return;
        var draft = review.Apply(source, chosen);
        if (!MainWindow.ValidPracticeText(draft)) { Notice.Text = Tr("InvalidText"); return; }
        EditedDraft = draft;
        DialogResult = true;
    }
}
