using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public enum StudioPage { Home, Practice, Drills, Progress, Library }

public partial class MainWindow : Window
{
    private enum ProgressView { History, Compare }
    private enum PracticeView { Textbook, Report }
    private PracticeView practiceView;
    private bool IsTextbook => page == StudioPage.Practice && practiceView == PracticeView.Textbook;
    private bool IsReport => page == StudioPage.Practice && practiceView == PracticeView.Report;
    private enum Phase { Preparing, Idle, OpeningMic, Recording, Assessing, AligningExample }
    internal static readonly Regex Tokens = new(@"[A-Za-z0-9]+(?:['’‘ʼ＇][A-Za-z0-9]+)*", RegexOptions.Compiled);
    private readonly EngineClient engine = new();
    private readonly AudioPlayer player;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly Stopwatch activity = new();
    private readonly Preferences prefs;
    private List<AttemptSummary> history = [];
    private InferenceDevice? currentDevice;
    private Func<string>? statusMessage;
    private string reference;
    private Attempt? attempt, left, right;
    private int word = -1, compareWord = -1, pageRevision, compareRevision, playbackRevision;
    private StudioPage page = StudioPage.Home;
    private ProgressView progressView = ProgressView.History;
    private bool IsComparing => page == StudioPage.Progress && progressView == ProgressView.Compare;
    private Phase phase = Phase.Preparing;
    private string? pendingId;
    private IRecording? capture;
    private readonly Func<string,string,IRecording> openInput;
    private bool selectingMic, settingComparison, closing;
    private List<ReadingSection> practiceSections = [], comparisonSections = [];
    private readonly Dictionary<int, Word> markedPreviewWords = [];
    private int[] reviewWords = [];
    private PreparedReference? prepared;
    private Task? preparingReference;
    private string? preparedText, preparedOwner;
    private int sectionIndex, comparisonIndex, prepareRevision;
    private const int EntireRecording = -1, CurrentSentence = -2;
    private readonly ScaleTransform workspaceScale = new();

