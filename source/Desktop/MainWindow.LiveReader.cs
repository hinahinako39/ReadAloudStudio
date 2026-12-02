using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

internal sealed record FollowPosition(int Cursor, double End, bool Waiting = false, bool Searching = false);

public partial class MainWindow
{
    private readonly List<Button> readerTokens = [];
    private (string Text, object? Words, object? Sections, string Language) readerKey;
    private int highlighted = -1, followCursor = -1, lastRequestBytes, followStartBytes;
    private double lastHeard = -.1, readerTarget = double.NaN;
    private bool followingBusy, followUnavailable, readerLayoutPending;
    private CancellationTokenSource? followLifetime;

    private void BeginFollowing()
    {
        EndFollowing();
        followLifetime = new();
        followCursor = -1;
        lastHeard = -.1;
        lastRequestBytes = 0;
        followStartBytes = 0;
        followUnavailable = false;
    }

    private void EndFollowing()
    {
        followLifetime?.Cancel();
        followLifetime?.Dispose();
        followLifetime = null;
        followingBusy = false;
    }

    private void SeekFollower(int position)
    {
        if (capture == null) return;
        BeginFollowing();
        followCursor = position - 1;
        lastHeard = capture.Seconds;
        lastRequestBytes = followStartBytes = (int)Math.Round(lastHeard * 16000)*2;
    }

