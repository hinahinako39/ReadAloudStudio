using System.IO;
using System.Windows.Controls;
using System.Windows.Data;
using NAudio.Wave;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private string? drillDraft;
    private bool closeAfterDrill;
    private byte[]? drillReplay;
    private readonly Dictionary<(string Voice, string Word), Task<DemoAudio>> drillSamples = [];
    private void ConnectDrills()
    {
        DrillsPage.DrillMic.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(MicBox.ItemsSource)) { Source = MicBox });
        DrillsPage.DrillMic.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty,
            new Binding(nameof(MicBox.SelectedItem)) { Source = MicBox, Mode = BindingMode.TwoWay });
        DrillsPage.DrillVoice.ItemsSource = builtinVoices;
        DrillsPage.DrillVoice.SelectionChanged += (_, _) =>
        {
            if (page == StudioPage.Drills && DrillsPage.DrillVoice.SelectedItem is DemoVoice voice && voice.Id != prefs.DemoVoiceId)
                VoiceBox.SelectedItem = voice;
        };
        DrillsPage.SaveAnswer = engine.SaveDrillListen;
        DrillsPage.PlayWords = PlayDrillWords;
        DrillsPage.RecordRequested += () => _ = ToggleDrillRecording();
        DrillsPage.ReplayRequested += async () =>
        {
            if (drillReplay is { } pcm && phase == Phase.Idle)
                await Safely(() => PlaySound(() => Tr("DrillMySound"), () => player.PlayPcm(pcm, StudioAudio.Format)));
        };
        DrillsPage.StopRequested += StopAudio;
        DrillsPage.RefreshRequested += () => _ = Safely(RefreshDevices);
        DrillsPage.ReloadRequested += () => _ = LoadDrills(DrillsPage.TargetPhone, DrillsPage.RequestedSet);
    }
    private void OpenDrills(string? phone, string? setId = null) =>
        SwitchPage(StudioPage.Drills, ProgressView.History, PracticeView.Textbook, phone, setId);

    private async Task LoadDrills(string? phone, string? setId)
    {
        int version = pageRevision;
        bool Current() => !closing && page == StudioPage.Drills && version == pageRevision;
        DrillsPage.BeginLoad();
        DrillsPage.TargetPhone = phone;
        DrillsPage.RequestedSet = setId;
        DrillsPage.DrillVoice.SelectedItem = SelectedVoice.Track == null ? SelectedVoice :
            builtinVoices.FirstOrDefault(v => v.Id == prefs.DemoVoiceId) ?? DemoVoice.Default;
        try
        {
            var summary = engine.DrillSummary();
            var stats = engine.GetStatsAsync();
            await Task.WhenAll(summary, stats);
            if (Current())
                DrillsPage.LoadedGroups(await summary, await stats);
        }
        catch (Exception e) { if (Current()) DrillsPage.Fail(e.Message); }
    }
    private async Task<bool> PlayDrillWords(string[] words)
    {
        if (phase != Phase.Idle || page != StudioPage.Drills)
            return false;
        var voice = DrillsPage.DrillVoice.SelectedItem as DemoVoice ?? DemoVoice.Default;
        StopAudio();
        int version = playbackRevision + 1;
        bool Current() => version == playbackRevision && page == StudioPage.Drills && phase == Phase.Idle && !closing;
        await PlaySound(() => Tr("DrillModelAudio"), async () =>
        {
            foreach (var word in words)
            {
                if (!Current())
                    return;
                var key = (voice.Id, word);
                if (!drillSamples.TryGetValue(key, out var pending))
                    drillSamples[key] = pending = SentenceSample(voice, word).Audio;
                DemoAudio audio;
                try
                {
                    audio = await pending;
                }
                catch { drillSamples.Remove(key); throw; }
                if (!Current())
                    return;
                await player.PlayPcm(audio.Pcm, new WaveFormat(audio.SampleRate, 16, 1));
            }
        });
        return Current();
    }
    private async Task ToggleDrillRecording()
    {
        if (page != StudioPage.Drills || closing || DrillsPage.ReadingTurn is not { } turn)
            return;
        if (phase == Phase.Recording && drillDraft != null)
        {
            await FinishDrillRecording(turn);
            return;
        }
        if (phase != Phase.Idle || MicBox.SelectedItem is not InputDevice mic)
            return;
        StopAudio();
        drillReplay = null;
        drillDraft = Guid.NewGuid().ToString();
        string path = StorePaths.Draft(drillDraft);
        phase = Phase.OpeningMic;
        Controls();
        try
        {
            capture = await OpenInput(mic, path);
            phase = Phase.Recording;
            activity.Restart();
            Controls();
            Message(() => Tr("RecordingStarted"));
        }
        catch (Exception e)
        {
            phase = Phase.Idle;
            drillDraft = null;
            File.Delete(path);
            Controls();
            DrillsPage.AudioFailed(e.Message);
        }
    }
    private async Task FinishDrillRecording(DrillTurn turn)
    {
        if (phase != Phase.Recording || capture is not { } session || drillDraft is not string id)
            return;
        phase = Phase.Preparing;
        capture = null;
        Controls();
        string path = StorePaths.Draft(id);
        try
        {
            using (session)
                await session.StopAsync();
            using (var input = new WaveFileReader(path))
            {
                drillReplay = new byte[checked((int)input.Length)];
                input.ReadExactly(drillReplay);
            }
            phase = Phase.Assessing;
            activity.Restart();
            Controls();
            var grade = await engine.AssessDrill(id, turn);
            if (!closing)
            {
                DrillsPage.Graded(grade);
                Message(() => Tr("DrillGraded"));
            }
        }
        catch (Exception e) { if (!closing) DrillsPage.AudioFailed(e.Message); }
        finally
        {
            try
            {
                File.Delete(path);
            }
            finally
            {
                drillDraft = null;
                phase = Phase.Idle;
                activity.Stop();
                if (!closing) Controls();
                if (closeAfterDrill)
                {
                    closeAfterDrill = false;
                    Close();
                }
            }
        }
    }
}
