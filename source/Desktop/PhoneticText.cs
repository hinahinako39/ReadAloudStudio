using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ReadAloudStudio;

public static class PhoneticText
{
    // Match complete transcriptions, including ASCII-only phones such as /s/.
    // Explanations can also contain an unquoted IPA word or an IPA stress/length mark.
    private const string IpaLetters = @"æçðøŋœβθχ\u0250-\u02FF\u1D00-\u1DBF‿";
    private const string Phone = @"a-zA-Z\p{M}" + IpaLetters;
    private const string Form = "[" + Phone + "]+(?:[ .'-]+[" + Phone + "]+)*";
    private static readonly Regex Sounds = new(
        "/" + Form + @"/|\[" + Form + @"\]|[" + Phone + "]*[" + IpaLetters + "][" + Phone + "]*",
        RegexOptions.NonBacktracking);

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(PhoneticText), new PropertyMetadata("", TextChanged));
    public static string GetText(DependencyObject target) => (string)target.GetValue(TextProperty);
    public static void SetText(DependencyObject target, string value) => target.SetValue(TextProperty, value);

    private static void TextChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        string text = e.NewValue as string ?? "";
        if (target is TextBlock block) Render(block, text);
        else if (target is Span span)
        {
            span.Inlines.Clear();
            Append(span.Inlines, text);
        }
    }

    internal static void Render(TextBlock block, string text)
    {
        // TextBlock starts observing inline changes after its first measure. Keep
        // the plain text available to accessibility and callers even before layout.
        block.Text = text;
        if (!Sounds.IsMatch(text)) return;
        block.Inlines.Clear();
        Append(block.Inlines, text);
    }

    internal static Inline Fragment(string text)
    {
        if (!Sounds.IsMatch(text)) return new Run(text);
        var span = new Span();
        Append(span.Inlines, text);
        return span;
    }

    internal static void Append(InlineCollection inlines, string text)
    {
        int start = 0;
        foreach (Match match in Sounds.Matches(text))
        {
            if (match.Index > start) inlines.Add(new Run(text[start..match.Index]));
            var phonetic = new Run(match.Value);
            phonetic.SetResourceReference(TextElement.FontFamilyProperty, "Font.IPA");
            inlines.Add(phonetic);
            start = match.Index + match.Length;
        }
        if (start < text.Length) inlines.Add(new Run(text[start..]));
    }
}
