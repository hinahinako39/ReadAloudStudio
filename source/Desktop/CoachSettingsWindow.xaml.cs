using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class CoachSettingsWindow : Window
{
    private readonly CoachSettings settings = CoachSettings.Read();
    private readonly CancellationTokenSource lifetime = new();
    private CoachProvider Provider => (CoachProvider)ProviderBox.SelectedItem;
    private bool loading;

    public CoachSettingsWindow()
    {
        SourceInitialized += ThemeManager.WindowSourceInitialized;
        InitializeComponent();
        ReduceMotionOption.IsChecked = Preferences.Current.ReduceMotion;
        ProviderBox.ItemsSource = CoachProvider.All.Prepend(CoachProvider.Off);
        ProviderBox.SelectedItem = settings.CurrentProvider ?? CoachProvider.Off;
        Closed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
    }

    private void Status(string text, bool error = false)
    {
        Notice.SetResourceReference(TextBlock.ForegroundProperty, error ? "Feedback.Error" : "Text.Secondary");
        Notice.Text = text;
    }

    private void ProviderChanged(object sender, SelectionChangedEventArgs e) => LoadProvider();

    private void LoadProvider()
    {
        if (ProviderBox.SelectedItem is not CoachProvider provider) return;
        loading = true;
        try
        {
            Status("");
            bool off = provider == CoachProvider.Off;
            ApiFields.Visibility = off || provider == CoachProvider.BuiltIn ? Visibility.Collapsed : Visibility.Visible;
            ConnectionActions.Visibility = off ? Visibility.Collapsed : Visibility.Visible;
            SaveButton.Content = Tr(off ? "CoachKeepOff" : "CoachSave");
            KeyBox.Clear();
            if (off)
            {
                ProviderHint.Text = Tr("CoachOffHint");
                return;
            }
            var profile = settings.Profiles.GetValueOrDefault(provider.Id);
            Endpoint.Text = provider.EditableAddress ? profile?.Address ?? "" : provider.BaseUrl;
            Endpoint.IsReadOnly = !provider.EditableAddress;
            Endpoint.SetResourceReference(Control.BackgroundProperty, provider.EditableAddress ? "Surface.Page" : "Surface.Soft");
            KeyLabel.Text = Tr(provider.RequiresKey ? "CoachKey" : "CoachOptionalKey");
            ModelBox.ItemsSource = null;
            ModelBox.Text = profile?.Model ?? provider.SuggestedModel;
            ForgetButton.Visibility = profile == null ? Visibility.Collapsed : Visibility.Visible;
            ProviderHint.Text = Tr(provider.Id switch { "builtin" => BuiltInCoach.Available ? "CoachBuiltInHint" : "CoachMissingBuiltIn",
                "ollama" => "CoachOllamaHint", "lmstudio" => "CoachLmHint",
                "qwen" => "CoachQwenHint", "custom" => "CoachCustomHint", _ => "CoachCloudHint" });
            if (profile != null) KeyBox.Password = CoachSettings.Unlock(provider, profile);
        }
        catch (InvalidOperationException ex) { Status(ex.Message, true); }
        finally { loading = false; }
    }

    private void EndpointChanged(object sender, TextChangedEventArgs e)
    {
        if (loading || ProviderBox?.SelectedItem is not CoachProvider { EditableAddress: true }) return;
        KeyBox.Clear();
        ModelBox.ItemsSource = null;
        Status("");
    }

    private CoachConnection ReadForm(bool needModel = true) =>
        CoachSettings.Connection(Provider, Endpoint.Text, ModelBox.Text, KeyBox.Password, needModel);

    private async Task Probe(bool list)
    {
        if (!Fields.IsEnabled) return;
        Fields.IsEnabled = SaveButton.IsEnabled = false;
        var token = lifetime.Token;
        try
        {
            var connection = ReadForm(!list);
            Status(Tr("CoachContacting"));
            if (list)
            {
                var models = await CoachClient.Models(connection, token);
                if (token.IsCancellationRequested) return;
                ModelBox.ItemsSource = models;
                ModelBox.Text = connection.Model;
                Status(Tr(models.Length == 0 ? "CoachEmptyModels" : "CoachFoundModels", models.Length));
                if (models.Length == 1 && connection.Model.Length == 0) ModelBox.SelectedIndex = 0;
            }
            else
            {
                await CoachClient.Chat(connection, "Reply with just the word OK.", "Connection test", token, test: true);
                if (!token.IsCancellationRequested) Status(Tr("CoachConnected", connection.Model));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (InvalidOperationException ex) { if (!token.IsCancellationRequested) Status(ex.Message, true); }
        finally { if (!token.IsCancellationRequested) Fields.IsEnabled = SaveButton.IsEnabled = true; }
    }

    private async void ListClick(object sender, RoutedEventArgs e) => await Probe(true);
    private async void TestClick(object sender, RoutedEventArgs e) => await Probe(false);

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Provider == CoachProvider.Off) settings.Disable();
            else settings.Save(ReadForm());
            StudioMotion.SetReduced(ReduceMotionOption.IsChecked == true);
            DialogResult = true;
        }
        catch (InvalidOperationException ex) { Status(ex.Message, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        { Status(Tr("CoachSaveFailed"), true); }
    }

    private void ForgetClick(object sender, RoutedEventArgs e)
    {
        try
        {
            settings.Forget(Provider.Id);
            LoadProvider();
            Status(Tr("CoachForgotten"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status(Tr("CoachSaveFailed"), true); }
    }
}
