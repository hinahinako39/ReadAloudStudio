using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio.Pages;

public partial class LibraryPage : UserControl
{
    private static readonly string[] Categories = ["all", "daily", "work", "exam", "story", "mine"];
    private IReadOnlyList<LibraryText> texts = [];
    private IReadOnlyList<string> weakest = [];
    private LibraryText? editing, removing;
    private LibraryPreview? preview;
    private int draftRevision;
    private bool ready;
    private string? failure;
    internal Func<string, Task<LibraryPreview>>? PreviewRequested { get; set; }
    internal event Action<LibraryText>? OpenRequested, ImportRequested, DeleteRequested;
    internal event Action<string?, string, string, bool>? SaveRequested;
    internal event Func<string, string?>? GrammarRequested;
    internal event Action? RetryRequested;

    public LibraryPage()
    {
        InitializeComponent();
        Options(CategoryBox, Categories.Select(c => "LibraryCategory_" + c));
        Options(LevelBox, ["LibraryCategory_all", "LibraryLevel1", "LibraryLevel2", "LibraryLevel3"]);
        Options(SortBox, ["LibraryRecommended", "LibraryRecent", "LibraryLevel"]);
    }

    private static void Options(ComboBox box, IEnumerable<string> keys)
    {
        foreach (string key in keys)
        {
            var item = new ComboBoxItem();
            item.SetResourceReference(ContentControl.ContentProperty, "Ui." + key);
            box.Items.Add(item);
        }
        box.SelectedIndex = 0;
    }

    internal void Loading()
    {
        ready = false;
        failure = null;
        Cards.ItemsSource = null;
        Reason.Visibility = EmptyState.Visibility = Visibility.Collapsed;
        Notice.Visibility = Visibility.Visible;
        RetryButton.Visibility = Visibility.Collapsed;
        Status.Text = Tr("LibraryLoading");
    }

    internal void ShowLibrary(IReadOnlyList<LibraryText> entries, IReadOnlyList<string> weak)
    {
        texts = entries;
        weakest = weak;
        ready = true;
        failure = null;
        Status.Text = "";
        Notice.Visibility = Visibility.Collapsed;
        RefreshLanguage();
    }

    internal void Failed(string message)
    {
        failure = message;
        Notice.Visibility = Visibility.Visible;
        RetryButton.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        Status.Text = Diagnostic(message);
    }
    private void RetryClick(object sender, RoutedEventArgs e) => RetryRequested?.Invoke();
    internal void SetGrammar(bool configured) => GrammarButton.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;

    internal void RefreshLanguage()
    {
        if (failure != null) Status.Text = Diagnostic(failure);
        else if (!ready && Notice.Visibility == Visibility.Visible) Status.Text = Tr("LibraryLoading");
        EditHeading.Text = Tr(editing == null ? "LibraryNew" : "LibraryEdit");
        if (removing != null) DeletePrompt.Text = Tr("LibraryConfirm", removing.Title.Display);
        RenderPreview();
        Filter();
    }

    private sealed record Card(LibraryText Entry, bool Recommended)
    {
        public string CategoryLabel => Tr("LibraryCategory_" + Entry.Category);
        public string LevelLabel => Tr("LibraryLevel" + Entry.Level);
        public bool UseUiFont => LanguageCode == Chinese && Entry.Title.Display.Any(c => c > 0x2e7f);
        public Visibility Credit => Entry.Source == null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility Badge => Recommended ? Visibility.Visible : Visibility.Collapsed;
        public string Metadata => (Entry.SentenceCount == 1 ? Tr("LibraryOneSentence") : Tr("LibrarySentences", Entry.SentenceCount)) + " · " +
            Tr(Entry.Demo == "recording" ? "LibraryRecording" : "LibrarySynthetic") + " · ";
        public string ScoreLabel => Tr(Entry.BestTotal.HasValue ? "LibraryBest" : "LibraryUnplayed");
        public bool Low => Entry.BestTotal < 80;
        public Visibility Scored => Entry.BestTotal.HasValue ? Visibility.Visible : Visibility.Collapsed;
        public string Score => Entry.BestTotal?.ToString("0.#", CultureInfo.CurrentUICulture) ?? "";
        public string MenuLabel => Tr("LibraryActions", Entry.Title.Display);
    }