    public MainWindow() : this(new AudioPlayer()) { }
    internal MainWindow(AudioPlayer player) : this(player,CaptureSession.Start) { }
    internal MainWindow(AudioPlayer player,Func<string,string,IRecording> openInput)
    {
        this.player=player;
        this.openInput=openInput;
        Directory.CreateDirectory(StorePaths.Root);
        Directory.CreateDirectory(System.IO.Path.Combine(StorePaths.Root, "drafts"));
        prefs = Preferences.Current;
        UiText.SetLanguage(prefs.UiLanguage);
        SourceInitialized += ThemeManager.WindowSourceInitialized;
        InitializeComponent();
        ConnectMotion();
        Masthead.LayoutTransform = BodyScroll.LayoutTransform = StatusBar.LayoutTransform = workspaceScale;
        Language = XmlLanguage.GetLanguage(UiText.LanguageCode);
        UpdateNavigation();
        RefreshModelLabel();
        reference = prefs.Reference ?? "";
        builtinVoices = WordVoice.Choices();
        SetSources(reference,[]);
        VoiceBox.SelectionChanged += VoiceChanged;
        ConnectLibrary();
        ConnectHome();
        ConnectReport();
        ConnectProgress();
        ConnectDrills();
        ConnectOnboarding();
        CompareNavigator.Step += MoveCompareSection;
        timer.Tick += TimerTick;
    }
    internal static string SentenceKey(string phrase) =>
        string.Join(" ", Tokens.Matches(phrase).Select(x => x.Value.Replace('’','\'').Replace('‘','\'').Replace('ʼ','\'').Replace('＇','\'').ToLowerInvariant()));
    private DemoVoice SelectedVoice => VoiceBox.SelectedItem as DemoVoice ?? DemoVoice.Default;
    private void VoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingVoices || VoiceBox.SelectedItem is not DemoVoice chosen) return;
        StopAudio();
        RememberSource(chosen);
        RenderFocus();
        Controls();
        Message(() => Tr("VoiceSwitched",SelectedVoice.Label));
        SavePrefs();
    }
    private void Message(Func<string> format)
    {
        statusMessage = format;
        if (!closing) Status.Text = format();
    }
    private void LanguageClick(object sender, RoutedEventArgs e)
    {
        var dialog = new LanguageWindow { Owner=this };
        if (dialog.ShowDialog() == true) ApplyUiLanguage(dialog.SelectedLanguage);
    }
    private void ApplyUiLanguage(string code)
    {
        if (code == UiText.LanguageCode) return;
        UiText.SetLanguage(code);
        prefs.UiLanguage = UiText.LanguageCode;
        Language = XmlLanguage.GetLanguage(prefs.UiLanguage);
        foreach (DemoVoice voice in VoiceBox.Items) voice.RefreshLabel();
        foreach (AttemptSummary take in CompareA.Items) take.RefreshLabel();
        UpdateNavigation();
        RefreshModelLabel();
        ShowDevice(currentDevice);
        UpdateMicLabel();
        if (componentsReady) ConfigurePassage(word >= 0 || attempt == null ? word : null);
        if (page == StudioPage.Home) HomePage.RefreshLanguage();
        RefreshExampleChoices();
        LibraryPage.RefreshLanguage();
        if (page == StudioPage.Drills) DrillsPage.RefreshLanguage();
        if (IsProgressHistory) HistoryPage.RefreshLanguage();
        if (IsReport && attempt != null) Report.RefreshLanguage(ReportTitle(attempt));
        if (IsComparing)
        {
            UpdateCompareNotice();
            if (CompareControls.Visibility == Visibility.Visible && left != null && right != null &&
                (CompareA.SelectedItem as AttemptSummary)?.Id == left.Id && (CompareB.SelectedItem as AttemptSummary)?.Id == right.Id)
                RenderCompare();
        }
        if (statusMessage != null) Status.Text = statusMessage();
        RefreshSetup();
        SavePrefs();
    }
    private async Task Safely(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) when (!closing) { Message(() => Diagnostic(e.Message)); }
        catch (Exception) when (closing) { }
    }

    private void WindowLoaded(object sender, RoutedEventArgs e)
    {
        timer.Start();
        StartOnboarding();
    }

    private async Task LoadWorkspace()
    {
        await Safely(async () => {
            try
            {
                var startupHistory = engine.History();
                var catalog = await ReadLibrary();
                if (closing) return;
                if (string.IsNullOrWhiteSpace(reference)) reference = catalog.FirstOrDefault()?.Body ?? "";
                RenderAttempt(null);
                _ = RefreshHome(startupHistory, catalog);
                await Task.WhenAll(RefreshDevices(), startupHistory);
                history = await startupHistory;
                if (Guid.TryParse(prefs.PendingId,out var recovered) && !string.IsNullOrWhiteSpace(prefs.PendingReference))
                {
                    string id=recovered.ToString();
                    if (history.Any(h=>h.Id==id))
                    {
                        await OpenAttempt(await engine.Get(id));
                        ClearPending(); SavePrefs(); Message(() => Tr("SavedScore")); return;
                    }
                    if (File.Exists(StorePaths.Draft(id)) || File.Exists(StorePaths.Audio(id)))
                    {
                        sentenceSession=await RestoreSession(prefs.PendingSentence);
                        reference=prefs.PendingReference; pendingId=id; pendingFocus=prefs.PendingWord;
                        RenderAttempt(null,0,pendingFocus);
                        Message(() => Tr("PendingRecovered")); return;
                    }
                }
                string text=reference.ReplaceLineEndings("\n").Trim();
                var last = history.FirstOrDefault(h => h.SentencePractice==null && h.Reference.ReplaceLineEndings("\n").Trim()==text);
                if (last != null) RenderAttempt(await engine.Get(last.Id));
                Message(() => MicBox.SelectedItem == null ? Tr("NoMicReady") : Tr("Ready"));
            }
            finally { phase = Phase.Idle; Controls(); }
        });
    }

    private void Controls()
    {
        bool idle = phase == Phase.Idle;
        DrillsPage.AudioState(idle,phase==Phase.Recording && drillDraft!=null,MicBox.SelectedItem!=null);
        RecordButton.IsEnabled = phase == Phase.Recording || (idle && (MicBox.SelectedItem != null || guideStep==4 && noteStep==2));
        RecordButton.Content = phase switch { Phase.Recording => Tr("StopAndScore"), Phase.OpeningMic => Tr("OpeningMic"),
            Phase.Assessing => Tr("Assessing"), _ => sentenceSession!=null ? Tr("RecordThisSentence") :
                attempt == null ? Tr("StartRecording") : Tr("ReadAgain") };
        LucideIcon.SetData(RecordButton,(Geometry)FindResource(phase==Phase.Recording ? "Lucide.Square" : "Lucide.Mic"));
        UpdateRecordMotion();
        MicMeter.Visibility = phase == Phase.Recording ? Visibility.Visible : Visibility.Collapsed;
        PlayWhole.IsEnabled = idle && attempt != null;
        PlayWhole.Visibility = attempt == null ? Visibility.Collapsed : Visibility.Visible;
        PlaySentence.IsEnabled = idle && CurrentSection?.CanPlay == true;
        PaperRows.IsEnabled = idle || phase==Phase.Recording;
        HintsToggle.IsEnabled = idle || phase==Phase.Recording;
        RefreshReadingHints();
        VoiceBox.IsEnabled = idle;
        PlayExample.Content = practiceSections.Count>1 ? Tr("DeskPassageExample") : Tr("DeskSentenceExample");
        ImportButton.IsEnabled = ChangeSentence.IsEnabled = MicrophoneMenu.IsEnabled = MicBox.IsEnabled = RefreshMic.IsEnabled = idle;
        Navigation.IsEnabled = HomePage.IsEnabled = HistoryPage.IsEnabled = ComparePage.IsEnabled = LibraryPage.IsEnabled = Editor.IsEnabled = idle;
        CoachSettingsButton.IsEnabled = idle;
        UpdateAnalysisControls();
        PlayWord.IsEnabled = idle && SelectedWord()?.CanPlay == true;
        UpdateExampleControls(idle);
        UpdateSentenceControls(idle);
        ViewReport.IsEnabled = CardReport.IsEnabled = Report.IsEnabled = idle;
        if (IsReport) Report.UpdateExampleButtons(CanPlayReportExample);
        PlayExtra.IsEnabled = idle;
        RescoreBritish.Visibility = attempt is { BritishReference: false } ? Visibility.Visible : Visibility.Collapsed;
        RescoreBritish.IsEnabled = idle;
        NextMarked.IsEnabled = idle;
        RetryButton.IsEnabled = idle && pendingId != null;
        RetryButton.Visibility = RetryButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
    }
    private async Task RefreshDevices()
    {
        List<InputDevice> devices;
        try { devices = await Task.Run(StudioAudio.Inputs); }
        catch (Exception e) { devices = []; MicBox.ToolTip = e.Message; }
        selectingMic = true;
        try
        {
            MicBox.ItemsSource = devices;
            MicBox.SelectedItem = devices.FirstOrDefault(d => d.Id == prefs.MicrophoneId)
                ?? devices.FirstOrDefault(d => d.Name.Contains("XIBERIA K03", StringComparison.OrdinalIgnoreCase))
                ?? devices.FirstOrDefault(d => d.Default) ?? devices.FirstOrDefault();
            RecordButton.ToolTip = devices.Count == 0 ? Tr("NoMicImport") : null;
            ToolTipService.SetShowOnDisabled(RecordButton,true);
        }
        finally { selectingMic = false; UpdateMicLabel(); }
        Controls();
    }
    private async void RefreshMicClick(object s, RoutedEventArgs e) => await Safely(async () => {
        await RefreshDevices();
        Message(() => MicBox.SelectedItem == null ? Tr("NoMicImport") : Tr("MicRefreshed"));
    });
    private void MicChanged(object s, SelectionChangedEventArgs e)
    {
        UpdateMicLabel();
        if (!selectingMic && prefs != null && MicBox.SelectedItem is InputDevice mic)
        { prefs.MicrophoneId = mic.Id; SavePrefs(); Controls(); }
    }
    private void UpdateMicLabel() => MicDeviceName.Text = (MicBox.SelectedItem as InputDevice)?.Name ?? Tr("NoMicSelected");
    private void SavePrefs()
    {
        try { prefs.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message(() => Tr("SavePrefsFailed",Diagnostic(e.Message))); }
    }
    private async Task LoadHistory() => history = await engine.History();
    private async Task LoadDevice() => ShowDevice((await engine.Health()).Device);
    private void ShowDevice(InferenceDevice? device)
    {
        if (device == null) return;
        currentDevice = device;
        string details = device.Kind == "cuda" ? Tr("LocalGpu", device.Name) : Tr("LocalCpu");
        if (device.Kind != "cuda" && !string.IsNullOrWhiteSpace(device.Name) && device.Name != "CPU")
            details += " · " + device.Name;
        DeviceLabel.ToolTip = string.IsNullOrWhiteSpace(device.Note) ? details : details + Environment.NewLine + Diagnostic(device.Note);
    }
    private bool ShowPage(StudioPage destination, ProgressView view = ProgressView.History) =>
        SwitchPage(destination, view, PracticeView.Textbook);

    private bool SwitchPage(StudioPage destination, ProgressView view, PracticeView practice,string? drillPhone=null,string? drillSet=null,
        bool openWordbook=false)
    {
        if (phase != Phase.Idle) return false;
        if (guideStep==4) EndGuide();
        StopAudio();
        if(page==StudioPage.Drills){DrillsPage.Leave();drillReplay=wordbookReplay=null;}
        pageRevision++; compareRevision++;
        bool different = destination != page || view != progressView || practice != practiceView;
        if (different) ClearReportHighlight();
        page = destination;
        progressView = view;
        practiceView = practice;
        if (!IsTextbook) { CancelAnalysis(); analysisKey=null; }
        else if (componentsReady) RefreshAnalysis();
        HomePage.Visibility = page == StudioPage.Home ? Visibility.Visible : Visibility.Collapsed;
        PracticePage.Visibility = IsTextbook ? Visibility.Visible : Visibility.Collapsed;
        Report.Visibility = IsReport ? Visibility.Visible : Visibility.Collapsed;
        if (!IsReport) Report.ClearAttempt();
        DrillsPage.Visibility = page == StudioPage.Drills ? Visibility.Visible : Visibility.Collapsed;
        if (componentsReady && page == StudioPage.Drills) _ = LoadDrills(drillPhone,drillSet,openWordbook);
        HistoryPage.Visibility = IsProgressHistory ? Visibility.Visible : Visibility.Collapsed;
        ComparePage.Visibility = IsComparing ? Visibility.Visible : Visibility.Collapsed;
        LibraryPage.Visibility = page == StudioPage.Library ? Visibility.Visible : Visibility.Collapsed;
        if (componentsReady && page == StudioPage.Library) _ = LoadLibraryPage();
        BodyScroll.ScrollToTop();
        ApplyPracticeScrolling();
        TrackFeedbackConnector();
        UpdateNavigation();
        if (different) AnimatePageEntry();
        if (componentsReady && page == StudioPage.Home) _ = RefreshHome();
        if (!IsProgressHistory) HistoryPage.ClearMapRequest();
        if (componentsReady && IsProgressHistory)
        {
            _ = RefreshProgressHistory();
            _ = RefreshProgressStats();
        }
        return true;
    }
    private void UpdateNavigation()
    {
        foreach (Button button in Navigation.Children)
        {
            bool active = Equals(button.Tag, page);
            if (active && navTarget != button)
            {
                navSlidePending = navTarget != null;
                navTarget = button;
            }
            button.SetResourceReference(Control.BackgroundProperty, "Surface.Transparent");
            button.SetResourceReference(Control.ForegroundProperty, active ? "Text.Primary" : "Brand.HeaderText");
            button.FontWeight = FontWeights.SemiBold;
            AutomationProperties.SetItemStatus(button, active ? Tr("ActivePage") : "");
        }
        MoveNavHighlight(navSlidePending);
    }
    private void NavigateClick(object sender, RoutedEventArgs e)
    {
        var destination = (StudioPage)((Button)sender).Tag;
        if (ShowPage(destination) && destination != StudioPage.Progress) Message(() => Tr($"Nav{destination}"));
    }
    private void EditSentenceClick(object s, RoutedEventArgs e)
    {
        if (Editor.Visibility == Visibility.Visible) Editor.Visibility = Visibility.Collapsed;
        else OpenEditor();
    }
    private void OpenEditor()
    {
        if (Editor.Visibility != Visibility.Visible)
        {
            Editor.Visibility = Visibility.Visible;
            SaveToLibrary.IsChecked = true;
            SentenceBox.Text = reference;
            SentenceBox.CaretIndex = reference.Length;
        }
        SentenceBox.Focus();
    }
    private void SentenceKeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; ApplySentence(); }
        if (e.Key == Key.Escape) { e.Handled = true; CloseEditor(); }
    }
    private void CancelEditClick(object s, RoutedEventArgs e) => CloseEditor();
    private void CloseEditor()
    {
        Editor.Visibility = Visibility.Collapsed;
        ChangeSentence.Focus();
    }
    private void ApplySentenceClick(object s, RoutedEventArgs e) => ApplySentence();
    internal static bool ValidPracticeText(string text) => text.Length <= 6000 && Regex.IsMatch(text, "[A-Za-z]");


    private void DraftChanged(object sender, TextChangedEventArgs e) => CheckGrammar.IsEnabled = ValidPracticeText(SentenceBox.Text);
    private void CoachSettingsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new CoachSettingsWindow { Owner = this };
        dialog.ShowDialog();
        RefreshModelLabel();
        LibraryPage.SetGrammar(coachSettings.CurrentProvider != null);
        RefreshAnalysis();
    }

    private void GrammarClick(object sender, RoutedEventArgs e)
    {
        if (CheckDraftGrammar(SentenceBox.Text) is { } edited)
        {
            SentenceBox.Text = edited;
            SentenceBox.Focus();
        }
    }

    private async void ApplySentence()
    {
        if (phase != Phase.Idle) return;
        var text = SentenceBox.Text.Trim();
        if (!ValidPracticeText(text)) { Message(() => Tr("InvalidText")); return; }
        if (SaveToLibrary.IsChecked == true && LibraryCatalog.Find(text) == null)
        {
            phase = Phase.Preparing; Controls();
            try
            {
                await engine.SaveText(null, "", text);
                await ReadLibrary();
                if (closing) return;
            }
            catch (Exception error) { if (!closing) Message(() => Diagnostic(error.Message)); return; }
            finally { phase = Phase.Idle; if (!closing) Controls(); }
        }
        StopAudio();
        if (reference != text)
        {
            reference = text; prefs.Reference = text;
            RestorePendingForView(); SavePrefs(); RenderAttempt(null);
        }
        CloseEditor(); Message(() => Tr("TextReady"));
    }
    private void WorkspaceSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // WPF reports client space in DIPs after the current monitor's DPI scaling.
        double width = e.NewSize.Width, height = e.NewSize.Height;
        double room = Math.Clamp(Math.Min((width - 1440) / 960, (height - 900) / 450), 0, 1);
        double scale = 1 + 0.25 * room;
        workspaceScale.ScaleX = workspaceScale.ScaleY = scale;

        double gutter = Math.Round(20 + 0.08 * Math.Max(0, width / scale - 1200));
        Masthead.Padding = new Thickness(gutter, 10, gutter, 10);
        PageFrame.Margin = new Thickness(gutter, 16, gutter, 16);
        StatusBar.Padding = new Thickness(gutter, 6, gutter, 6);
        ArrangePractice(width / scale - 2 * gutter, height / scale);
    }
    private void MastheadSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool compact = e.NewSize.Width < 1070;
        Grid.SetRow(NavRail, compact ? 1 : 0);
        Grid.SetColumn(NavRail, compact ? 0 : 1);
        Grid.SetColumnSpan(NavRail, compact ? 3 : 1);
        NavRail.Margin = compact ? new Thickness(0,5,0,0) : new Thickness(0);
        Grid.SetColumn(ModelTools, compact ? 1 : 2);
        Grid.SetColumnSpan(ModelTools, compact ? 2 : 1);
    }
    private void PageFrameSizeChanged(object s, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        ArrangePractice(e.NewSize.Width,BodyScroll.ViewportHeight);
        bool stackTakes = e.NewSize.Width < 700;
        ComparePair.Columns = stackTakes ? 1 : 2;
        CompareACard.Margin = stackTakes ? new(0) : new(0,0,7,0);
        CompareBCard.Margin = stackTakes ? new(0,10,0,0) : new(7,0,0,0);
    }

    private List<Word>? PracticeWords => attempt?.Words ?? prepared?.Words;
    private Word? SelectedWord() => PracticeWords?.ElementAtOrDefault(word);
    private ReadingSection? CurrentSection => practiceSections.ElementAtOrDefault(sectionIndex);
    private void RenderAttempt(Attempt? result, int position=0, int? selectedWord=null)
    {
        if (attempt != result)
        {
            ClearReportHighlight();
            reviewReadingHints = false;
        }
        attempt = result;
        if (result != null) reference = result.Reference;
        string owner=ExampleReference;
        bool load = preparedText != reference || preparedOwner!=owner;
        if (sourcesOwner!=owner) SetSources(owner,[]);
        if (load) { preparedText=reference; preparedOwner=owner; prepared=null; }
        sectionIndex = position;
        FullDetails.IsExpanded = false;
        ConfigurePassage(selectedWord);
        if (load && reference.Length > 0) preparingReference = LoadPrepared(reference,owner,++prepareRevision,position,selectedWord);
    }
    private async Task LoadPrepared(string text,string owner,int revision,int position,int? selected)
    {
        int generation=sourceRevision;
        try
        {
            var info=await engine.Prepare(text,owner);
            if (closing || revision!=prepareRevision) return;
            prepared=info;
            if (generation==sourceRevision) SetSources(owner,info.Examples);
            else info.Examples=importedTracks;
            if (attempt==null) {
                if (phase != Phase.Recording) sectionIndex=position;
                ConfigurePassage(phase == Phase.Recording ? Math.Max(0,followCursor) : selected);
            }
            else { RenderFocus(); Controls(); }
        }
        catch (Exception) when (closing || revision!=prepareRevision) { }
        catch (Exception e) { preparedText=null; Controls(); Message(() => Tr("PrepareFailed",Diagnostic(e.Message))); }
    }
    private void ConfigurePassage(int? selectedWord=null)
    {
        var result=attempt;
        practiceSections=result?.Sections ?? (prepared?.Sections.Count>1 ? prepared.Sections : []);
        if (phase == Phase.Recording && selectedWord is int position)
        {
            int matched = practiceSections.FindIndex(s => s.Contains(position));
            if (matched >= 0) sectionIndex = matched;
        }
        sectionIndex=Math.Clamp(sectionIndex,0,Math.Max(0,practiceSections.Count-1));
        if (selectedWord is int selected && selected >= 0 && (PracticeWords?.ElementAtOrDefault(selected)==null || CurrentSection?.Contains(selected)==false))
            selectedWord=null;
        bool passage=practiceSections.Count>0;
        OriginalSound.Visibility=TranscriptCard.Visibility=result==null ? Visibility.Collapsed : Visibility.Visible;
        PlaySentence.Visibility=FullDetails.Visibility=passage && result!=null ? Visibility.Visible : Visibility.Collapsed;
        PlayWhole.Content=result==null ? Tr("PlayOriginal") : passage ? Tr("PlayPassage") : Tr("PlaySentence");
        bool whole = sentenceSession == null && practiceSections.Count > 1;
        bool complete = whole && PassageReport.Complete(result);
        int scored = PassageReport.ScoredSections(result);
        ReportBanner.Visibility = CardReport.Visibility = complete ? Visibility.Visible : Visibility.Collapsed;
        ScoringProgress.Visibility = whole && !complete ? Visibility.Visible : Visibility.Collapsed;
        ScoringProgress.Text = Tr("PassageProgress",scored,practiceSections.Count);
        if (complete)
        {
            ScoreText.Render(PassageSummary,Tr("PassageBanner",scored,practiceSections.Count,ScoreText.First),ScoreText.Value(result!.Scores));
            PassageSummary.ToolTip = Tr("WeightedHelp");
        }
        FullText.Text=passage && result!=null ? (result.Transcript.Length>0 ? DisplayTranscript(result) : Tr("NoSpeech"))+
            (result.TextDiff.Count>0 ? Environment.NewLine+string.Join("  ·  ",result.TextDiff.Select(Diagnostic)) : "") : "";
        BuildPaper();
        RenderSection(selectedWord);
    }
    private void NextMarkedClick(object sender, RoutedEventArgs e)
    {
        if (reviewWords.Length == 0) return;
        int next = reviewWords.FirstOrDefault(position => position > word, reviewWords[0]);
        if (practiceSections.Count > 0)
            OpenPreviewWord(practiceSections.FindIndex(section => section.Contains(next)), next);
        else
        {
            StopAudio(); RenderSection(next); BringFeedbackIntoView();
        }
    }
    private void OpenPreviewWord(int section, int position)
    {
        SelectSection(section, position);
        BringFeedbackIntoView();
    }
    private void BringFeedbackIntoView()
    {
        if (phase != Phase.Idle || widePractice) return;
        if (scrollPending)
        {
            // On a single column the word details are the destination of an explicit word click.
            // Finish the sentence layout before asking the shared scroll viewer to reveal them.
            int selected = word;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(() =>
            {
                if (IsTextbook && phase == Phase.Idle && selected == word) FeedbackCard.BringIntoView();
            }));
        }
        else FeedbackCard.BringIntoView();
    }
    private Span BuildPreviewSentence(ReadingSection section, int index) =>
        AnnotatedSentence(attempt, section, index, selected =>
        {
            if (selected is int position) OpenPreviewWord(index, position);
            else SelectSection(index);
        }, item => markedPreviewWords.Add(item.Index, item),
        prepared != null || attempt != null ? RegisterPreviewHint : null);

    internal static Span AnnotatedSentence(Attempt? attempt, ReadingSection section, int index,
        Action<int?> select, Action<Word>? register = null, Action<int,Hyperlink,bool>? paperWord = null)
    {
        var span=new Span();
        string text=section.Reference;
        bool review=attempt!=null && !section.Reliable;
        string sentenceLabel=Tr("GoToSentence",index+1) + (review ? " · " + Tr(section.Status=="missing" ? "PossibleSkip" : "NeedsReview") : "");
        void AddText(string content, int? position = null)
        {
            if (content.Length==0) return;
            if (string.IsNullOrWhiteSpace(content) || (paperWord != null && position == null)) { span.Inlines.Add(new Run(content)); return; }
            var link=new Hyperlink(new Run(content)) { TextDecorations=review ? TextDecorations.Underline : null, ToolTip=sentenceLabel };
            link.SetBinding(TextElement.ForegroundProperty,new Binding(nameof(Span.Foreground)) {Source=span});
            AutomationProperties.SetName(link,sentenceLabel+" · "+content.Trim());
            link.Click+=(_,_)=>select(null);
            span.Inlines.Add(link);
            if (position is int i)
            {
                link.Focusable = i == section.FirstWord;
                paperWord?.Invoke(i,link,false);
            }
        }

        int cursor=0, wordIndex=section.FirstWord;
        if (attempt!=null || paperWord!=null)
        {
            foreach (Match token in Tokens.Matches(text))
            {
                int position=wordIndex++;
                if (!section.Contains(position)) break;
                var item=attempt?.Words.ElementAtOrDefault(position);
                if (item==null || item.Index!=position || !item.NeedsReview || (!section.Reliable && !item.Missing))
                {
                    if (paperWord != null)
                    {
                        AddText(text[cursor..token.Index]);
                        AddText(token.Value,position);
                        cursor=token.Index+token.Length;
                    }
                    continue;
                }
                AddText(text[cursor..token.Index]);
                string reason=item.Missing ? Tr("PossibleOmission") : Tr("PronunciationFlag");
                string hint=item.Candidate is { } phone
                    ? Tr("PhoneAlternative",phone.Expected,phone.Heard) : reason;
                var link=new Hyperlink(new Run(token.Value)) { FontWeight=FontWeights.Bold, ToolTip=$"{token.Value} · {hint}" };
                link.SetResourceReference(TextElement.ForegroundProperty,item.Missing ? "Feedback.Review" : "Feedback.Error");
                if (item.Missing) link.TextDecorations=TextDecorations.Strikethrough;
                else link.SetResourceReference(Inline.TextDecorationsProperty,"PaperPronunciationUnderline");
                AutomationProperties.SetName(link,Tr("SentenceNumber",index+1) + $" · {token.Value} · {reason}");
                AutomationProperties.SetHelpText(link,hint);
                if (section.Reliable && (item.CanPlay || item.Missing))
                {
                    link.Click+=(_,_)=>select(position);
                    register?.Invoke(item);
                }
                else link.Click+=(_,_)=>select(null);
                span.Inlines.Add(link);
                paperWord?.Invoke(position,link,true);
                cursor=token.Index+token.Length;
            }
        }
        AddText(text[cursor..]);
        return span;
    }
    private void SelectSection(int index, int? selectedWord=null)
    {
        if (phase is not (Phase.Idle or Phase.Recording) || index<0 || index>=practiceSections.Count || (index==sectionIndex && selectedWord==null)) return;
        StopAudio();
        if (phase == Phase.Recording)
        {
            selectedWord ??= practiceSections[index].FirstWord;
            SeekFollower(selectedWord.Value);
        }
        sectionIndex=index; RenderSection(selectedWord);
    }
    private void RenderSection(int? selectedWord=null,bool following=false)
    {
        FinishScoreAnimation();
        var result = attempt;
        var section = CurrentSection;
        var words = PracticeWords?.Where(w => section==null || section.Contains(w.Index)).ToList() ?? [];
        word = selectedWord ?? (words.Where(w => w.NeedsReview).OrderByDescending(w => w.ReviewPriority).FirstOrDefault()
              ?? words.FirstOrDefault(w => w.CanPlay) ?? words.FirstOrDefault())?.Index ?? -1;
        var transcript = section?.Transcript ?? result?.Transcript;
        Transcript.Text = result == null ? Tr("TranscriptPending") :
            string.IsNullOrWhiteSpace(transcript) ? (section==null ? Tr("NoClearSpeech") : Tr("SectionNoSpeech")) : SentenceCase(transcript);
        TextDiff.Text = result == null ? "" : string.Join("   ·   ",(section?.TextDiff ?? result.TextDiff).Select(Diagnostic));
        var extra = section?.Extra ?? result?.Extra;
        if (extra?.Count > 0) TextDiff.Text += (TextDiff.Text.Length > 0 ? "   ·   " : "") + Tr("ExtraAlignment");
        TranscriptHeading.Text = (section == null ? Tr("TranscriptTitle") : Tr("SentenceTranscript")) + (TextDiff.Text.Length > 0 ? " · " + Tr("Differences") : "");
        TextDiff.Visibility = TextDiff.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool reliable = section?.Reliable ?? result?.Reliable ?? false;
        string accent=result?.AccentLabel ?? Tr("British");
        ScoreTitle.Text = (result==null ? Tr("ReadingScore") : section==null ? Tr("SentenceScore") : Tr("NumberedScore",section.Index+1)) + " · " + accent;
        ScoreBasis.Text = (result?.BritishReference==false
            ? Tr("BasisLegacy")
            : Tr("BasisUK")) + Environment.NewLine +
            Tr("BasisModel");
        ScoreNote.Text = result == null ? Tr("ScorePending") : section?.Reliable == true
            ? Tr("SectionTime",section.Start,section.End) : reliable
            ? result.Created.ToLocalTime().ToString("MM-dd HH:mm") + "  ·  " + Tr("ElapsedScore",result.Elapsed)
            : Reasons(section?.Reasons ?? result.Reasons);
        if ((section==null ? result?.Device : section.Device) is { } used) ScoreNote.Text += "  ·  " + used.Processor;
        ScoreNote.SetResourceReference(TextBlock.ForegroundProperty, result != null && !reliable ? "Feedback.Review" : "Text.Secondary");
        ScoreMessage.Text = result == null ? Tr("ScorePending") : !reliable ? Reasons(section?.Reasons ?? result.Reasons) : "";
        ScoreMessage.Visibility = ScoreMessage.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ScoresPanel.Visibility = reliable ? Visibility.Visible : Visibility.Collapsed;
        var scores = section?.Scores ?? result?.Scores;
        void Metric(string key, TextBlock value, ProgressBar? bar = null)
        {
            double score = scores?.GetValueOrDefault(key, double.NaN) ?? double.NaN;
            bool available = double.IsFinite(score);
            value.Text = available ? score.ToString("0") : "—";
            value.SetResourceReference(TextBlock.ForegroundProperty, ScoreText.Ink(score));
            value.SetResourceReference(TextBlock.FontFamilyProperty, available ? "Font.Hand" : "Font.UI");
            if (bar == null)
            {
                TotalBadge.SetResourceReference(Border.BackgroundProperty, ScoreText.Fill(score));
                TotalRing.Visibility=available ? Visibility.Visible : Visibility.Hidden;
                return;
            }
            bar.Visibility = available ? Visibility.Visible : Visibility.Hidden;
            bar.Value = available ? score : 0;
        }
        Metric("total",Total); Metric("accuracy",Accuracy,AccuracyBar);
        Metric("fluency",Fluency,FluencyBar); Metric("prosodic",Prosody,ProsodyBar);
        PauseSummary.Text = reliable && result!=null ? PauseDescription(result,section,words) : "";
        PauseSummary.Visibility = PauseSummary.Text.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        PlayExtra.Visibility = extra?.Any(x=>x.End>x.Start)==true ? Visibility.Visible : Visibility.Collapsed;
        RefreshAnalysis();
        RenderWords(selectedWord != -1,following); RenderFocus(); DrawWave(); Controls();
    }
    private static string PauseDescription(Attempt result, ReadingSection? section, List<Word> words)
    {
        var gaps=words.Zip(words.Skip(1))
            .Where(pair=>pair.First.CanPlay && pair.Second.CanPlay && pair.Second.Index==pair.First.Index+1)
            .Select(pair=>(Before:pair.First.Text,After:pair.Second.Text,Seconds:pair.Second.Start!.Value-pair.First.End!.Value)).ToList();
        var pauses=gaps.Where(gap=>Math.Round(gap.Seconds,4)>.25).OrderByDescending(gap=>gap.Seconds).ToList();
        var lines=new List<string>();
        if (pauses.Count>0)
        {
            var longest=pauses[0];
            lines.Add(Tr("WordPauses",pauses.Count,longest.Seconds,longest.Before,longest.After));
        }
        else if (gaps.Count>0) lines.Add(Tr("NoWordPauses"));
        if (section is {Index:>0} && result.Sections.ElementAtOrDefault(section.Index-1)?.Reliable==true &&
            words.FirstOrDefault() is {CanPlay:true} first && result.Words.ElementAtOrDefault(first.Index-1) is {CanPlay:true} previous)
            lines.Add(Tr("BetweenSentences",Math.Max(0,first.Start!.Value-previous.End!.Value)));
        return string.Join(Environment.NewLine,lines);
    }
    private Button TokenButton(string text, bool selected, bool flagged, bool large, bool missing=false)
    {
        var b = new Button { Content=new TextBlock { Text=text, TextWrapping=TextWrapping.Wrap },
            Margin=new Thickness(0,0,2,2), Padding=large ? new Thickness(3,1,3,2) : new Thickness(8,3,8,3) };
        b.SetResourceReference(Control.FontFamilyProperty, "Font.Reading");
        b.SetResourceReference(Control.FontSizeProperty, large ? "FontSize.ReaderWord" : "FontSize.Heading");
        SetTokenStyle(b, selected, flagged, missing);
        AutomationProperties.SetName(b, text);
        return b;
    }
    private void SetTokenStyle(Button button, bool selected, bool flagged, bool missing)
    {
        string ink = flagged ? (missing ? "Feedback.Review" : "Feedback.Error") : "Brand.Primary";
        string fill = flagged ? (missing ? "Feedback.ReviewSoft" : "Feedback.ErrorSoft") : "Brand.Soft";
        button.SetResourceReference(Control.ForegroundProperty, flagged || selected ? ink : "Text.Primary");
        button.SetResourceReference(Control.BackgroundProperty, selected ? fill : "Surface.Transparent");
        button.SetResourceReference(Control.BorderBrushProperty, flagged && !missing ? "Feedback.ErrorMark" :
            flagged || selected ? ink : "Surface.Transparent");
        button.BorderThickness = new(0,0,0,2);
        if (button.Content is TextBlock label) label.TextDecorations = flagged && missing ? TextDecorations.Strikethrough : null;
    }
    private static string Describe(Attempt a, Word? w)
    {
        if (w == null) return a.Reliable ? Tr("SelectForAudio") : Tr("NoAlignedWord");
        if (w.Missing) return Tr("MissingFeedback");
        var section=a.SectionFor(w.Index);
        if (section?.Reliable==false) return Reasons(section.Reasons);
        if (!(section?.Reliable ?? a.Reliable)) return Tr("UnreliableFeedback");
        if (w.Guessed) return Tr("GuessedFeedback");
        if (!w.NeedsReview) return w.Observation is { } observation
            ? Tr("SoundObservation", observation.Expected, observation.Heard)
            : Tr(w.Flagged ? "UncertainFeedback" : "ClearFeedback");
        var likely = w.Candidate;
        if (likely == null) return Tr("UncertainFeedback");
        return Tr("SoundFeedback",likely.Expected,likely.Heard,ArticulationCue(likely.Expected));
    }

    internal static string ArticulationCue(string expected) => expected switch {
            "d" => Tr("CueD"),
            "t" => Tr("CueT"),
            "θ" => Tr("CueTh"),
            "ð" => Tr("CueVoicedTh"),
            "ɪ" => Tr("CueKit"),
            "iː" or "i" => Tr("CueFleece"),
            "æ" => Tr("CueTrap"),
            "ɜː" => Tr("CueNurse"),
            "ɑː" => Tr("CuePalm"),
            "ɒ" => Tr("CueLot"),
            "əʊ" => Tr("CueGoat"),
            "l" => Tr("CueL"),
            "ɹ" or "r" => Tr("CueR"),
            "v" => Tr("CueV"),
            "f" => Tr("CueF"),
            "w" => Tr("CueW"),
            "s" => Tr("CueS"),
            "z" => Tr("CueZ"),
            "ʃ" => Tr("CueSh"),
            "dʒ" or "tʃ" => Tr("CueAffricate"),
            "ʒ" => Tr("CueZh"),
            "ŋ" => Tr("CueNg"),
            _ => Tr("CueGeneral")
        };
    private void RenderFocus()
    {
        TrackFeedbackConnector();
        var w = SelectedWord();
        var section=CurrentSection;
        var target=prepared?.Words.ElementAtOrDefault(word);
        FocusWord.Text = w?.Text ?? (attempt == null ? Tr("SelectWord") : section?.Status=="missing" ? Tr("PossibleSkip") : Tr("ListenBack"));
        string? scoringIpa=attempt==null ? target?.Ipa : w?.Ipa;
        bool british = WordExampleVoice.British;
        string? demoIpa = british ? target?.BritishIpa : target?.AmericanIpa;
        PhoneticText.Render(FocusIpa, string.IsNullOrEmpty(demoIpa) ? "" : $"{(british ? Tr("UKExample") : Tr("USExample"))} /{demoIpa}/");
        FocusIpa.Visibility = FocusIpa.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        bool showTarget=attempt==null ? scoringIpa!=demoIpa : (section?.Reliable ?? attempt.Reliable);
        PhoneticText.Render(ScoringIpa, showTarget && !string.IsNullOrEmpty(scoringIpa)
            ? Tr("ScoringIpa",attempt?.AccentLabel ?? Tr("British"),scoringIpa) : "");
        ScoringIpa.Visibility = ScoringIpa.Text.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        PhoneticText.Render(FeedbackText, attempt==null ? (w?.Guessed==true ? Tr("UnknownBefore") :
            Tr("ListenBefore")) :
            w==null && section?.Reasons.Count>0 ? Reasons(section.Reasons) : Describe(attempt,w));
        RangeText.Text = w?.CanPlay==true ? w.Text + " · " + Tr("TimeRange",w.Start,w.End) :
            attempt==null ? "" : section!=null ? (section.CanPlay ? Tr("TimeRange",section.Start,section.End) : Tr("NotLocated")) : Tr("Seconds",attempt.Duration);
        bool reliable = section?.Reliable ?? attempt?.Reliable ?? false;
        bool review = attempt != null && (!reliable || w?.Missing == true);
        bool pronunciation = reliable && w?.NeedsReview == true && !review;
        FeedbackCard.SetResourceReference(Border.BackgroundProperty, pronunciation || (review && w?.Missing == true) ? "Feedback.ErrorSoft" : "Surface.Card");
        FeedbackCallout.SetResourceReference(Border.BackgroundProperty, review ? "Feedback.ReviewSoft" : pronunciation ? "Feedback.ErrorSoft" : "Surface.Soft");
        FeedbackCallout.SetResourceReference(Border.BorderBrushProperty, review ? "Feedback.Review" : pronunciation ? "Feedback.ErrorMark" : "Border.Default");
        PhoneDetails.Children.Clear();
        RenderRetake();
        PhoneDetails.Visibility = reliable && w is {Missing:false, Phones.Count:>0} ? Visibility.Visible : Visibility.Collapsed;
        if (PhoneDetails.Visibility != Visibility.Visible || w == null) return;
        foreach (var p in w.Phones.Take(30))
        {
            bool alternative = !w.Guessed && p.HasAlternative;
            bool marked = alternative && p.Problem;
            string hint = alternative ? Tr(marked ? "PhoneAlternative" : "SoundObservation",p.Expected,p.Heard) : Tr("TargetPhone",p.Expected);
            if (p.End > p.Start) hint += " · " + Tr("TimeRange",p.Start,p.End);
            var phone = new TextBlock { Text="/"+p.Expected+"/" };
            phone.SetResourceReference(TextBlock.FontFamilyProperty, "Font.IPA");
            phone.SetResourceReference(TextBlock.ForegroundProperty, marked ? "Feedback.Error" : "Text.Secondary");
            var tag = new Border { CornerRadius=new(8), Padding=new(6,2,6,2), Margin=new(0,0,4,2), ToolTip=hint, Child=phone };
            tag.SetResourceReference(Border.BackgroundProperty, marked ? "Feedback.ErrorSoft" : "Surface.Soft");
            AutomationProperties.SetName(tag, hint);
            PhoneDetails.Children.Add(tag);
        }
    }
    private void WaveSizeChanged(object s, SizeChangedEventArgs e) => DrawWave();
    private void DrawWave()
    {
        if (Wave == null) return;
        Wave.Children.Clear();
        var section=CurrentSection;
        var peaks = section?.Peaks ?? attempt?.Peaks;
        double width=Wave.ActualWidth, height=Wave.ActualHeight;
        if (width<2 || height<2) return;
        if (peaks == null || peaks.Count==0)
        {
            var baseline=new Rectangle {Width=width, Height=1};
            baseline.SetResourceReference(Shape.FillProperty, "Feedback.WaveBaseline");
            Canvas.SetTop(baseline,height*.5); Wave.Children.Add(baseline); return;
        }
        var w = SelectedWord();
        bool problem = w is { NeedsReview: true, Missing: false } && (section?.Reliable ?? attempt?.Reliable) == true;
        string selectedInk = problem ? "Feedback.ErrorMark" : "Feedback.WaveActive";
        double step=width/peaks.Count;
        for(int i=0;i<peaks.Count;i++)
        {
            double t=(section?.Start ?? 0)+(i+.5)/peaks.Count*((section?.End-section?.Start) ?? attempt!.Duration),
                   h=Math.Clamp(peaks[i]*height*.9,2,height);
            bool selected=w?.CanPlay==true && t>=w.Start && t<=w.End;
            var bar=new Rectangle {Width=Math.Max(1,step-1.5),Height=h,RadiusX=1.3,RadiusY=1.3};
            bar.SetResourceReference(Shape.FillProperty, selected ? selectedInk : "Feedback.Wave");
            Canvas.SetLeft(bar,i*step);Canvas.SetTop(bar,(height-h)*.5);Wave.Children.Add(bar);
        }
    }

    private Task<IRecording> OpenInput(InputDevice mic, string path) => Task.Run(() => openInput(mic.Id, path));

    private async void RecordClick(object s, RoutedEventArgs e) => await Safely(async () => {
        if (phase==Phase.Recording) { await FinishRecording(); return; }
        if (phase!=Phase.Idle) return;
        if (guideStep==4 && noteStep!=2) EndGuide();
        if (MicBox.SelectedItem is not InputDevice mic) { Message(()=>Tr("NoMicImport"));return; }
        StopAudio(); Editor.Visibility=Visibility.Collapsed;
        string id=Guid.NewGuid().ToString();
        phase=Phase.OpeningMic; Controls();
        try
        {
            capture=await OpenInput(mic,StorePaths.Draft(id));
            pendingFocus=sentenceSession!=null && word>=0 ? word : null;
            pendingId=id; phase=Phase.Recording; activity.Restart(); BeginFollowing(); RenderAttempt(null,0,0);
            OnGuidedCapture(id);
            Message(() => Tr("RecordingStarted"));
        }
        catch (Exception ex)
        {
            phase=Phase.Idle; Controls();
            throw new InvalidOperationException(Tr("MicOpenError"),ex);
        }
    });
    private async void TimerTick(object? s, EventArgs e)
    {
        if (closing || !componentsReady) return;
        CheckHomeClock();
        if (page==StudioPage.Drills && phase==Phase.Idle && wordbookDay!=DateOnly.FromDateTime(DateTime.Now))
            _ = RefreshWordbook();
        if (phase==Phase.Recording && capture!=null)
        {
            if(drillDraft!=null)
            {
                DrillsPage.SetLevel(Math.Sqrt(capture.Level));
                if(capture.Finished || activity.Elapsed.TotalSeconds>=StudioAudio.MaxSeconds)
                    await FinishDrillRecording();
                return;
            }
            MicMeter.Value=Math.Sqrt(capture.Level);
            PollFollower(capture.FollowAudio);
            Message(() => Tr("RecordingClock",activity.Elapsed.TotalSeconds));
            if (capture.Finished || activity.Elapsed.TotalSeconds>=StudioAudio.MaxSeconds)
                await Safely(FinishRecording);
        }
        else if (phase==Phase.Assessing)
            Message(() => Tr("AssessmentClock",activity.Elapsed.TotalSeconds));
    }
    private async Task FinishRecording()
    {
        var recording=capture;
        if (phase!=Phase.Recording || recording==null) return;
        phase=Phase.Preparing; EndFollowing(); ShowReaderHint(); Controls(); capture=null;
        try { await recording.StopAsync(); }
        catch { phase=Phase.Idle; pendingId=null; OnGuidedRecordingFailed(); throw; }
        finally { recording.Dispose(); MicMeter.Value=0; Controls(); }
        await RunAssessment();
    }
    private async void ImportClick(object s, RoutedEventArgs e) => await Safely(async () => {
        if (phase!=Phase.Idle) return;
        var pick=new OpenFileDialog {Title=Tr("ImportTitle"), Filter=Tr("WavFiles")+"|*.wav", CheckFileExists=true,
            InitialDirectory=Directory.Exists(prefs.ImportDirectory) ? prefs.ImportDirectory : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)};
        if (pick.ShowDialog(this)!=true) return;
        await ImportLearnerFile(pick.FileName);
    });
    private async Task ImportLearnerFile(string file)
    {
        StopAudio(); Editor.Visibility=Visibility.Collapsed;
        string id=Guid.NewGuid().ToString();
        phase=Phase.Preparing; Controls(); Message(() => Tr("PreparingAudio"));
        try { await Task.Run(()=>StudioAudio.Import(file,StorePaths.Draft(id))); }
        catch {phase=Phase.Idle;Controls();throw;}
        prefs.ImportDirectory=System.IO.Path.GetDirectoryName(file);
        pendingFocus=sentenceSession!=null && word>=0 ? word : null;
        pendingId=id; RenderAttempt(null,0,pendingFocus); await RunAssessment();
    }
    private async void RetryClick(object s, RoutedEventArgs e) => await Safely(RunAssessment);
    private async void RescoreBritishClick(object s, RoutedEventArgs e) => await Safely(async () => {
        if (phase!=Phase.Idle || attempt is not { BritishReference:false } original) return;
        StopAudio();
        int position=sectionIndex, selected=word;
        phase=Phase.Assessing; activity.Restart(); Controls();
        try
        {
            var result=await engine.Rescore(original.Id);
            if (closing) return;
            RenderAttempt(result,position,selected);
            ShowAssessmentMotion();
            if (result.Device?.Kind=="mixed") await LoadDevice(); else ShowDevice(result.Device);
            await LoadHistory();
            Message(() => Tr("RescoreDone"));
        }
        finally { phase=Phase.Idle; activity.Stop(); if (!closing) Controls(); }
    });
    private async Task RunAssessment()
    {
        if (pendingId==null) return;
        prefs.PendingId=pendingId; prefs.PendingReference=reference;
        prefs.PendingSentence=sentenceSession?.Origin; prefs.PendingWord=pendingFocus; SavePrefs();
        phase=Phase.Assessing; activity.Restart(); Controls();
        try
        {
            var result=await engine.Assess(pendingId,reference,sentenceSession?.Origin);
            if (closing) return;
            int? focus=pendingFocus;
            ClearPending(); SavePrefs(); RenderAttempt(result,0,focus);
            ShowAssessmentMotion();
            if(result.Device?.Kind=="mixed") await LoadDevice(); else ShowDevice(result.Device);
            await LoadHistory();
            Message(() => result.Reliable ? Tr("SavedScore") : Tr("SavedTake",Reasons(result.Reasons)));
            OnGuidedScore(result);
        }
        catch { OnGuidedRecordingFailed(); throw; }
        finally {phase=Phase.Idle;activity.Stop();if (!closing) Controls();}
    }

    private void StopAudio()
    {
        playbackRevision++;
        player.Stop();
        if (ContextNotice!=null) ContextNotice.Visibility=Visibility.Collapsed;
        if (StopSound!=null) StopSound.Visibility=Visibility.Collapsed;
    }
    private Task Play(string path, Func<string> description, double? start=null, double? end=null) =>
        PlaySound(description,()=>player.Play(path,start,end));
    private async Task PlaySound(Func<string> description, Func<Task> sound)
    {
        int revision=++playbackRevision;
        ContextNotice.Visibility=Visibility.Collapsed;
        StopSound.Visibility=Visibility.Visible; Message(() => Tr("Playing",description()));
        try { await sound(); if (revision==playbackRevision) Message(() => Tr("FinishedPlayback",description())); }
        finally { if (revision==playbackRevision) StopSound.Visibility=Visibility.Collapsed; }
    }
    private void StopSoundClick(object s,RoutedEventArgs e) {StopAudio(); Message(() => Tr("PlaybackStopped"));}
    private async void PlayWholeClick(object s,RoutedEventArgs e) => await Safely(async () => {
        if (attempt is { } take) await Play(StorePaths.Audio(take.Id),() => Tr(take.Sections.Count>0 ? "PassageAudio" : "SentenceAudio"));
    });
    private async void PlaySentenceClick(object s,RoutedEventArgs e) => await Safely(async () => {
        if (attempt!=null && CurrentSection is {CanPlay:true} section)
            await Play(StorePaths.Audio(attempt.Id),() => Tr("SentenceNumber",section.Index+1),section.Start,section.End);
    });
    private async void ExampleClick(object s,RoutedEventArgs e) => await Safely(async () => {
        if (SelectedVoice.Track is { } track)
        {
            if (sentenceSession!=null) await PlayModelSection();
            else await PlayTrack(track,() => track.Name);
            return;
        }
        var units = prepared?.Sections ?? practiceSections;
        string[] phrases = units.Count>0 ? units.Select(section=>section.Reference).ToArray() : [reference];
        await PlayDemo(phrases, () => Tr(phrases.Length>1 ? "FullPassageExample" : "FullSentenceExample"));
    });
    private async void PlayWordClick(object s,RoutedEventArgs e) => await Safely(async () => {
        if (attempt!=null && SelectedWord() is {CanPlay:true} w) await Play(StorePaths.Audio(attempt.Id),() => w.Text,w.Start,w.End);
    });
    private async void PlayWordExampleClick(object s,RoutedEventArgs e) => await Safely(async () => {
        if (SelectedWord() is not { } w) return;
        var target=prepared?.Words.ElementAtOrDefault(w.Index);
        string phones=target!=null && string.Equals(target.Text,w.Text,StringComparison.OrdinalIgnoreCase) ? target.Sapi : "";
        await PlayDemo([w.Text], () => w.Text, phones);
    });
    private async Task PlayDemo(string[] phrases, Func<string> description, string? wordPhones=null)
    {
        if (phase!=Phase.Idle || phrases.Length==0) return;
        StopAudio();
        int revision=playbackRevision+1;
        var voice=wordPhones==null ? SelectedVoice : WordExampleVoice;
        if (!await EnsureDemoVoice(voice, revision-1)) return;
        bool Current() => !closing && phase==Phase.Idle && revision==playbackRevision;
        await PlaySound(() => voice.Label+" · "+description(), async () => {
            for (int i=0; i<phrases.Length && Current(); i++)
            {
                string text=phrases[i];
                DemoAudio audio;
                try
                {
                    audio = await DemoSample(voice,text,wordPhones).Audio;
                }
                catch (Exception) when (!Current()) { return; }
                if (!Current()) return;
                if (wordPhones!=null) await player.PlayIsolated(audio);
                else await player.PlayPcm(audio.Pcm,new NAudio.Wave.WaveFormat(audio.SampleRate,16,1));
                if (Current() && i+1<phrases.Length) await Task.Delay(180);
            }
        });
    }
    private async void PlayExtraClick(object s,RoutedEventArgs e) => await Safely(async () => {
        var extra=(CurrentSection?.Extra ?? attempt?.Extra)?.FirstOrDefault(x=>x.End>x.Start);
        if (attempt!=null && extra!=null) await Play(StorePaths.Audio(attempt.Id),() => Tr("ExtraSpeech"),extra.Start,extra.End);
    });

    private async Task<bool> LoadPageHistory()
    {
        int revision = pageRevision;
        var rows = await engine.History();
        if (closing || revision != pageRevision) return false;
        history = rows;
        return true;
    }
    private async void CompareClick(object s,RoutedEventArgs e) => await Safely(async () => {
        if (!ShowPage(StudioPage.Progress, ProgressView.Compare)) return;
        CompareReference.Text=reference; CompareControls.Visibility=Visibility.Collapsed;
        if (!await LoadPageHistory()) return;
        var matching=history.Where(x=>x.SentenceKey==SentenceKey(reference)).ToList();
        if (matching.Count<2)
        {
            UpdateCompareNotice();
            Message(() => Tr("CompareWelcome"));return;
        }
        CompareControls.Visibility=Visibility.Visible; CompareEmpty.Text="";
        settingComparison=true;
        try { CompareA.ItemsSource=matching; CompareB.ItemsSource=matching;CompareA.SelectedIndex=1;CompareB.SelectedIndex=0; }
        finally { settingComparison=false; }
        comparisonIndex=sectionIndex; compareWord=word; await RefreshCompare();
    });
    private async void CompareSelectionChanged(object s,SelectionChangedEventArgs e)
    {if(!settingComparison && IsComparing) await Safely(RefreshCompare);}
    private async Task RefreshCompare()
    {
        if (CompareA.SelectedItem is not AttemptSummary a || CompareB.SelectedItem is not AttemptSummary b) return;
        StopAudio();int rev=++compareRevision;
        APlay.IsEnabled=BPlay.IsEnabled=PlayPair.IsEnabled=false;
        var pair=await Task.WhenAll(engine.Get(a.Id),engine.Get(b.Id));
        if(!IsComparing || rev!=compareRevision) return;
        left=pair[0];right=pair[1];
        if(compareWord>=left.Words.Count) compareWord=-1;
        comparisonSections=left.Sections.Count>0 ? left.Sections : right.Sections;
        int selector=compareWord>=0 ? comparisonSections.FindIndex(u=>u.Contains(compareWord)) : comparisonIndex;
        comparisonIndex=comparisonSections.Count==0 ? 0 : Math.Clamp(selector,0,comparisonSections.Count-1);
        CompareNavigator.Visibility=comparisonSections.Count==0 ? Visibility.Collapsed : Visibility.Visible;
        if(comparisonSections.Count==0 && compareWord==CurrentSentence) compareWord=EntireRecording;
        UpdateCompareNotice();
        RenderCompare();Message(() => Tr("CompareReady"));
    }
    private void UpdateCompareNotice()
    {
        var title = LibraryCatalog.Find(ExampleReference)?.Title.Display;
        CompareHeading.Text = title == null ? Tr("CompareTitle") : Tr("CompareTitle") + " · " + title;
        if (CompareControls.Visibility != Visibility.Visible)
        {
            var key = SentenceKey(reference);
            CompareEmpty.Text = Tr(history.Any(h=>h.SentenceKey==key) ? "CompareOne" : "CompareZero");
            return;
        }
        if (CompareA.SelectedItem is AttemptSummary a && CompareB.SelectedItem is AttemptSummary b)
            CompareEmpty.Text = a.Id==b.Id ? Tr("SameTake") : a.ReferenceAccent!=b.ReferenceAccent ? Tr("MixedReference") : "";
    }
    private void MoveCompareSection(int delta)
    {
        int next=comparisonIndex+delta;
        if(!IsComparing || next<0 || next>=comparisonSections.Count) return;
        StopAudio(); comparisonIndex=next; compareWord=CurrentSentence; RenderCompare();
    }
    private ReadingSection? CompareSection(Attempt a) => comparisonSections.ElementAtOrDefault(comparisonIndex) is ReadingSection chosen
        ? a.Sections.FirstOrDefault(u=>u.FirstWord==chosen.FirstWord && u.WordCount==chosen.WordCount) : null;
    private void RenderCompare()
    {
        if(left==null || right==null) return;
        CompareWords.Children.Clear();
        void Add(string title,int index)
        {
            var btn=TokenButton(title,index==compareWord,false,false);
            btn.Click+=(_,_)=>{StopAudio();compareWord=index;RenderCompare();};
            CompareWords.Children.Add(btn);
        }
        var chosen=comparisonSections.ElementAtOrDefault(comparisonIndex);
        if (chosen!=null) CompareNavigator.ShowPosition(comparisonIndex,comparisonSections.Count);
        CompareReference.Text=chosen?.Reference ?? left.Reference;
        Add(chosen==null ? Tr("WholeSentence") : Tr("WholePassage"),EntireRecording);
        if(chosen!=null) Add(Tr("ThisSentence"),CurrentSentence);
        foreach(var w in left.Words.Where(w=>chosen==null || chosen.Contains(w.Index))) Add(w.Text,w.Index);
        void Side(Attempt a,TextBlock title,TextBlock detail,Button play)
        {
            var w=a.Words.FirstOrDefault(x=>x.Index==compareWord);
            var section=compareWord==CurrentSentence ? CompareSection(a) : w!=null ? a.SectionFor(w.Index) : null;
            title.Text=compareWord==EntireRecording ? (chosen==null?Tr("WholeSentence"):Tr("WholePassage")) :
                       compareWord==CurrentSentence ? Tr("SentenceNumber",chosen!.Index+1) : w?.Text;
            string line=compareWord switch {
                EntireRecording => a.Reliable ? Tr("ScoreAndAccuracy",ScoreText.First,ScoreText.Second) : Reasons(a.Reasons),
                CurrentSentence => section==null ? Tr("NoCorrespondingSection") : section.Reliable ?
                    Tr("ComparedSection",ScoreText.First,section.Start,section.End) : Reasons(section.Reasons),
                _ => Describe(a,w)};
            string transcript=section != null ? SentenceCase(section.Transcript) : compareWord==CurrentSentence ? "" : DisplayTranscript(a);
            string description = line+(transcript.Length>0 ? Environment.NewLine+Tr("TranscriptLine",transcript) : "");
            if (compareWord == EntireRecording || compareWord == CurrentSentence)
                ScoreText.Render(detail, description, section == null ? ScoreText.Value(a.Scores) : section.Scores.GetValueOrDefault("total"),
                    ScoreText.Value(a.Scores,"accuracy"));
            else PhoneticText.Render(detail, description);
            play.IsEnabled=compareWord==EntireRecording || (compareWord==CurrentSentence ? section?.CanPlay==true : w?.CanPlay==true);
        }
        Side(left,AWord,ADetail,APlay);Side(right,BWord,BDetail,BPlay);
        PlayPair.IsEnabled=APlay.IsEnabled && BPlay.IsEnabled && left.Id!=right.Id;
    }
    private Task PlaySide(Attempt a,string sideKey)
    {
        if(compareWord==CurrentSentence)
        {
            var section=CompareSection(a);
            return section?.CanPlay==true ? Play(StorePaths.Audio(a.Id),() => Tr(sideKey)+" · "+Tr("SentenceNumber",section.Index+1),section.Start,section.End) : Task.CompletedTask;
        }
        var w=a.Words.FirstOrDefault(x=>x.Index==compareWord);
        if(compareWord>=0 && w?.CanPlay!=true) return Task.CompletedTask;
        return Play(StorePaths.Audio(a.Id),() => Tr(sideKey)+" · "+(w?.Text??Tr(a.Sections.Count>0 ? "WholePassage" : "WholeSentence")),w?.Start,w?.End);
    }
    private async void APlayClick(object s,RoutedEventArgs e) => await Safely(async()=>{if(left!=null)await PlaySide(left,"TakeA");});
    private async void BPlayClick(object s,RoutedEventArgs e) => await Safely(async()=>{if(right!=null)await PlaySide(right,"TakeB");});
    private async void PairClick(object s,RoutedEventArgs e) => await Safely(async()=>{
        if(left==null || right==null) return;
        int revision=playbackRevision+1;
        await PlaySide(left,"TakeA");
        await Task.Delay(220);
        if(IsComparing && revision==playbackRevision) await PlaySide(right,"TakeB");
    });
    private void WindowClosing(object? s, CancelEventArgs e)
    {
        if (installCancel!=null)
        {
            e.Cancel=true;
            if (!closingSetup && MessageBox.Show(this,Tr("SetupClose"),Tr("AppName"),MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                CloseAfterSetup();
            return;
        }
        if (closeAfterDrill || phase==Phase.OpeningMic || drillDraft!=null && phase==Phase.Preparing) {e.Cancel=true;return;}
        if ((phase==Phase.Recording || phase==Phase.Assessing) && MessageBox.Show(this,
            Tr("ExitConfirm"),Tr("AppName"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)
        {e.Cancel=true;return;}
        if (drillDraft!=null && phase is Phase.Preparing or Phase.Assessing)
        {
            closeAfterDrill=true;
            e.Cancel=true;
            return;
        }
        if (guideStep==4) EndGuide();
        closing=true; setupLifetime.Cancel(); Motion.PropertyChanged-=GuideMotionChanged;
        DisconnectMotion();timer.Stop();EndFollowing();CancelAnalysis();StopAudio();
        if(capture!=null)
        {
            try {capture.StopAsync().GetAwaiter().GetResult();} catch (Exception) { }
            capture.Dispose();
            if(drillDraft!=null)File.Delete(StorePaths.Draft(drillDraft));
        }
        engine.Dispose();
    }
}
