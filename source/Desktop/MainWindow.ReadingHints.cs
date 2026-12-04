using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private sealed record PreviewHint(Hyperlink Link, Run Word, bool Marked, string BaseTip, string Feedback);
    private const int EagerHintLineLimit = 8;
    private readonly Dictionary<int, PreviewHint> previewHints = [];
    private int previewHintRevision;
    private (PreparedReference? Words, bool Enabled, bool Recording)? hintDisplay;
    private ReadingLinkLayer? activeLinks;
    private bool reviewReadingHints;
    private bool HintsEnabled => attempt == null ? prefs.PreReadingHints : reviewReadingHints;
    private bool HintsVisible => HintsEnabled && prepared?.Words is { Count: > 0 } words && words[0].Role.Length > 0;

    private void ReadingHintsChanged(object sender, RoutedEventArgs e)
    {
        bool enabled = HintsToggle.IsChecked == true;
        if (enabled == HintsEnabled) return;
        if (attempt != null) reviewReadingHints = enabled;
        prefs.PreReadingHints = enabled;
        SavePrefs();
        RefreshReadingHints();
    }

    private void RegisterPreviewHint(int index, Hyperlink link, bool marked) =>
        previewHints[index] = new(link, (Run)link.Inlines.FirstInline!, marked,
            (string)link.ToolTip, AutomationProperties.GetHelpText(link) ?? "");

    private void RefreshReadingHints()
    {
        var next = (prepared, HintsEnabled, phase == Phase.Recording);
        if (hintDisplay == next) return;
        var previous = hintDisplay;
        hintDisplay = next;
        bool visible = HintsVisible;
        HintsToggle.IsChecked = HintsEnabled;
        HintsLegend.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        double opacity = visible && phase == Phase.Recording ? .5 : 1;
        HintsLegend.Opacity = opacity;
        ++previewHintRevision;
        StyleVisibleHintLines();
        if (previous?.Words != prepared || previous?.Enabled != HintsEnabled)
            foreach (var (index, entry) in previewHints)
                SetHintDetails(entry.Link,index,entry.BaseTip,entry.Feedback);
        foreach (var (index, token) in readerTokens)
        {
            string text = ((TextBlock)token.Content).Text[..token.WordLength];
            SetActiveHintDetails(index, token, text);
            StyleReaderWord(index, index == highlighted);
        }
        UpdateActiveLinks();
    }

    private void PaperHintsScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (!IsTextbook) return;
        if (e.OriginalSource == BodyScroll)
        {
            if (e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0) UpdatePaperHeight();
            PositionMargin();
        }
        if (e.OriginalSource != (widePractice ? PaperScroll : BodyScroll)) return;
        if (widePractice && (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0))
            UpdatePaperScrollBar();
        StyleVisibleHintLines();
    }

    private void StyleVisibleHintLines()
    {
        if (prepared == null || previewHints.Count == 0) return;
        var scroll = widePractice ? PaperScroll : BodyScroll;
        bool visible = HintsVisible;
        foreach (var line in paperLines)
        {
            if (line.HintRevision == previewHintRevision) continue;
            // Keep a line of overscan. Changing font weights on an entire long passage would
            // make WPF reshape every paragraph on the same frame as the toggle.
            if (paperLines.Count > EagerHintLineLimit)
            {
                double top = line.Row.TranslatePoint(new Point(),scroll).Y;
                if (top > scroll.ViewportHeight + 64 || top + line.Row.ActualHeight < -64) continue;
            }
            line.HintRevision = previewHintRevision;
            line.Preview.Opacity = visible && phase == Phase.Recording ? .5 : 1;
            int end = Math.Min(prepared.Words.Count,line.Section.FirstWord + line.Section.WordCount);
            for (int i = line.Section.FirstWord; i < end; ++i)
            {
                if (!previewHints.TryGetValue(i,out var entry) || entry.Marked) continue;
                var cue = prepared.Words[i];
                if (cue.Role == "content") entry.Word.FontWeight = visible ? FontWeights.SemiBold : FontWeights.Normal;
                if (!cue.Weak) continue;
                if (visible) entry.Word.SetResourceReference(TextElement.ForegroundProperty, attempt == null ? "Text.Faint" : "Text.Tertiary");
                else entry.Word.ClearValue(TextElement.ForegroundProperty);
            }
        }
    }

    private void SetActiveHintDetails(int index, PaperWordButton token, string wordText) =>
        SetHintDetails(token, index, token.Omission ? Tr("PossibleSkip") : Tr("WordHelp",wordText),
            token.Omission ? Tr("PossibleOmission") : token.PronunciationIssue ? Tr("PronunciationFlag") : "");

    private void SetHintDetails(DependencyObject element, int index, string tip, string feedback)
    {
        var cue = prepared?.Words.ElementAtOrDefault(index);
        string help = feedback;
        if (cue != null && cue.Role.Length > 0)
        {
            if (cue.StressIpa.Length > 0) tip += "\n/" + cue.StressIpa + "/";
            string role = cue.Weak ? Tr("HintWeak") : cue.Role == "content" ? Tr("HintStress") : "";
            string join = LinkDescription(cue, prepared!.Words.ElementAtOrDefault(index + 1));
            if (join.Length > 0) tip += "\n" + join;
            if (HintsVisible) help = string.Join(" · ", new[] { feedback, role, join }.Where(s => s.Length > 0));
        }
        ToolTipService.SetToolTip(element, tip);
        AutomationProperties.SetHelpText(element, help);
    }

    private static string LinkDescription(Word word, Word? next)
    {
        if (next == null) return "";
        if (word.LinkNext == "r") return Tr("HintRLink", word.Text, next.Text);
        if (word.LinkNext != "consonant" || word.Ipa.Length == 0) return "";
        string final = word.Ipa.EndsWith("tʃ", StringComparison.Ordinal) || word.Ipa.EndsWith("dʒ", StringComparison.Ordinal)
            ? word.Ipa[^2..] : word.Ipa[^1..];
        return Tr("HintConsonantLink", word.Text, next.Text, final);
    }

    private void UpdateActiveLinks()
    {
        if (activeLinks == null) return;
        activeLinks.ClearLinks();
        if (!HintsVisible || prepared == null) return;
        activeLinks.Opacity = phase == Phase.Recording ? .5 : 1;
        foreach (var (index, from) in readerTokens)
            if (prepared.Words.ElementAtOrDefault(index)?.LinkNext is string kind && readerTokens.TryGetValue(index+1,out var to))
                activeLinks.AddLink(from, to, kind == "r");
    }
}