    private void Filter()
    {
        if (!ready) return;
        string search = SearchBox.Text.Trim();
        string category = Categories[Math.Max(0, CategoryBox.SelectedIndex)];
        int level = LevelBox.SelectedIndex;
        var filtered = texts.Where(t => (category == "all" || t.Category == category) && (level <= 0 || t.Level == level)
            && (Contains(t.Title.En) || Contains(t.Title.Zh) || Contains(t.Body)));
        bool Contains(string value) => value.Contains(search, StringComparison.OrdinalIgnoreCase);
        var ordered = SortBox.SelectedIndex switch
        {
            1 => filtered.OrderByDescending(t => t.LastPracticed),
            2 => filtered.OrderBy(t => t.Level),
            _ => LibraryText.Recommended(filtered, weakest)
        };
        var rows = ordered.Select((t, i) => new Card(t, SortBox.SelectedIndex == 0 && i < 3 && t.Occurrences(weakest) > 0)).ToList();
        Cards.ItemsSource = rows;
        EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var top = rows.Where(r => r.Recommended).ToArray();
        var sounds = weakest.Where(p => top.Any(r => r.Entry.PhoneCounts.GetValueOrDefault(p) > 0))
            .OrderByDescending(p => top.Sum(r => r.Entry.PhoneCounts.GetValueOrDefault(p))).Take(2).Select(p => "/" + p + "/").ToArray();
        Reason.Visibility = sounds.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PhoneticText.Render(Reason, sounds.Length == 0 ? "" : Tr("LibraryReason", string.Join(Tr("LibraryAnd"), sounds)));
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Filter();
    private void FilterChanged(object sender, SelectionChangedEventArgs e) => Filter();
    private void LibrarySizeChanged(object sender, SizeChangedEventArgs e) =>
        Cards.Tag = e.NewSize.Width >= 930 ? 3 : e.NewSize.Width >= 608 ? 2 : 1;
    private void ClearFilters(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        CategoryBox.SelectedIndex = LevelBox.SelectedIndex = SortBox.SelectedIndex = 0;
        SearchBox.Focus();
    }

    private void OpenCard(object sender, RoutedEventArgs e) => OpenRequested?.Invoke(((Card)((Button)sender).DataContext).Entry);

    private void CardMenu(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var text = ((Card)button.DataContext).Entry;
        var menu = new ContextMenu {PlacementTarget = button, Placement = PlacementMode.Bottom};
        void Add(string key, Action action)
        {
            var item = new MenuItem {Header = Tr(key)};
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("LibraryImport", () => ImportRequested?.Invoke(text));
        if (text.SourceType == "user")
        {
            Add("LibraryEdit", () => Edit(text));
            Add("LibraryDelete", () => {
                removing = text;
                EditPanel.Visibility = Visibility.Collapsed;
                DeletePrompt.Text = Tr("LibraryConfirm", text.Title.Display);
                DeletePanel.Visibility = Visibility.Visible;
                DeletePanel.BringIntoView();
                CancelDelete.Focus();
            });
        }
        button.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void NewText(object sender, RoutedEventArgs e) => Edit(null);
    private void Edit(LibraryText? text)
    {
        editing = text;
        removing = null;
        DeletePanel.Visibility = Visibility.Collapsed;
        EditHeading.Text = Tr(text == null ? "LibraryNew" : "LibraryEdit");
        TitleBox.Text = text?.Title.Display ?? "";
        EditPanel.Visibility = Visibility.Visible;
        BodyBox.Text = text?.Body ?? "";
        ValidateDraft();
        EditPanel.BringIntoView();
        BodyBox.Focus();
    }

    internal void ClosePanels()
    {
        ++draftRevision;
        editing = removing = null;
        EditPanel.Visibility = DeletePanel.Visibility = Visibility.Collapsed;
    }

    private void CancelEdit(object sender, RoutedEventArgs e) { ClosePanels(); PasteButton.Focus(); }
    private void CancelDeleteClick(object sender, RoutedEventArgs e) { ClosePanels(); PasteButton.Focus(); }
    private void DeleteClick(object sender, RoutedEventArgs e) { if (removing != null) DeleteRequested?.Invoke(removing); }
    private void DraftChanged(object sender, TextChangedEventArgs e) => ValidateDraft();

    private async void ValidateDraft()
    {
        int revision = ++draftRevision;
        preview = null;
        RenderPreview();
        if (PreviewRequested == null || EditPanel.Visibility != Visibility.Visible) return;
        try
        {
            await Task.Delay(120);
            if (revision != draftRevision) return;
            var result = await PreviewRequested(BodyBox.Text);
            if (revision != draftRevision) return;
            preview = result;
            RenderPreview();
        }
        catch (Exception error) { if (revision == draftRevision) Validation.Text = Diagnostic(error.Message); }
    }

    private void RenderPreview()
    {
        if (Counts == null) return;
        Counts.Text = preview == null ? "" : Tr("LibraryCounts", preview.SentenceCount, preview.WordCount);
        Validation.Text = preview?.Valid == false ? Tr("InvalidText") : "";
        SaveButton.IsEnabled = StartButton.IsEnabled = GrammarButton.IsEnabled = preview?.Valid == true;
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (preview?.Valid == true) SaveRequested?.Invoke(editing?.Id, TitleBox.Text.Trim(), BodyBox.Text, sender == StartButton);
    }

    private void GrammarClick(object sender, RoutedEventArgs e)
    {
        if (preview?.Valid == true && GrammarRequested?.Invoke(BodyBox.Text) is { } revised) BodyBox.Text = revised;
    }
}
