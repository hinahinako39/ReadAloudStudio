using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

public partial class MainWindow
{
    private readonly CancellationTokenSource setupLifetime = new();
    private CancellationTokenSource? installCancel;
    private Task? installTask;
    private Task<bool>? nvidiaCheck;
    private SpeechPlan? speechPlan;
    private SetupProgress? lastProgress;
    private string? setupError;
    private bool componentsReady, checkedComponents, workspaceLoaded, replayGuide, closingSetup, setupCancelled;
    private int guideStep, noteStep, noteRevision, chosenGoal;
    private GuideNoteAdorner? guideNote;
    private string? guidedRecording;

    private void ConnectOnboarding()
    {
        Guide.Start.Click+=(_,_)=>ShowGuideStep(2);
        Guide.Skip.Click+=(_,_)=>EndGuide();
        Guide.GoRead.Click+=(_,_)=>BeginGuidedReading();
        Guide.Chinese.Click+=(_,_)=>ApplyUiLanguage(UiText.Chinese);
        Guide.English.Click+=(_,_)=>ApplyUiLanguage(UiText.English);
        Guide.Cuda.Checked+=(_,_)=>RefreshSetup();
        Guide.Cuda.Unchecked+=(_,_)=>RefreshSetup();
        Guide.Prepare.Click+=async (_,_)=>await PrepareClick();
        Guide.Cancel.Click+=(_,_)=>CancelTransfer();
        Guide.Log.Click+=(_,_)=>OpenGuideFile(SpeechSetup.LogPath);
        Guide.Goal10.Click+=(_,_)=>chosenGoal=10;
        Guide.Goal20.Click+=(_,_)=>chosenGoal=20;
        Guide.Goal40.Click+=(_,_)=>chosenGoal=40;
        Activated+=(_,_)=>RefreshSetup();
        Motion.PropertyChanged+=GuideMotionChanged;
        AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((_,e)=>{
            if (guideStep==4 && e.OriginalSource is ButtonBase b && ShellRoot.IsAncestorOf(b) &&
                !Guide.IsAncestorOf(b) && b!=RecordButton) EndGuide();
        }),true);
        AddHandler(ButtonBase.PreviewMouseDownEvent,new MouseButtonEventHandler(GuideOtherAction),true);
    }

    private void StartOnboarding()
    {
        if (!prefs.OnboardingCompleted) OpenGuide(1,false);
        ShowComponentState();
        _=CheckStartup();
    }

    private async Task CheckStartup()
    {
        try
        {
            await InspectAndLoad(setupLifetime.Token);
            if (!closing && componentsReady && guideStep==2 && replayGuide) ShowGuideStep(3);
        }
        catch (OperationCanceledException) when (setupLifetime.IsCancellationRequested) { }
        catch (Exception ex) { if (!closing) ReportSetupError(ex); }
        finally
        {
            if (!closing) { checkedComponents=true; ShowComponentState(); RefreshSetup(); if (guideStep==2) FocusGuideButton(Guide.Prepare); }
        }
    }

    private async Task InspectAndLoad(CancellationToken token)
    {
        speechPlan=await SpeechSetup.Inspect(StorePaths.Base,token);
        token.ThrowIfCancellationRequested();
        if (!speechPlan.HasCore) { componentsReady=false; return; }
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        EngineHealth health;
        try { health=await engine.Health(timeout.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException(Tr("SetupHealthError")); }
        token.ThrowIfCancellationRequested();
        if (health.Device?.Kind is not ("cpu" or "cuda")) throw new IOException(Tr("SetupHealthError"));
        ShowDevice(health.Device);
        componentsReady=true;
        if (!workspaceLoaded)
        {
            await LoadWorkspace();
            token.ThrowIfCancellationRequested();
            workspaceLoaded=true;
            if (page!=StudioPage.Home) ShowPage(page,progressView);
        }
    }
    private void ShowComponentState()
    {
        SetupBanner.Visibility=VisibleWhen(!componentsReady);
        SetupBannerText.SetResourceReference(TextBlock.TextProperty,checkedComponents?"Ui.SetupBanner":"Ui.SetupChecking");
        SetupBannerAction.Visibility=VisibleWhen(checkedComponents);
        if (checkedComponents && !componentsReady) Message(()=>Tr("SetupBanner"));
        PageFrame.Visibility=componentsReady ? Visibility.Visible : Visibility.Collapsed;
        if (!componentsReady && checkedComponents) { phase=Phase.Idle; Controls(); }
    }

    private void OpenGuide(int step,bool replay)
    {
        if (installCancel!=null || phase is Phase.Recording or Phase.OpeningMic or Phase.Assessing) return;
        if (guideStep==4) EndGuide();
        replayGuide=replay;
        chosenGoal=prefs.DailySentenceGoal is 10 or 20 or 40 ? prefs.DailySentenceGoal : 20;
        Guide.Goal10.IsChecked=chosenGoal==10;
        Guide.Goal20.IsChecked=chosenGoal==20;
        Guide.Goal40.IsChecked=chosenGoal==40;
        ShowGuideStep(step);
    }

    private void ShowGuideStep(int step)
    {
        guideStep=step;
        Guide.Welcome.Visibility=VisibleWhen(step==1);
        Guide.Setup.Visibility=VisibleWhen(step==2);
        Guide.Goal.Visibility=VisibleWhen(step==3);
        for (int i=0;i<Guide.Dots.Children.Count;i++)
            ((Ellipse)Guide.Dots.Children[i]).SetResourceReference(Shape.FillProperty,i+1==step?"Brand.Highlight":"Surface.Card");
        AutomationProperties.SetName(Guide.Dots,Tr("GuideStepNumber",step));
        OnboardOverlay.Visibility=Visibility.Visible;
        Masthead.IsEnabled=BodyScroll.IsEnabled=SetupBanner.IsEnabled=StatusBar.IsEnabled=false;
        Guide.English.IsChecked=UiText.LanguageCode==UiText.English;
        Guide.Chinese.IsChecked=!Guide.English.IsChecked;
        AnimateEntry(Guide.StepBody,Guide.StepOffset);
        if(step==2)
        {
            RefreshSetup();
            if (componentsReady && checkedComponents && replayGuide) { QueueReadyAdvance(); }
            else if(!componentsReady) _=ShowHardwareChoice();
        }
        FocusGuideButton(step==1?Guide.Start:step==3?Guide.GoRead:Guide.Prepare);
    }

    private static Visibility VisibleWhen(bool show) => show?Visibility.Visible:Visibility.Collapsed;
    private void FocusGuideButton(Button button) => Dispatcher.InvokeAsync(()=>
    {
        if (button.IsVisible && button.IsEnabled) button.Focus();
        else if (guideStep is >=1 and <=3) OnboardOverlay.Focus();
    },DispatcherPriority.Input);
    private async Task ShowHardwareChoice()
    {
        nvidiaCheck??=SpeechSetup.HasNvidia(setupLifetime.Token);
        bool available=await nvidiaCheck;
        if (!closing) Guide.Cuda.Visibility=VisibleWhen(available);
    }
    private void QueueReadyAdvance() => Dispatcher.InvokeAsync(()=>
    {
        if (!closing && guideStep==2 && replayGuide && componentsReady && installCancel==null) ShowGuideStep(3);
    },DispatcherPriority.Background);

    private static string SizeText(long bytes) => bytes>=1_000_000_000 ? Tr("SetupGb",bytes/1e9) : Tr("SetupMb",(long)Math.Ceiling(bytes/1e6));
    private void RefreshSetup()
    {
        if (guideStep!=2) return;
        bool busy=installCancel!=null, ready=componentsReady && !busy && checkedComponents;
        bool checking=!checkedComponents && !busy;
        bool plan=!busy && !checking && !ready && speechPlan!=null;
        Guide.Checking.Visibility=VisibleWhen(checking);
        Guide.Plan.Visibility=VisibleWhen(plan);
        Guide.Ready.Visibility=VisibleWhen(ready);
        Guide.Transfer.Visibility=VisibleWhen(busy);
        Guide.Skip.IsEnabled=!busy;
        Guide.Failure.Visibility=VisibleWhen(!busy && !checking && !ready && (setupError!=null || setupCancelled));
        Guide.FailureHint.Visibility=Guide.Log.Visibility=VisibleWhen(setupError!=null);
        Guide.Reason.Text=setupError??(setupCancelled?Tr("SetupCancelled"):"");
        Guide.Prepare.Visibility=VisibleWhen(!busy && !checking);
        Guide.Prepare.IsEnabled=true;
        Guide.Prepare.Content=Tr(ready?"GuideContinue":setupError!=null?"SetupRetry":"SetupPrepare");
        if (plan)
        {
            bool cuda=Guide.Cuda.IsChecked==true;
            long required=speechPlan!.RequiredSpace(cuda),free=SpeechSetup.FreeSpace();
            Guide.Estimate.Text=Tr("SetupEstimate",SizeText(speechPlan.Download(cuda)));
            Guide.Disk.Text=Tr(free<required?"SetupSpaceLow":"SetupSpace",SizeText(required),SizeText(free));
            Guide.Prepare.IsEnabled=free>=required;
        }
        if (ready)
        {
            Guide.Device.Text=Tr("SetupDevice",Tr(currentDevice?.Kind=="cuda"?"SetupNvidia":"SetupCpu"));
            Guide.Coach.Text=coachSettings.CurrentProvider is { } provider ? Tr("SetupCoachActive",provider.Label) : Tr("SetupCoachOff");
        }
        if (busy) RenderTransfer();
    }
    private async Task PrepareClick()
    {
        if (guideStep!=2 || installCancel!=null || !checkedComponents) return;
        if (componentsReady) { ShowGuideStep(3); return; }
        if (speechPlan==null)
        {
            setupError=null; checkedComponents=false; RefreshSetup();
            await CheckStartup(); return;
        }
        if (!Guide.Prepare.IsEnabled) return;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(setupLifetime.Token);
        installCancel=cancel;
        try { await (installTask=RunInstall(cancel.Token)); }
        finally
        {
            installCancel=null; installTask=null;
            if (!closing)
            {
                ShowComponentState(); RefreshSetup();
                if (!closingSetup && guideStep==2 && componentsReady) ShowGuideStep(3);
                else if (!closingSetup && guideStep==2) FocusGuideButton(Guide.Prepare);
            }
        }
    }
    private async Task RunInstall(CancellationToken token)
    {
        setupCancelled=false; setupError=null; lastProgress=null;
        Guide.Overall.Value=0; Guide.Cancel.IsEnabled=true;
        RefreshSetup(); FocusGuideButton(Guide.Cancel);
        try
        {
            await engine.StopWorker();
            await SpeechSetup.Install(Guide.Cuda.IsChecked==true,new Progress<SetupProgress>(p=>{
                if (installCancel?.Token!=token || token.IsCancellationRequested) return;
                lastProgress=p; RenderTransfer();
            }),token);
            lastProgress=new("verify",1,1,"",null,null); RenderTransfer();
            await InspectAndLoad(token);
            if (!componentsReady) throw new IOException(Tr("SetupHealthError"));
            Guide.Overall.Value=100;
        }
        catch (OperationCanceledException) when(token.IsCancellationRequested) { setupCancelled=true; }
        catch (Exception ex) { ReportSetupError(ex); }
        if (!componentsReady && !closingSetup)
        {
            try { speechPlan=await SpeechSetup.Inspect(StorePaths.Base,setupLifetime.Token); }
            catch (Exception ex) when (!closing) { ReportSetupError(ex); }
        }
    }
    private void RenderTransfer()
    {
        var p=lastProgress;
        Guide.Stage.Text=Tr("SetupStage"+(p?.Stage??"python"));
        Guide.Overall.Value=Math.Max(Guide.Overall.Value,p?.Percent(speechPlan?.PendingModels??[])??0);
        bool exact=p?.Of>0 && p.Bytes.HasValue;
        Guide.FileLabel.Text=exact?Tr("SetupFileBytes",p!.Label,SizeText(p.Bytes!.Value),SizeText(p.Of!.Value)):p?.Label??"";
        Guide.FileProgress.IsIndeterminate=Motion.Enabled && !exact;
        Guide.FileProgress.Value=exact?Math.Clamp(100.0*p!.Bytes!.Value/p.Of!.Value,0,100):0;
    }
    private void GuideMotionChanged(object? sender,PropertyChangedEventArgs args)
    {
        if (installCancel!=null) RenderTransfer();
    }
    private void CancelTransfer()
    {
        Guide.Cancel.IsEnabled=false;
        installCancel?.Cancel();
    }
    private void ReportSetupError(Exception error)
    {
        string reason=Diagnostic(error.GetBaseException().Message.Trim());
        setupError=Tr("SetupFailure",reason.Length>400?reason[..400]+"…":reason);
        try { File.AppendAllText(SpeechSetup.LogPath,DateTimeOffset.Now+" "+error+Environment.NewLine); }
        catch (Exception e) when(e is IOException or UnauthorizedAccessException) { }
    }
    private void HideGuideCard()
    {
        OnboardOverlay.Visibility=Visibility.Collapsed;
        Masthead.IsEnabled=BodyScroll.IsEnabled=SetupBanner.IsEnabled=StatusBar.IsEnabled=true;
    }
    private void EndGuide()
    {
        if (installCancel!=null) return;
        HideGuideCard();
        guideNote?.Remove();guideNote=null;
        guideStep=noteStep=0; guidedRecording=null;
        prefs.OnboardingCompleted=true; SavePrefs();
    }
    private async void BeginGuidedReading()
    {
        if (guideStep!=3 || !componentsReady || phase!=Phase.Idle) return;
        var sample=libraryTexts.FirstOrDefault(t=>t.Id=="worth-it");
        if (sample==null) { Message(()=>Tr("SetupSampleMissing")); return; }
        prefs.DailySentenceGoal=chosenGoal; prefs.PreReadingHints=true; HomePage.SetGoal(chosenGoal);
        HideGuideCard();
        OpenLibraryReading(sample.Body);
        guideStep=4; ShowReadingNote(1); Controls();
        if (preparingReference is { IsCompleted:false } pending)
        {
            await pending;
            if (!closing && guideStep==4 && noteStep==1) ShowReadingNote(1);
        }
    }
    private void ShowReadingNote(int step)
    {
        int revision=++noteRevision;
        guideNote?.Remove(); guideNote=null; noteStep=step;
        if (guideStep!=4 || step==0 || closing) return;
        FrameworkElement target;
        string message;
        switch (step)
        {
            case 1:
                target=HintsVisible && readerTokens.TryGetValue(1,out var exampleWord)?exampleWord:PaperRows;
                message=HintsVisible?"GuideReadingHints":preparingReference is {IsCompleted:false}?"GuidePreparingHints":"GuideHintsUnavailable";
                break;
            case 2: target=RecordButton;message="GuideRecord";break;
            case 3:
                FrameworkElement? marked=reviewWords.Length>0?readerTokens.GetValueOrDefault(reviewWords[0]):null;
                target=marked??Total;message=marked!=null?"GuideMarked":"GuideClear";break;
            default: target=HomeNav;message="GuideHome";break;
        }
        if (step==2) Controls();
        target.BringIntoView();
        Dispatcher.InvokeAsync(()=>{
            if (closing || guideStep!=4 || revision!=noteRevision) return;
            var layer=AdornerLayer.GetAdornerLayer(ShellRoot);
            if (layer==null) return;
            guideNote=new GuideNoteAdorner(ShellRoot,target,message,step==2 || message=="GuidePreparingHints"?null:step==4?"GuideFinish":"GuideGotIt",
                AdvanceNote,EndGuide,layer);
            if (guideNote.Next!=null) guideNote.Next.Focus(); else if (step==2) RecordButton.Focus(); else guideNote.Skip.Focus();
        },DispatcherPriority.Loaded);
    }
    private void AdvanceNote()
    {
        if (guideStep!=4) return;
        if (noteStep==4) { EndGuide(); ShowPage(StudioPage.Home); }
        else if (noteStep is 1 or 3 && guideNote?.Next!=null) ShowReadingNote(noteStep+1);
    }
    private void OnGuidedCapture(string id)
    {
        if (guideStep==4 && noteStep==2) { guidedRecording=id; ShowReadingNote(0); }
    }
    private void OnGuidedScore(Attempt result)
    {
        if (guideStep!=4 || guidedRecording!=result.Id) return;
        guidedRecording=null;
        ShowReadingNote(result.Reliable?3:2);
    }
    private void OnGuidedRecordingFailed()
    {
        if (guideStep==4 && guidedRecording!=null) { guidedRecording=null; ShowReadingNote(2); }
    }
    private void GuideOtherAction(object sender,MouseButtonEventArgs e)
    {
        if (guideStep!=4 || e.OriginalSource is not DependencyObject source || source is not Visual) return;
        if (guideNote?.IsAncestorOf(source)==true || RecordButton.IsAncestorOf(source) || source==RecordButton) return;
        for (var node=source;node!=null;node=VisualTreeHelper.GetParent(node))
        {
            if (node is ButtonBase or ComboBox) { EndGuide();return; }
            if (node==ShellRoot) return;
        }
    }
    private bool HandleGuideKeys(KeyEventArgs e)
    {
        if (guideStep==0) return !componentsReady;
        if (e.Key==Key.Escape)
        {
            e.Handled=true;
            if (installCancel==null) EndGuide();
            return true;
        }
        if (guideStep==4)
        {
            if (e.Key==Key.Enter && noteStep is 1 or 3 or 4 && !ReferenceEquals(Keyboard.FocusedElement,guideNote?.Skip))
            { e.Handled=true; if (!e.IsRepeat) AdvanceNote(); return true; }
            return false;
        }
        if (e.Key==Key.Enter && Keyboard.FocusedElement!=Guide.Skip &&
            Keyboard.FocusedElement!=Guide.Cancel && Keyboard.FocusedElement!=Guide.Log)
        {
            e.Handled=true;
            if(!e.IsRepeat)
            {
                if(guideStep==1)ShowGuideStep(2);
                else if(guideStep==2 && Guide.Prepare.IsEnabled && Guide.Prepare.IsVisible)_=PrepareClick();
                else if(guideStep==3)BeginGuidedReading();
            }
        }
        return true;
    }
    private void HelpClick(object sender,RoutedEventArgs e)
    {
        HelpButton.ContextMenu.PlacementTarget=HelpButton;
        HelpButton.ContextMenu.Placement=PlacementMode.Bottom; HelpButton.ContextMenu.IsOpen=true;
    }
    private void ReplayGuideClick(object s,RoutedEventArgs e) => OpenGuide(1,true);
    private void GoPrepareClick(object s,RoutedEventArgs e) => OpenGuide(2,false);
    private void UserGuideClick(object s,RoutedEventArgs e)
    {
        string path=System.IO.Path.Combine(StorePaths.Base,"user-guide.zh-CN.txt");
        OpenGuideFile(File.Exists(path)?path:System.IO.Path.Combine(StorePaths.Base,"使用说明.txt"));
    }
    private void OpenGuideFile(string path)
    {
        try { Process.Start(new ProcessStartInfo(path){UseShellExecute=true}); }
        catch (Exception ex) { Message(()=>Tr("GuideOpenFailed",Diagnostic(ex.Message))); }
    }
    private async void CloseAfterSetup()
    {
        closingSetup=true; CancelTransfer();
        if(installTask!=null) await installTask;
        _ = Dispatcher.InvokeAsync(Close,DispatcherPriority.Background);
    }
}
