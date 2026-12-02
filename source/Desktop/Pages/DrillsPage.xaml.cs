using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio.Pages;

public partial class DrillsPage : UserControl
{
    private static System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.GetCultureInfo(LanguageCode);
    private enum Stage
    {
        Listen, Read, Finished
    }
    private enum Tab { Pairs, Wordbook, Single }
    private Tab tab;
    private (DrillSet Set, int Count)[] groups = [];
    private readonly Dictionary<string, Button> buttons = [];
    private DrillSet? selected;
    private DrillPair[] pairs = [];
    private Stage stage;
    private int slot, heardRight, readRight, revision;
    private string session = "", answerId = "";
    private bool listened, playTarget, saved, working, recording, locked, hasMic;
    private bool? choice;
    private DrillGrade? grade;
    private string? loadError;
    internal string? TargetPhone { get; set; }
    internal string? RequestedSet { get; set; }
    internal DrillTurn? ReadingTurn => tab == Tab.Pairs && stage == Stage.Read && selected != null && pairs.Length > slot &&
        grade?.Reliable != true ? new(selected, pairs[slot], session, slot) : null;
    internal string? ReviewWord => tab == Tab.Wordbook ? Book.ReviewWord : null;
    internal bool ShowsWordbook => tab == Tab.Wordbook;
    internal bool CanUseSpace => tab == Tab.Wordbook ? Book.CanUseSpace : Mic.IsEnabled && Mic.Visibility == Visibility.Visible && ReadingTurn != null;
    internal Func<string[], Task<bool>>? PlayWords { get; set; }
    internal Func<string, DrillTurn, string, bool, Task>? SaveAnswer { get; set; }
    internal event Action? RecordRequested, ReplayRequested, RefreshRequested, ReloadRequested, StopRequested;
    public DrillsPage()
    {
        InitializeComponent();
        Book.RecordRequested += () => RecordRequested?.Invoke();
        Book.ReplayRequested += () => ReplayRequested?.Invoke();
        Book.HearRequested += async word => await Play([word]);
    }
    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    internal void BeginLoad(bool openWordbook)
    {
        Leave();
        tab = openWordbook ? Tab.Wordbook : Tab.Pairs;
        Book.Reset();
        loadError = null;
        NoticeText.Text = Tr("DrillLoading");
        Notice.Visibility = Show(tab == Tab.Pairs);
        Reload.Visibility = Visibility.Collapsed;
        Render();
    }
    internal void Fail(string message)
    {
        loadError = message;
        Notice.Visibility = Show(tab == Tab.Pairs);
        NoticeText.Text = Diagnostic(message);
        Reload.Visibility = Visibility.Visible;
    }
    internal void LoadedGroups(DrillSummary summary, PracticeStats stats)
    {
        groups = summary.Ranked(stats);
        Notice.Visibility = Visibility.Collapsed;
        var group = groups.Select(r => r.Set).FirstOrDefault(s => s.Id == RequestedSet) ??
            groups.Select(r => r.Set).FirstOrDefault(s => s.Contains(TargetPhone)) ?? groups.FirstOrDefault().Set;
        if (group == null)
        {
            Fail(Tr("DrillEmpty"));
            return;
        }
        Start(group);
    }
    internal void Leave()
    {
        ++revision;
        working = false;
        selected = null;
        groups = [];
        pairs = [];
        grade = null;
        buttons.Clear();
        Groups.Children.Clear();
        ErrorText.Text = "";
        TargetPhone = RequestedSet = null;
    }
    private void Start(DrillSet set)
    {
        if (tab == Tab.Pairs)
        {
            StopRequested?.Invoke();
            working = false;
        }
        selected = set;
        session = Guid.NewGuid().ToString();
        pairs = set.Pairs.Shuffle().Take(6).ToArray();
        slot = heardRight = readRight = 0;
        stage = Stage.Listen;
        ResetTurn();
        BuildList();
        Render();
    }
    private void ResetTurn()
    {
        // The pair catalogue can arrive while the wordbook is already playing its example.
        if (tab == Tab.Pairs) ++revision;
        answerId = Guid.NewGuid().ToString();
        choice = null;
        grade = null;
        listened = saved = false;
        playTarget = Random.Shared.Next(2) == 0;
        ErrorText.Text = "";
    }
    private void BuildList()
    {
        Groups.Children.Clear();
        buttons.Clear();
        foreach (var (set, count) in groups)
        {
            var label = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            PhoneticText.Render(label, set.Label + (count > 0 ? " · " + Tr("DrillErrors", count) : ""));
            string Rate(double? rate) => rate?.ToString("P0", Culture) ?? "—";
            string stats = Tr("DrillRates", Rate(set.ListenAccuracy), Rate(set.ReadAccuracy));
            var detail = new TextBlock { Text = stats, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap };
            var b = new Button
            {
                MinHeight = 46,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 2, 0, 2),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = new StackPanel { Children = { label, detail } }
            };
            b.SetResourceReference(BackgroundProperty, set.Id == selected?.Id ? "Brand.Highlight" : "Surface.Card");
            AutomationProperties.SetName(b, set.Label + " · " + stats);
            AutomationProperties.SetItemStatus(b, set.Id == selected?.Id ? Tr("DrillSelected") : "");
            if (set.LastPractised is DateOnly date)
                b.ToolTip = Tr("DrillLast", date.ToString("d", Culture));
            b.Click += (_, _) => { if (!locked && !working && (set.Id != selected?.Id || stage == Stage.Finished)) Start(set); };
            Groups.Children.Add(b);
            buttons[set.Id] = b;
        }
    }
    internal void RefreshLanguage()
    {
        if (selected != null)
            BuildList();
        else
            NoticeText.Text = loadError == null ? Tr("DrillLoading") : Diagnostic(loadError);
        Book.Render();
        Render();
    }
    internal void AudioState(bool idle, bool isRecording, bool mic)
    {
        locked = !idle;
        recording = isRecording;
        hasMic = mic;
        UpdateButtons();
    }
    internal void SetLevel(double level)
    {
        if (tab == Tab.Wordbook) Book.SetLevel(level);
        else Level.Value = level;
    }
    internal void Graded(DrillGrade result)
    {
        grade = result;
        if (result.Correct == true)
            ++readRight;
        ErrorText.Text = "";
        Render();
    }
    internal void AudioFailed(string message)
    {
        if (tab == Tab.Wordbook) { Book.AudioFailed(message); return; }
        ErrorText.Text = Diagnostic(message);
        UpdateButtons();
    }
    private void Render()
    {
        PairTab.SetResourceReference(BackgroundProperty, tab == Tab.Pairs ? "Brand.Highlight" : "Surface.Card");
        SingleTab.SetResourceReference(BackgroundProperty, tab == Tab.Single ? "Brand.Highlight" : "Surface.Card");
        BookTab.SetResourceReference(BackgroundProperty, tab == Tab.Wordbook ? "Brand.Highlight" : "Surface.Card");
        UpdateBookLabel();
        Soon.Visibility = Show(tab == Tab.Single);
        Book.Visibility = Show(tab == Tab.Wordbook);
        Spread.Visibility = Show(tab == Tab.Pairs && selected != null);
        Notice.Visibility = Show(tab == Tab.Pairs && selected == null);
        var host = tab == Tab.Wordbook ? Book.AudioSlot : PairContent;
        if (AudioSettings.Parent is Panel old && old != host)
        {
            old.Children.Remove(AudioSettings);
            host.Children.Add(AudioSettings);
        }
        if (tab != Tab.Pairs || selected == null)
        {
            UpdateButtons();
            return;
        }
        var pair = pairs[slot];
        bool listening = stage == Stage.Listen, reading = stage == Stage.Read;
        PhoneticText.Render(PairHeading, selected.Label);
        Step.Text = stage switch
        {
            Stage.Listen => Tr("DrillListenStep", slot + 1),
            Stage.Read => Tr("DrillReadStep", slot + 1),
            _ => Tr("DrillFinished")
        };
        RoundMeter.Value = stage switch
        {
            Stage.Listen => slot + (saved ? 1 : 0),
            Stage.Read => pairs.Length + slot + (grade?.Reliable == true ? 1 : 0),
            _ => pairs.Length * 2
        };
        ListenPanel.Visibility = Show(listening);
        ReadPanel.Visibility = Show(reading);
        FinishActions.Visibility = Show(stage == Stage.Finished);
        LeftWord.Text = TargetWord.Text = pair.Target;
        RightWord.Text = OtherWord.Text = pair.Contrast;
        AutomationProperties.SetName(LeftChoice, pair.Target);
        AutomationProperties.SetName(RightChoice, pair.Contrast);
        TargetIpa.Text = "/" + pair.TargetIpa + "/";
        OtherIpa.Text = "/" + pair.ContrastIpa + "/";
        bool? correct = listening && choice.HasValue ? choice == playTarget : grade?.Correct;
        string message = correct.HasValue ? Tr(correct.Value ? "DrillCorrect" : "DrillWrong") : "";
        if (listening && choice.HasValue)
            message += " · " + Tr("DrillWas", playTarget ? pair.Target : pair.Contrast);
        if (reading && grade is { Reliable: false })
            message = Tr("DrillUncertain") + " " + string.Join(" ", grade.Reasons.Select(Diagnostic));
        if (listening && slot == 5 && saved)
            message += " · " + Tr("DrillListenScore", heardRight, (heardRight / 6d).ToString("P0", Culture));
        if (stage == Stage.Finished)
            message = Tr("DrillScores", heardRight, readRight);
        Feedback.Text = message;
        string ink = correct switch
        {
            true => "Feedback.Good",
            false => "Feedback.Error",
            _ when grade is { Reliable: false } => "Feedback.Review",
            _ => "Text.Primary"
        };
        Feedback.SetResourceReference(TextBlock.ForegroundProperty, ink);
        GoodMark.Visibility = Show(correct == true && stage != Stage.Finished);
        foreach (var b in new[] { LeftChoice, RightChoice })
        {
            bool target = b == LeftChoice;
            bool answer = choice.HasValue && target == playTarget;
            bool wrong = choice.HasValue && target == choice.Value && !answer;
            b.SetResourceReference(BackgroundProperty, answer ? "Feedback.GoodSoft" : wrong ? "Feedback.ErrorSoft" : "Surface.Card");
            var label = target ? LeftWord : RightWord;
            label.SetResourceReference(TextBlock.ForegroundProperty, answer ? "Feedback.Good" : wrong ? "Feedback.Error" : "Text.Primary");
            if (wrong)
                label.SetResourceReference(TextBlock.TextDecorationsProperty, "PaperPronunciationUnderline");
            else
                label.ClearValue(TextBlock.TextDecorationsProperty);
        }
        if (reading && correct == false)
            TargetWord.SetResourceReference(TextBlock.TextDecorationsProperty, "PaperPronunciationUnderline");
        else
            TargetWord.ClearValue(TextBlock.TextDecorationsProperty);
        HandNote.Text = reading && correct == false && grade?.SoundsLike is string word ? word + "?" : "";
        if (HandNote.Text.Length > 0)
            Feedback.Text += " · " + Tr("DrillSoundsLike");
        Playback.Visibility = Show(reading && grade != null);
        Outcome.Visibility = Show(message.Length > 0);
        Next.Visibility = Show(listening && choice.HasValue || reading && grade?.Reliable == true);
        Next.Content = Tr(listening && !saved ? "ProgressRetry" : slot != 5 ? "DrillNext" : listening ? "DrillStartRead" : "DrillSummary");
        PhoneticText.Render(Tip, Tr("DrillTip_" + selected.Id));
        UpdateButtons();
    }
    private void UpdateButtons()
    {
        bool free = !locked && !working;
        Book.AudioState(free, recording && tab == Tab.Wordbook, hasMic);
        Tabs.IsEnabled = Groups.IsEnabled = AudioSettings.IsEnabled = free;
        ListenPlay.IsEnabled = free && choice == null;
        bool choosing = free && listened && choice == null;
        Choices.IsEnabled = choice.HasValue || choosing;
        Choices.IsHitTestVisible = LeftChoice.Focusable = RightChoice.Focusable = choosing;
        HearTarget.IsEnabled = HearOther.IsEnabled = Playback.IsEnabled = Next.IsEnabled = free;
        Mic.IsEnabled = ReadingTurn != null && (recording || free && hasMic);
        Mic.Content = Tr(recording ? "StopAndScore" : "StartRecording");
        Mic.Tag = FindResource(recording ? "IconStop" : "IconMic");
        Level.Visibility = Show(recording);
        Mic.ToolTip = hasMic ? null : Tr("NoMicSelected");
        ToolTipService.SetShowOnDisabled(Mic, true);
    }
    private async Task Play(string[] words, bool question = false)
    {
        if (PlayWords == null || locked || working)
            return;
        int version = revision;
        working = true;
        ErrorText.Text = "";
        UpdateButtons();
        try
        {
            bool played = await PlayWords(words);
            if (version == revision && question && played)
                listened = true;
        }
        catch (Exception e) { if (version == revision) AudioFailed(e.Message); }
        finally { if (version == revision) { working = false; UpdateButtons(); } }
    }
    private async void ListenPlayClick(object sender, RoutedEventArgs e) =>
        await Play([playTarget ? pairs[slot].Target : pairs[slot].Contrast], true);
    private async void ChooseClick(object sender, RoutedEventArgs e)
    {
        if (!listened || choice.HasValue || working || locked)
            return;
        choice = sender == LeftChoice;
        Render();
        await SaveChoice();
    }
    private async Task SaveChoice()
    {
        if (working || selected == null || choice == null || saved || SaveAnswer == null)
            return;
        int version = revision;
        working = true;
        bool correct = choice == playTarget;
        var pair = pairs[slot];
        ErrorText.Text = "";
        UpdateButtons();
        try
        {
            await SaveAnswer(answerId, new(selected, pair, session, slot), playTarget ? pair.Target : pair.Contrast, correct);
            if (version != revision)
                return;
            saved = true;
            if (correct)
                ++heardRight;
            Render();
            if (!correct && PlayWords != null)
                await PlayWords([pair.Target, pair.Contrast]);
        }
        catch (Exception e) { if (version == revision) AudioFailed(e.Message); }
        finally { if (version == revision) { working = false; Render(); } }
    }
    private void NextClick(object sender, RoutedEventArgs e)
    {
        if (locked || working)
            return;
        if (stage == Stage.Listen && !saved)
        {
            _ = SaveChoice();
            return;
        }
        if (stage == Stage.Read && grade?.Reliable != true)
            return;
        StopRequested?.Invoke();
        if (slot < 5)
            ++slot;
        else if (stage == Stage.Listen)
        {
            slot = 0;
            stage = Stage.Read;
        }
        else
        {
            stage = Stage.Finished;
            UpdateFinishedGroup();
        }
        ResetTurn();
        Render();
    }
    private void UpdateFinishedGroup()
    {
        if (selected == null)
            return;
        var updated = selected with
        {
            ListenAccuracy = heardRight / 6.0,
            ReadAccuracy = readRight / 6.0,
            CompletedToday = true,
            LastPractised = DateOnly.FromDateTime(DateTime.Now)
        };
        groups = groups.Select(row => row.Set.Id == updated.Id ? (updated, row.Count) : row).ToArray();
        selected = updated;
        BuildList();
    }
    private async void HearModelClick(object sender, RoutedEventArgs e) => await Play([sender == HearOther ? pairs[slot].Contrast : pairs[slot].Target]);
    private void MicClick(object sender, RoutedEventArgs e) => RecordRequested?.Invoke();
    private void HearMineClick(object sender, RoutedEventArgs e) => ReplayRequested?.Invoke();
    private void RefreshMicClick(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void ReloadClick(object sender, RoutedEventArgs e) => ReloadRequested?.Invoke();
    private void PairsClick(object sender, RoutedEventArgs e)
    {
        SelectTab(Tab.Pairs);
    }
    private void BookClick(object sender, RoutedEventArgs e) => SelectTab(Tab.Wordbook);
    private void SingleClick(object sender, RoutedEventArgs e)
        => SelectTab(Tab.Single);

    internal void UpdateBookLabel() => BookTab.Content = Book.DueCountValue == 0
        ? Tr("BookName") : Tr("BookTabDue", Book.DueCountValue);

    private void SelectTab(Tab destination)
    {
        StopRequested?.Invoke();
        tab = destination;
        Render();
    }
    private void AgainClick(object sender, RoutedEventArgs e)
    {
        if (selected != null)
            Start(selected);
    }
    private void ChangeClick(object sender, RoutedEventArgs e)
    {
        if (groups.Length < 2 || selected == null)
            return;
        int current = Array.FindIndex(groups, row => row.Set.Id == selected.Id);
        var next = groups[(current + 1) % groups.Length].Set;
        Start(next);
        if (buttons.TryGetValue(next.Id, out var button))
        {
            button.BringIntoView();
            button.Focus();
        }
    }
    private void PageResized(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 830;
        Spread.ColumnDefinitions[0].Width = new(3, GridUnitType.Star);
        Spread.ColumnDefinitions[1].Width = new(narrow ? 0 : 18);
        Spread.ColumnDefinitions[2].Width = new(narrow ? 0 : 7, GridUnitType.Star);
        Grid.SetRow(Paper, narrow ? 1 : 0);
        Grid.SetColumn(Paper, narrow ? 0 : 2);
        Paper.Margin = new Thickness(0, narrow ? 12 : 0, 0, 0);
        GroupScroll.MaxHeight = narrow ? 180 : 580;
    }
}