    private async void PollFollower(FollowBuffer buffer)
    {
        if (followLifetime == null || followingBusy || buffer.Since(lastRequestBytes,followStartBytes) is not { } window) return;
        lastRequestBytes = window.Total;
        followingBusy = true;
        var token = followLifetime.Token;
        try
        {
            var update = await engine.Follow(reference,window.Pcm,window.Offset,followCursor,lastHeard,token);
            if (token.IsCancellationRequested || phase != Phase.Recording) return;
            followUnavailable = false;
            if (update.Cursor > followCursor) ApplyFollowPosition(update);
            if (update.Waiting && followCursor < 0) ReaderHint.Text = Tr("FollowWarming");
            else if (update.Searching) ReaderHint.Text = Tr("FollowSearching");
            else ShowReaderHint();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            followUnavailable = true;
            lastRequestBytes += 32000;
            ShowReaderHint();
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        finally { if (!token.IsCancellationRequested) followingBusy = false; }
    }

    private void ApplyFollowPosition(FollowPosition update)
    {
        if (update.Cursor < 0 || update.Cursor >= readerTokens.Count) return;
        followCursor = update.Cursor;
        lastHeard = update.End;
        int next = practiceSections.FindIndex(s => s.Contains(followCursor));
        if (next >= 0 && next != sectionIndex)
        {
            sectionIndex = next;
            RenderSection(followCursor);
        }
        else
        {
            word = followCursor;
            HighlightReader(word,true);
            RenderFocus();
        }
    }

    private void ShowReaderHint()
    {
        ReaderHint.Text = phase == Phase.Recording ? Tr(followUnavailable ? "FollowUnavailable" :
            followCursor < 0 ? "FollowListening" : "FollowActive") : Tr(attempt == null ? "FollowReady" : "FollowReview");
    }

    private void RenderWords()
    {
        var words = PracticeWords;
        var sections = attempt?.Sections ?? prepared?.Sections;
        var key = (reference, (object?)words, (object?)sections, LanguageCode);
        if (readerKey != key)
        {
            readerKey = key;
            highlighted = -1;
            readerTarget = double.NaN;
            SentenceWords.Children.Clear();
            readerTokens.Clear();
            var boundaries = sections?.Select(s => s.FirstWord).ToHashSet() ?? [];
            int last = 0;
            foreach (Match match in Tokens.Matches(reference))
            {
                int index = readerTokens.Count;
                var item = words?.ElementAtOrDefault(index);
                int end = match.Index + match.Length;
                while (end < reference.Length && ",.!?;:%)]}’”\"…".Contains(reference[end])) end++;
                string prefix = reference[last..match.Index].Trim();
                var button = TokenButton(prefix + reference[match.Index..end],false,false,true);
                button.Tag = index;
                button.Margin = new Thickness(index > 0 && boundaries.Contains(index) ? 17 : 0,0,3,0);
                button.Padding = new Thickness(3,2,3,3);
                button.ToolTip = item?.Missing == true ? Tr("PossibleSkip") : Tr("WordHelp",match.Value);
                AutomationProperties.SetName(button,Tr("SelectWordName",match.Value));
                button.Click += (_,_) => SelectReaderWord(index);
                readerTokens.Add(button);
                SentenceWords.Children.Add(button);
                StyleReaderWord(index,false);
                last = end;
            }
            if (last < reference.Length && reference[last..].Trim() is { Length: >0 } suffix)
            {
                var ending = new TextBlock {Text=suffix};
                ending.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Reading");
                ending.SetResourceReference(TextBlock.FontSizeProperty, "FontSize.ReaderWord");
                SentenceWords.Children.Add(ending);
            }
            // Replacing the buttons with equal-width translated controls need not resize the track.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(() => PositionReader(false)));
        }
        ShowReaderHint();
        HighlightReader(Math.Max(0,word),true);
    }

    private void SelectReaderWord(int index)
    {
        if (phase != Phase.Idle && phase != Phase.Recording) return;
        StopAudio();
        if (phase == Phase.Recording) SeekFollower(index);
        int section = practiceSections.FindIndex(s => s.Contains(index));
        if (section >= 0 && section != sectionIndex)
        {
            sectionIndex = section;
            RenderSection(index);
        }
        else
        {
            word = index;
            HighlightReader(index,true);
            RenderFocus(); DrawWave(); Controls();
        }
        if (phase == Phase.Idle) BringFeedbackIntoView();
    }

    private void StyleReaderWord(int index,bool selected)
    {
        if (index < 0 || index >= readerTokens.Count) return;
        var item = PracticeWords?.ElementAtOrDefault(index);
        bool flagged = item?.NeedsReview == true && (item.Missing || (attempt?.SectionFor(index)?.Reliable ?? attempt?.Reliable) == true);
        SetTokenStyle(readerTokens[index],selected,flagged,item?.Missing == true);
        if (phase == Phase.Recording && !selected && !flagged && index < highlighted)
            readerTokens[index].SetResourceReference(Control.ForegroundProperty, "Text.Secondary");
    }

    private void HighlightReader(int index,bool animate)
    {
        if (index < 0 || index >= readerTokens.Count) return;
        if (highlighted != index)
        {
            int previous = highlighted;
            highlighted = index;
            if (phase == Phase.Recording)
            {
                for (int i=Math.Max(0,Math.Min(previous,index)); i<=Math.Max(previous,index); i++)
                    if (i != index) StyleReaderWord(i,false);
            }
            else StyleReaderWord(previous,false);
            StyleReaderWord(index,true);
        }
        PositionReader(animate);
    }

    private void ReaderViewportChanged(object sender,SizeChangedEventArgs e) => PositionReader(false);
    private void ReaderTrackChanged(object sender,SizeChangedEventArgs e) => PositionReader(false);

    private void ReaderLayoutUpdated(object? sender,EventArgs e)
    {
        if (highlighted < 0 || highlighted >= readerTokens.Count || readerTokens[highlighted].ActualWidth <= 0 ||
            !SentenceWords.IsArrangeValid || !SentenceWords.IsMeasureValid || ReaderViewport.ActualWidth <= 0) return;
        SentenceWords.LayoutUpdated -= ReaderLayoutUpdated;
        readerLayoutPending = false;
        PositionReader(false);
    }

    private void PositionReader(bool animate)
    {
        if (highlighted < 0 || highlighted >= readerTokens.Count) return;
        double width = ReaderViewport.ActualWidth;
        var selected = readerTokens[highlighted];
        if (!SentenceWords.IsMeasureValid || !SentenceWords.IsArrangeValid || width <= 0 || selected.ActualWidth <= 0)
        {
            if (!readerLayoutPending)
            {
                readerLayoutPending = true;
                SentenceWords.LayoutUpdated += ReaderLayoutUpdated;
            }
            return;
        }
        double centre = selected.TranslatePoint(new Point(selected.ActualWidth / 2,0),SentenceWords).X;
        double target = -Math.Clamp(centre - width * .38, 0, Math.Max(0,SentenceWords.ActualWidth - width));
        if (Math.Abs(target-readerTarget) < .5) return;
        readerTarget = target;
        double from = ReaderTranslation.X;
        ReaderTranslation.BeginAnimation(TranslateTransform.XProperty,null);
        ReaderTranslation.X = target;
        if (animate && SystemParameters.ClientAreaAnimation && Math.Abs(target-from) > 1)
            ReaderTranslation.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(from,target,TimeSpan.FromMilliseconds(175))
                { EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
    }
}
