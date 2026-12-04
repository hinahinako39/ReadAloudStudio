using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

internal sealed record FollowPosition(int Cursor, double End, bool Waiting = false, bool Searching = false);

public partial class MainWindow
{
    private int followCursor = -1, lastRequestBytes, followStartBytes;
    private double lastHeard = -.1;
    private bool followingBusy, followUnavailable;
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
        PaperScroll.StopFollowing();
        BodyScroll.StopFollowing();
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
        if (update.Cursor < 0 || update.Cursor >= paperWordCount) return;
        followCursor = update.Cursor;
        lastHeard = update.End;
        int next = practiceSections.FindIndex(s => s.Contains(followCursor));
        if (next >= 0 && next != sectionIndex)
        {
            sectionIndex = next;
            RenderSection(followCursor,following:true);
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
            HighlightReader(index,false);
            if (phase == Phase.Recording) RequestPaperPosition();
            RenderFocus(); DrawWave(); Controls();
        }
        if (phase == Phase.Idle) BringFeedbackIntoView();
    }

}
