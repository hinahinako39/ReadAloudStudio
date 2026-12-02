using System.Windows;
using System.Windows.Controls;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private List<LibraryText> libraryTexts = [];
    private int libraryRequest, libraryPageRequest;

    private void ConnectLibrary()
    {
        LibraryPage.PreviewRequested = engine.PreviewText;
        LibraryPage.RetryRequested += async () => await LoadLibraryPage();
        LibraryPage.OpenRequested += text => OpenLibraryReading(text.Body);
        LibraryPage.GrammarRequested += CheckDraftGrammar;
        LibraryPage.ImportRequested += async text => await Safely(async () => {
            if (phase != Phase.Idle || ChooseExampleFile() is not { } file) return;
            await ImportExampleFor(text.Body, file);
            await LoadLibraryPage();
        });
        LibraryPage.SaveRequested += async (id, title, body, start) =>
            await ChangeLibrary(async () => { await engine.SaveText(id, title, body); }, start ? body.Trim() : null);
        LibraryPage.DeleteRequested += async text => await ChangeLibrary(() => engine.RemoveText(text.Id), null);
        LibraryPage.SetGrammar(coachSettings.CurrentProvider != null);
    }

    private async Task<List<LibraryText>> ReadLibrary()
    {
        int request = ++libraryRequest;
        var entries = await engine.Library();
        if (!closing && request == libraryRequest)
        {
            libraryTexts = entries;
            LibraryCatalog.Replace(entries);
            RefreshExampleChoices();
        }
        return entries;
    }

    private void RefreshExampleChoices()
    {
        ExampleChoices.Children.Clear();
        foreach (var text in libraryTexts.Where(t => t.Sample != null).OrderByDescending(t => t.SentenceCount > 1))
        {
            var button = new Button { Content=text.Title.Display, ToolTip=text.Body, Padding=new(9,4,9,4), Margin=new(0,0,6,4) };
            button.Click += (_, _) => { SentenceBox.Text = text.Body; SentenceBox.CaretIndex = text.Body.Length; };
            ExampleChoices.Children.Add(button);
        }
    }

    private async Task LoadLibraryPage()
    {
        if (closing || page != StudioPage.Library) return;
        int revision = ++libraryPageRequest;
        bool Current() => !closing && page == StudioPage.Library && revision == libraryPageRequest;
        LibraryPage.Loading();
        LibraryPage.SetGrammar(coachSettings.CurrentProvider != null);
        try
        {
            var catalog = ReadLibrary();
            var stats = engine.GetStatsAsync();
            await Task.WhenAll(catalog, stats);
            if (Current()) LibraryPage.ShowLibrary(await catalog, (await stats).Weakest);
        }
        catch (Exception error) { if (Current()) LibraryPage.Failed(error.Message); }
    }

    private async Task ChangeLibrary(Func<Task> change, string? start)
    {
        if (phase != Phase.Idle || page != StudioPage.Library) return;
        phase = Phase.Preparing;
        Controls();
        try
        {
            await change();
            if (closing) return;
            LibraryPage.ClosePanels();
            await LoadLibraryPage();
        }
        catch (Exception error) { if (!closing) LibraryPage.Failed(error.Message); return; }
        finally { phase = Phase.Idle; if (!closing) Controls(); }
        if (start != null && !closing) OpenLibraryReading(start);
    }

    private void OpenLibraryReading(string body)
    {
        if (!ShowPage(StudioPage.Practice)) return;
        if (sentenceSession != null) ReturnToPassage();
        reference = prefs.Reference = body;
        RestorePendingForView();
        Editor.Visibility = Visibility.Collapsed;
        RenderAttempt(null, 0, -1);
        SavePrefs();
        if (body.Length == 0) OpenEditor();
        else Message(() => Tr("TextReady"));
    }

    private string? CheckDraftGrammar(string body)
    {
        if (phase != Phase.Idle || !ValidPracticeText(body)) return null;
        var coach = new CoachWindow(body) { Owner = this };
        return coach.ShowDialog() == true ? coach.EditedDraft : null;
    }
}
