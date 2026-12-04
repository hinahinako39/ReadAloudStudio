using System.IO;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NAudio.Wave;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private readonly List<DemoVoice> builtinVoices;
    private List<ExampleTrack> importedTracks=[];
    private string? sourcesOwner;
    private int sourceRevision;
    private bool updatingVoices;
    private string ExampleReference => sentenceSession?.Origin.Passage ?? reference;
    private int ExampleSectionIndex => sentenceSession?.Origin.SectionIndex ?? sectionIndex;
    private int WordInSentence => word-(CurrentSection?.FirstWord ?? 0);
    private string ExampleSentence => CurrentSection?.Reference ?? reference;
    private DemoVoice WordExampleVoice => SelectedVoice.Track == null ? SelectedVoice :
        builtinVoices.FirstOrDefault(v => v.Id == prefs.DemoVoiceId) ?? DemoVoice.Default;

    private static string SourceKey(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n").Trim())));

    private void SetSources(string owner,List<ExampleTrack> tracks,string? selected=null)
    {
        sourcesOwner=owner; importedTracks=tracks;
        var voices=builtinVoices.Concat(tracks.Select(t=>new DemoVoice("file:"+t.Id,t.Name,false,track:t))).ToList();
        selected??=prefs.ExampleSources.GetValueOrDefault(SourceKey(owner)) ?? prefs.DemoVoiceId;
        int index=voices.FindIndex(v=>v.Id==selected);
        if (index<0) index=builtinVoices.FindIndex(v=>v.Id==prefs.DemoVoiceId);
        updatingVoices=true;
        try
        {
            VoiceBox.ItemsSource=voices;
            VoiceBox.SelectedIndex=Math.Max(0,index);
        }
        finally { updatingVoices=false; }
    }

    private void RememberSource(DemoVoice selected)
    {
        if (sourcesOwner==null) return;
        if (selected.Track==null) prefs.DemoVoiceId=selected.Id;
        if (importedTracks.Count>0) prefs.ExampleSources[SourceKey(sourcesOwner)]=selected.Id;
    }

    private (double Start,double End,string Text)? ImportedExcerpt(ExampleTrack track,bool neighbours)
    {
        var section=track.Sections.ElementAtOrDefault(ExampleSectionIndex);
        int local=WordInSentence;
        if (section==null || local<0 || local>=section.WordCount) return null;
        return track.Excerpt(section.FirstWord+local,ExampleSectionIndex,neighbours);
    }

    private void UpdateExampleControls(bool idle)
    {
        PlayBundled.Visibility = sentenceSession == null && LibraryCatalog.Find(ExampleReference)?.Sample != null
            ? Visibility.Visible : Visibility.Collapsed;
        PlayBundled.IsEnabled = idle;
        var track=SelectedVoice.Track;
        bool hasWord=SelectedWord()!=null;
        bool canFindSentence=track==null || track.Sections.ElementAtOrDefault(ExampleSectionIndex)?.CanPlay==true;
        PlayWordExample.IsEnabled=idle && hasWord;
        PlayContext.IsEnabled=idle && hasWord;
        PlayContext.ToolTip=Tr("ContextHelp");
        ToolTipService.SetShowOnDisabled(PlayContext,true);
        PlayWordExample.ToolTip=Tr("IsolatedExampleVoice", WordExampleVoice.Label);
        ToolTipService.SetShowOnDisabled(PlayWordExample,true);
        PlayExample.IsEnabled=idle && (sentenceSession==null || canFindSentence);
        PlayModelSentence.Visibility=practiceSections.Count>1 ? Visibility.Visible : Visibility.Collapsed;
        PlayModelSentence.IsEnabled=idle && canFindSentence;
        PlayModelSentence.ToolTip=canFindSentence ? Tr("ExampleSentence") : Tr("UnlocatedSentence");
        ToolTipService.SetShowOnDisabled(PlayModelSentence,true);
        ImportModel.Visibility=sentenceSession==null ? Visibility.Visible : Visibility.Collapsed;
        ImportModel.IsEnabled=idle;
        SourceCoverage.Text=track==null ? "" : Tr("AlignedCoverage",track.Words.Count(w=>w.CanPlay),track.Words.Count);
        SourceCoverage.Visibility=track!=null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void BundledExampleClick(object sender, RoutedEventArgs e) => await Safely(async () => {
        if (phase == Phase.Idle && LibraryCatalog.Find(ExampleReference)?.Sample is { } sample)
            await Play(Path.Combine(StorePaths.Base, "samples", sample), () => Tr("LibraryRecording"));
    });

    private async void ImportModelClick(object sender,RoutedEventArgs e) => await Safely(async () => {
        if (phase!=Phase.Idle || sentenceSession!=null) return;
        if (ChooseExampleFile() is { } file) await ImportModelFile(file);
    });

    private string? ChooseExampleFile()
    {
        var pick = new OpenFileDialog {Title=Tr("ImportModelTitle"),Filter=Tr("WavFiles")+"|*.wav",CheckFileExists=true};
        return pick.ShowDialog(this) == true ? pick.FileName : null;
    }

    private Task ImportModelFile(string file) => ImportExampleFor(ExampleReference, file);

    private async Task ImportExampleFor(string owner, string file)
    {
        string id=Guid.NewGuid().ToString(), draft=StorePaths.ExampleDraft(id);
        StopAudio(); phase=Phase.AligningExample; Controls(); Message(() => Tr("AligningExample"));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(draft)!);
            await Task.Run(()=>StudioAudio.Import(file,draft));
            var track=await engine.ImportExample(id,owner,Path.GetFileName(file));
            if (closing) return;
            prefs.ExampleSources[SourceKey(owner)] = "file:" + track.Id;
            if (LibraryCatalog.Key(owner) == LibraryCatalog.Key(ExampleReference))
            {
                var tracks=await engine.Examples(owner);
                ++sourceRevision;
                if (prepared!=null) prepared.Examples=tracks;
                SetSources(owner,tracks,"file:"+track.Id);
                RenderFocus();
            }
            SavePrefs();
            Message(() => Tr("ImportedExample",track.Name,track.Words.Count(w=>w.CanPlay),track.Words.Count));
        }
        finally
        {
            phase=Phase.Idle; if (!closing) Controls();
            if (File.Exists(draft)) File.Delete(draft);
        }
    }

    private sealed class SentenceAudio(Task<DemoAudio> audio)
    {
        public Task<DemoAudio> Audio { get; }=audio;
        public Task<ExampleTrack>? Timing { get; set; }
    }
    private readonly Dictionary<(string Voice,string Text,string? WordPhones),SentenceAudio> sampleCache=[];
    private readonly Queue<(string Voice,string Text,string? WordPhones)> sampleOrder=[];

    private Task? voiceDownload;
    private string? downloadingVoice;

    private async Task<bool> EnsureDemoVoice(DemoVoice voice, int revision)
    {
        bool Current() => !closing && phase == Phase.Idle && playbackRevision == revision;
        if (!voice.British) return Current();
        var installed = await engine.InstalledVoices();
        if (!Current()) return false;
        if (installed.Contains(voice.Id)) return true;

        if (voiceDownload is { } pending)
        {
            if (downloadingVoice != voice.Id)
            {
                Message(() => Tr("VoiceDownloadBusy"));
                return false;
            }
            await pending;
            return Current();
        }
        if (MessageBox.Show(this, Tr("VoiceDownloadAsk", voice.Label), Tr("VoiceDownloadTitle"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return false;

        downloadingVoice = voice.Id;
        Message(() => Tr("VoiceDownloadWait", voice.Label));
        try
        {
            voiceDownload = DownloadVoice(voice);
            await voiceDownload;
            return Current();
        }
        finally { voiceDownload = null; downloadingVoice = null; }
    }

    private static async Task DownloadVoice(DemoVoice voice)
    {
        string group = voice.Id switch { "gb-cori" => "cori", "gb-northern" => "northern", _ => throw new ArgumentOutOfRangeException(nameof(voice)) };
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            WorkingDirectory = StorePaths.Base, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true
        };
        info.Environment.Remove("PSModulePath");
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            Path.Combine(StorePaths.Base, "source", "Fetch-Models.ps1"), "-Group", group })
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException(Tr("VoiceDownloadFailed", group));
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string detail = (await error).Trim();
        if (process.ExitCode != 0) throw new IOException(Tr("VoiceDownloadFailed", group) + Environment.NewLine + detail);
    }

    private SentenceAudio DemoSample(DemoVoice voice,string phrase,string? wordPhones=null)
    {
        var key=(voice.Id,phrase,wordPhones);
        if (sampleCache.TryGetValue(key,out var entry) && !entry.Audio.IsFaulted) return entry;
        if (entry==null)
        {
            if (sampleOrder.Count>=12) sampleCache.Remove(sampleOrder.Dequeue());
            sampleOrder.Enqueue(key);
        }
        var audio=voice.British ? engine.Demo(voice.Id,phrase,isolated:wordPhones!=null) :
            Task.Run(()=>WordVoice.SynthesizeAmerican(voice,phrase,wordPhones ?? ""));
        return sampleCache[key]=new(audio);
    }

    private Task PlayTrack(ExampleTrack track,Func<string> label,double? start=null,double? end=null) =>
        PlaySound(label,()=>player.Play(StorePaths.ExampleAudio(track.Id),start,end,false));

    private Task PlayModelSection() => PlaySectionExample(ExampleSectionIndex, ExampleSentence);

    private async Task PlaySectionExample(int index, string sentence)
    {
        if (SelectedVoice.Track is { } track)
        {
            if (track.Sections.ElementAtOrDefault(index) is {CanPlay:true} section)
                await PlayTrack(track,() => track.Name+" · "+Tr("SentenceNumber",section.Index+1),section.Start,section.End);
        }
        else await PlayDemo([sentence],() => Tr("FullSentenceExample"));
    }

    private async void ModelSentenceClick(object sender,RoutedEventArgs e) => await Safely(PlayModelSection);

    private void ShowContextNotice(string text)
    {
        ContextNotice.Text=text;
        ContextNotice.Visibility=Visibility.Visible;
    }

    private async Task<(double Start,double End,string Text)?> LocateContext(SentenceAudio sample, string sentence, DemoAudio audio, int local)
    {
        if (sample.Timing==null || sample.Timing.IsFaulted || sample.Timing.IsCanceled)
            sample.Timing=engine.ExampleTiming(sentence,audio);
        try
        {
            // A cold aligner can take much longer than playing the sentence. Its result
            // stays cached, so a subsequent click can play the precise excerpt.
            var timing=await sample.Timing.WaitAsync(TimeSpan.FromSeconds(2));
            return timing.Excerpt(local,0,true);
        }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or IOException
            or System.Net.Http.HttpRequestException or OperationCanceledException) { return null; }
    }

    private async void ContextClick(object sender,RoutedEventArgs e) => await Safely(async () => {
        if (phase!=Phase.Idle || SelectedWord() is not { } target) return;
        var track=SelectedVoice.Track;
        var voice=WordExampleVoice;
        string sentence=ExampleSentence;
        int local=WordInSentence;
        Func<string> description=() => Tr("ContextExcerpt",target.Text);
        StopAudio();
        int revision=playbackRevision+1;
        bool Current() => !closing && phase==Phase.Idle && playbackRevision==revision;
        await PlaySound(() => description(),async () => {
            try
            {
                ShowContextNotice(Tr("PreparingContext"));
                if (track!=null)
                {
                    var section=track.Sections.ElementAtOrDefault(ExampleSectionIndex);
                    if (section?.CanPlay==true)
                    {
                        var part=ImportedExcerpt(track,true);
                        description=part is { } excerpt ? () => Tr("ContextExcerpt",excerpt.Text) :
                            () => Tr("ContextFullSentence",track.Name);
                        ShowContextNotice(description());
                        await player.Play(StorePaths.ExampleAudio(track.Id),part?.Start ?? section.Start,part?.End ?? section.End,false);
                        return;
                    }
                }
                if (!await EnsureDemoVoice(voice,revision))
                {
                    if (Current())
                    {
                        StopAudio();
                        ShowContextNotice(Tr("ContextVoiceNeeded",voice.Label));
                        Message(() => Tr("ContextVoiceNeeded",voice.Label));
                    }
                    return;
                }
                var sample=DemoSample(voice,sentence);
                var audio=await sample.Audio;
                if (!Current()) return;
                var clip=track==null ? await LocateContext(sample,sentence,audio,local) : null;
                if (!Current()) return;
                var pcm=audio.Pcm;
                int Frame(double t) => 2*Math.Clamp((int)Math.Round(t*audio.SampleRate),0,audio.Pcm.Length/2);
                if (clip is { } fragment && Frame(fragment.End)>Frame(fragment.Start))
                {
                    pcm=pcm[Frame(fragment.Start)..Frame(fragment.End)];
                    description=() => Tr("ContextExcerpt",fragment.Text);
                }
                else description=() => Tr("ContextFullSentence",voice.Label);
                ShowContextNotice(description());
                Message(() => Tr("Playing",description()));
                await player.PlayPcm(pcm,new WaveFormat(audio.SampleRate,16,1));
            }
            catch (Exception) when (!Current()) { }
            catch (Exception e) { ShowContextNotice(Diagnostic(e.Message)); throw; }
        });
    });
}
