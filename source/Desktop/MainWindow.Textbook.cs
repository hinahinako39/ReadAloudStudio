using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private sealed record PaperLine(ReadingSection Section, Grid Row, Hyperlink Number, Border NumberBadge, StackPanel Body, TextBlock Preview, Canvas PreviewInk)
    {
        internal int HintRevision { get; set; }
    }
    private readonly List<PaperLine> paperLines = [];
    private readonly Dictionary<int, PaperWordButton> readerTokens = [];
    private (string Reference, object? Source, string Language) paperKey;
    private int activeLine = -1, highlighted = -1, paperWordCount;
    private bool widePractice, scrollPending;

    private void ArrangePractice(double width, double height)
    {
        const double minPaper = 560, gap = 32, minMargin = 280, maxMargin = 340, maxPaper = 780;
        widePractice = width >= minPaper + gap + minMargin;
        double spread = Math.Min(width, maxPaper + gap + maxMargin);
        double sidebar = Math.Clamp((spread - gap) * .31, minMargin, maxMargin);
        PracticePage.MaxWidth = widePractice ? maxPaper + gap + maxMargin : maxPaper;
        PracticePage.ColumnDefinitions[1].Width = new GridLength(widePractice ? gap : 0);
        PracticePage.ColumnDefinitions[2].Width = new GridLength(widePractice ? Math.Min(sidebar, spread - gap - minPaper) : 0);
        Grid.SetColumn(FeedbackColumn, widePractice ? 2 : 0);
        Grid.SetRow(FeedbackColumn, widePractice ? 0 : 1);
        FeedbackColumn.Margin = widePractice ? new Thickness(0,0,2,0) : new Thickness(0,20,0,0);
        var parent = widePractice ? ReaderColumn : PracticePage;
        if (AnalysisColumn.Parent != parent)
        {
            ((Panel)AnalysisColumn.Parent).Children.Remove(AnalysisColumn);
            parent.Children.Add(AnalysisColumn);
        }
        Grid.SetRow(AnalysisColumn,widePractice ? 3 : 2);
        EditorScroll.MaxHeight = widePractice ? Math.Max(80, (height - 310) * .55) : double.PositiveInfinity;
        ApplyPracticeScrolling();
        TrackFeedbackConnector();
        if (phase == Phase.Recording) RequestPaperPosition();
    }

    private void PracticePartSizeChanged(object sender, SizeChangedEventArgs e) => UpdatePaperHeight();

    private void UpdatePaperHeight()
    {
        if (RecordingDesk == null || BodyScroll.ViewportHeight <= 0) return;
        double room = BodyScroll.ViewportHeight - PageFrame.Margin.Top - PageFrame.Margin.Bottom -
            RecordingDesk.ActualHeight - RecordingDesk.Margin.Top - EditorScroll.ActualHeight - 4;
        PracticeCard.MaxHeight = widePractice ? Math.Max(145,Math.Floor(room)) : double.PositiveInfinity;
    }

    private void PositionMargin()
    {
        var shift = (System.Windows.Media.TranslateTransform)FeedbackColumn.RenderTransform;
        // Stop at the end of the article so even a sidebar taller than the viewport can be read to its bottom.
        double travel = Math.Max(0,PracticePage.ActualHeight - FeedbackColumn.ActualHeight);
        shift.Y = widePractice && IsTextbook ? Math.Clamp(BodyScroll.VerticalOffset,0,travel) : 0;
        RepositionConnector(this,EventArgs.Empty);
    }

    private void ApplyPracticeScrolling()
    {
        BodyScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        EditorScroll.VerticalScrollBarVisibility = widePractice ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        UpdatePaperHeight();
        PositionMargin();
        UpdatePaperScrollBar();
    }

    private void UpdatePaperScrollBar()
    {
        // Once a long paper clearly overflows, keep its usable width stable. WPF's Auto
        // mode otherwise remeasures every paragraph with and without the scrollbar.
        bool overflowing = paperLines.Count > EagerHintLineLimit && PaperScroll.ViewportHeight > 0 &&
            PaperScroll.ScrollableHeight > PaperScroll.ViewportHeight / 2;
        var mode = !widePractice ? ScrollBarVisibility.Disabled :
            overflowing ? ScrollBarVisibility.Visible : ScrollBarVisibility.Auto;
        if (PaperScroll.VerticalScrollBarVisibility != mode) PaperScroll.VerticalScrollBarVisibility = mode;
    }

    private void DeskMoreClick(object sender, RoutedEventArgs e)
    {
        MoreButton.ContextMenu.PlacementTarget = MoreButton;
        MoreButton.ContextMenu.IsOpen = true;
    }

    private void OpenMicrophoneClick(object sender, RoutedEventArgs e)
    {
        // Let the context menu release mouse capture before the settings popup takes it.
        MoreButton.ContextMenu.IsOpen = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(() =>
        {
            if (IsTextbook && phase == Phase.Idle && MoreButton.IsVisible) MicSettings.IsOpen = true;
        }));
    }
    private void MicrophoneOpened(object? sender, EventArgs e) => MicBox.Focus();
    private void MicrophoneKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || MicBox.IsDropDownOpen) return;
        MicSettings.IsOpen = false;
        MoreButton.Focus();
        e.Handled = true;
    }

    private void PracticeKeyDown(object sender, KeyEventArgs e)
    {
        if (HandleGuideKeys(e)) return;
        if(page==StudioPage.Drills && Keyboard.Modifiers==ModifierKeys.None && e.Key==Key.Space &&
            DrillsPage.CanUseSpace && !DrillsPage.DrillVoice.IsKeyboardFocusWithin && !DrillsPage.DrillMic.IsKeyboardFocusWithin)
        {
            e.Handled=true;if(!e.IsRepeat)_=ToggleDrillRecording();return;
        }
        if (page == StudioPage.Home && Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Space &&
            phase == Phase.Idle && HomePage.CanUseShortcut)
        {
            e.Handled = true;
            if (!e.IsRepeat) HomePage.ContinueReading();
            return;
        }
        if (!IsTextbook || Keyboard.Modifiers != ModifierKeys.None || Editor.IsKeyboardFocusWithin ||
            VoiceBox.IsKeyboardFocusWithin || MicSettings.IsOpen || MoreButton.ContextMenu.IsOpen ||
            Keyboard.FocusedElement is TextBoxBase or ComboBox) return;

        if (e.Key is Key.Left or Key.Right && (PaperRows.IsKeyboardFocusWithin || Keyboard.FocusedElement == this ||
            Keyboard.FocusedElement == RecordButton || Keyboard.FocusedElement == PracticeNav))
        {
            if (practiceSections.Count == 0 || phase is not (Phase.Idle or Phase.Recording)) return;
            bool focusOnPaper = PaperRows.IsKeyboardFocusWithin;
            SelectSection(sectionIndex + (e.Key == Key.Left ? -1 : 1));
            if (focusOnPaper) paperLines[sectionIndex].Number.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && RecordButton.IsEnabled)
        {
            // Focused actions keep their native Space activation. Paper tokens can be selected with Enter.
            if (!PaperRows.IsKeyboardFocusWithin && Keyboard.FocusedElement != PracticeNav &&
                Keyboard.FocusedElement is ButtonBase or Hyperlink) return;
            e.Handled = true;
            if (!e.IsRepeat) RecordButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private void BuildPaper()
    {
        var key = (reference, (object?)attempt ?? prepared, LanguageCode);
        if (paperKey == key) return;
        paperKey = key;
        paperWordCount = Tokens.Matches(reference).Count;
        paperLines.Clear();
        readerTokens.Clear();
        previewHints.Clear();
        hintDisplay = null;
        activeLinks = null;
        markedPreviewWords.Clear();
        PaperRows.Children.Clear();
        activeLine = highlighted = -1;
        if (practiceSections.Count == 0)
        {
            AddPaperLine(new ReadingSection { Reference=reference, WordCount=paperWordCount,
                Reliable=attempt?.Reliable ?? false, Scores=attempt?.Scores ?? [], Reasons=attempt?.Reasons ?? [] });
        }
        else foreach (var section in practiceSections) AddPaperLine(section);
        UpdatePaperIssues();
        PaperScroll.ScrollToTop();
    }

    private void AddPaperLine(ReadingSection section)
    {
        int index = paperLines.Count;
        var row = new Grid { Margin=new Thickness(0,2,0,6), UseLayoutRounding=false };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(52) });
        string jump = Tr("GoToSentence",index+1);
        var number = new Hyperlink(new Run((index+1).ToString())) { TextDecorations=null, ToolTip=jump };
        AutomationProperties.SetName(number,jump);
        number.Click += (_,_) => SelectSection(index);
        var numeral = new TextBlock(number) { HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
        var badge = new Border { CornerRadius=new CornerRadius(14), Child=numeral };
        var gutter = new Border { Style=(Style)FindResource("PaperLineNumber"), Child=badge, ToolTip=jump };
        gutter.MouseLeftButtonUp += (_,e) =>
        {
            if (e.OriginalSource is Run or Hyperlink) return;
            number.Focus();
            SelectSection(index);
            e.Handled = true;
        };
        var preview = new TextBlock { TextWrapping=TextWrapping.Wrap, LineStackingStrategy=LineStackingStrategy.BlockLineHeight };
        preview.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Reading");
        preview.Inlines.Add(BuildPreviewSentence(section,index));
        var body = new StackPanel { VerticalAlignment=VerticalAlignment.Center };
        body.Children.Add(preview);
        Grid.SetColumn(body,1);
        var marginScore = CreateMarginScore(section);
        marginScore.HorizontalAlignment = HorizontalAlignment.Right;
        marginScore.VerticalAlignment = VerticalAlignment.Top;
        marginScore.Margin = new Thickness(0,3,2,0);
        Grid.SetColumn(marginScore,2);
        row.Children.Add(gutter); row.Children.Add(body); row.Children.Add(marginScore);
        var ink = new Canvas { IsHitTestVisible=false, Focusable=false };
        Grid.SetColumn(ink,1);
        row.Children.Add(ink);
        paperLines.Add(new(section,row,number,badge,body,preview,ink));
        PaperRows.Children.Add(row);
        StylePaperLine(index,false);
    }

    private void StylePaperLine(int index, bool active)
    {
        var line = paperLines[index];
        line.NumberBadge.SetResourceReference(Border.BackgroundProperty,active ? "Brand.Primary" : "Surface.Transparent");
        line.Number.SetResourceReference(TextElement.ForegroundProperty,active ? "Brand.OnPrimary" : "Text.Tertiary");
        AutomationProperties.SetItemStatus(line.Number,active ? Tr("CurrentReadingLine") : "");
        string size = LineSize(active);
        line.Preview.SetResourceReference(TextBlock.FontSizeProperty,size);
        line.Preview.LineHeight = LineHeight(size);
        UpdatePreviewInk(index);
    }

    private void UpdatePreviewInk(int index)
    {
        var line = paperLines[index];
        line.Preview.SetResourceReference(TextBlock.ForegroundProperty,
            attempt!=null && !line.Section.Reliable ? "Feedback.Review" : index < sectionIndex ? "Text.Secondary" : "Text.Tertiary");
    }

    private string LineSize(bool active)
    {
        // The engine divides passages into units of at most 42 words. Keep a long draft at reading
        // size while awaiting those boundaries so it never flashes at the single-sentence size.
        if (attempt == null && (practiceSections.Count > 0 || prepared == null && paperWordCount > 42))
            return "FontSize.PassageReading";
        return practiceSections.Count == 0 || active ? "FontSize.ReaderWord" : "FontSize.Preview";
    }
    private double LineHeight(string sizeKey) => Math.Ceiling((double)FindResource(sizeKey) * 1.5);

    private void UpdatePaperIssues()
    {
        reviewWords = markedPreviewWords.Keys.Order().ToArray();
        NextMarked.Visibility = reviewWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextMarked.Content = Tr(reviewWords.Length == 1 ? "ViewFlag" : "NextFlag");
        IssueSummary.Visibility = attempt != null && practiceSections.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        var common = markedPreviewWords.Values.Select(mark => mark.Candidate?.Expected)
            .Where(sound => !string.IsNullOrWhiteSpace(sound)).GroupBy(sound => sound)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key,StringComparer.Ordinal).FirstOrDefault();
        string summary = Tr("PassageFlagCount",reviewWords.Length);
        if (common != null) summary += " · " + Tr("PassageCommonPhone",common.Key!);
        PhoneticText.Render(IssueSummary,summary);
    }

    private void RenderWords(bool highlightFirst,bool following)
    {
        if (paperLines.Count == 0) return;
        if (activeLine != sectionIndex)
        {
            FinishCorrectionInk();
            int previous = activeLine;
            if (previous >= 0)
            {
                var old = paperLines[previous];
                if (activeLinks != null) old.Row.Children.Remove(activeLinks);
                activeLinks = null;
                old.Body.Children.Clear();
                old.Body.Children.Add(old.Preview);
                StylePaperLine(previous,false);
                // A manual jump can cross untouched rows. Only their text colour changes.
                for (int i=Math.Min(previous,sectionIndex)+1; i<Math.Max(previous,sectionIndex); i++)
                    UpdatePreviewInk(i);
            }
            activeLine = sectionIndex;
            highlighted = -1;
            readerTokens.Clear();
            var line = paperLines[activeLine];
            StylePaperLine(activeLine,true);
            // While the engine prepares a long draft, keep its text visible without building a button for every word.
            if (prepared != null || attempt != null || paperWordCount <= 42)
            {
                line.Body.Children.Clear();
                line.Body.Children.Add(ActiveSentence(line));
                activeLinks = new ReadingLinkLayer();
                Grid.SetColumn(activeLinks,1);
                Panel.SetZIndex(activeLinks,-1);
                line.Row.Children.Add(activeLinks);
                UpdateActiveLinks();
            }
            if (attempt != null)
            {
                var heard = new TextBlock { Style=(Style)FindResource("Caption"), TextWrapping=TextWrapping.Wrap,
                    Margin=new Thickness(0,3,0,4), Text=Tr("HeardSentence",Transcript.Text) };
                line.Body.Children.Add(heard);
            }
            PaperPageNumber.Text = $"p. {activeLine+1} / {paperLines.Count}";
            PaperPageNumber.Visibility = paperLines.Count>1 ? Visibility.Visible : Visibility.Collapsed;
            RequestPaperPosition();
        }
        ShowReaderHint();
        if (word >= 0 || highlightFirst) HighlightReader(word >= 0 ? word : paperLines[activeLine].Section.FirstWord, following);
        else { StyleReaderWord(highlighted, false); highlighted = -1; }
    }

    private TextBlock ActiveSentence(PaperLine line)
    {
        var section = line.Section;
        string size = LineSize(true);
        var notes = HandNotesFor(section);
        double headroom = notes.Count == 0 ? 0 : PaperWordButton.NoteLane;
        var paragraph = new TextBlock { TextWrapping=TextWrapping.Wrap, LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            LineHeight=LineHeight(size)+headroom };
        paragraph.SetResourceReference(TextBlock.FontFamilyProperty,"Font.Reading");
        paragraph.SetResourceReference(TextBlock.FontSizeProperty,size);
        string text=section.Reference;
        int last=0, position=section.FirstWord;
        foreach (Match match in Tokens.Matches(text))
        {
            if (last < match.Index) paragraph.Inlines.Add(new Run(text[last..match.Index]));
            int end=match.Index+match.Length;
            while (end<text.Length && ",.!?;:%)]}’”\"…".Contains(text[end])) end++;
            int index=position++;
            var item=PracticeWords?.ElementAtOrDefault(index);
            bool marked=item?.NeedsReview==true && (item.Missing || section.Reliable);
            var button=new PaperWordButton { Content=new TextBlock { Text=text[match.Index..end], TextWrapping=TextWrapping.Wrap,
                    LineHeight=LineHeight(size), LineStackingStrategy=LineStackingStrategy.BlockLineHeight },
                Style=(Style)FindResource("PaperWord"), Padding=new Thickness(0,headroom,0,0), Tag=index,
                WordLength=match.Length, PronunciationIssue=marked && !item!.Missing, Omission=marked && item!.Missing,
                Note=notes.GetValueOrDefault(index) };
            button.SetResourceReference(Control.FontSizeProperty,size);
            // The inline is normally one word wide. An unusually long word can wrap inside its own button.
            if (end-match.Index >= 24)
            {
                paragraph.LineStackingStrategy=LineStackingStrategy.MaxHeight;
                button.SetBinding(MaxWidthProperty,new Binding(nameof(ActualWidth)) { Source=line.Body });
            }
            AutomationProperties.SetName(button,Tr("SelectWordName",match.Value));
            SetActiveHintDetails(index,button,match.Value);
            if (button.Omission) ((TextBlock)button.Content).TextDecorations=TextDecorations.Strikethrough;
            button.Click+=(_,_)=>SelectReaderWord(index);
            readerTokens.Add(index,button);
            StyleReaderWord(index,false);
            paragraph.Inlines.Add(new InlineUIContainer(button) { BaselineAlignment=BaselineAlignment.Center });
            last=end;
        }
        if (last<text.Length) paragraph.Inlines.Add(new Run(text[last..]));
        return paragraph;
    }

    private void StyleReaderWord(int index, bool selected, int duration=0)
    {
        if (!readerTokens.TryGetValue(index,out var token)) return;
        token.SetCurrent(selected,duration);
        var cue = HintsVisible ? prepared?.Words.ElementAtOrDefault(index) : null;
        bool hasCorrection = token.PronunciationIssue || token.Omission;
        token.FontWeight = cue?.Role == "content" ? FontWeights.SemiBold : FontWeights.Normal;
        ((TextBlock)token.Content).Opacity = phase == Phase.Recording && !selected && !hasCorrection &&
            (cue?.Role == "content" || cue?.Weak == true) ? .5 : 1;
        token.SetResourceReference(Control.ForegroundProperty, token.Omission ? "Feedback.Review" :
            token.PronunciationIssue ? "Feedback.Error" : cue?.Weak == true ? "Text.Faint" :
            phase==Phase.Recording && !selected && index<highlighted ? "Text.Secondary" : "Text.Primary");
    }

    private void HighlightReader(int index, bool follow)
    {
        if (!readerTokens.ContainsKey(index)) return;
        if (highlighted != index)
        {
            int previous=highlighted;
            highlighted=index;
            if (phase==Phase.Recording)
            {
                int first=paperLines[activeLine].Section.FirstWord;
                for (int i=Math.Max(first,Math.Min(previous,index)); i<=Math.Min(first+readerTokens.Count-1,Math.Max(previous,index)); i++)
                    if (i!=index) StyleReaderWord(i,false);
            }
            else StyleReaderWord(previous,false);
            StyleReaderWord(index,true,follow ? 120 : 220);
        }
        if (follow && phase==Phase.Recording) RequestPaperPosition();
    }

    private void RequestPaperPosition()
    {
        if (scrollPending) return;
        scrollPending=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(() =>
        {
            scrollPending=false;
            if (!IsTextbook || activeLine<0 || closing) return;
            var scroll = widePractice ? PaperScroll : BodyScroll;
            var row=paperLines[activeLine].Row;
            if (!row.IsArrangeValid || scroll.ViewportHeight<=0) return;
            double top=row.TranslatePoint(new Point(),scroll).Y;
            double height=scroll.ViewportHeight;
            if (phase==Phase.Recording)
            {
                if (row.ActualHeight>height*.65 && readerTokens.TryGetValue(highlighted,out var token))
                    top=token.TranslatePoint(new Point(),scroll).Y;
                scroll.FollowTo(scroll.VerticalOffset+top-height/3);
            }
            else if (top<0 || top+Math.Min(row.ActualHeight,height)>height)
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset+top-Math.Max(0,(height-row.ActualHeight)/3));
        }));
    }
}
