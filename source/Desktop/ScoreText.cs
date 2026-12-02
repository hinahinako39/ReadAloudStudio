using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ReadAloudStudio;

internal static class ScoreText
{
    // These placeholders preserve the order chosen by each translated format string.
    internal const string First = "\uFFFC0";
    internal const string Second = "\uFFFC1";
    internal static double? Value(IReadOnlyDictionary<string,double>? scores, string key = "total") =>
        scores != null && scores.TryGetValue(key, out double value) && double.IsFinite(value) ? value : null;

    internal static string Ink(double? score) => score switch
    {
        >= 80 => "Feedback.Good", < 80 => "Feedback.Error", _ => "Feedback.Review"
    };
    internal static string Fill(double? score) => Ink(score) + "Soft";

    internal static void Render(TextBlock block, string text, double? first, double? second = null)
    {
        if (!text.Contains(First) && !text.Contains(Second))
        {
            PhoneticText.Render(block, text);
            return;
        }
        block.Text = text.Replace(First, first?.ToString("0") ?? "—").Replace(Second, second?.ToString("0") ?? "—");
        block.Inlines.Clear();
        int start = 0;
        foreach (Match marker in Regex.Matches(text, "\uFFFC[01]"))
        {
            PhoneticText.Append(block.Inlines, text[start..marker.Index]);
            double? value = marker.Value == First ? first : second;
            var number = new Run(value?.ToString("0") ?? "—") { FontWeight = FontWeights.Bold };
            number.SetResourceReference(TextElement.ForegroundProperty, Ink(value));
            if (value.HasValue)
            {
                number.SetResourceReference(TextElement.FontFamilyProperty, "Font.Hand");
                number.SetResourceReference(TextElement.FontSizeProperty, "FontSize.Metric");
            }
            block.Inlines.Add(number);
            start = marker.Index + marker.Length;
        }
        PhoneticText.Append(block.Inlines, text[start..]);
    }
}
