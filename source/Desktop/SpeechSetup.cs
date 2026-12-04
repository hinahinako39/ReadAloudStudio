using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ReadAloudStudio;

internal sealed record RuntimeParts(bool Python, string Torch, long MissingPackageBytes);
internal sealed record SpeechPlan(RuntimeParts Runtime, long PythonDownload, long ModelDownload, bool ModelsReady)
{
    internal const long PythonArchive = 25_491_206, AllPackages = 185_000_000;
    internal long[] PendingModels { get; init; } = [];
    private long TorchDownload(bool cuda) => Runtime.Torch == (cuda ? "2.8.0+cu128" : "2.8.0+cpu")
        ? 0 : cuda ? 3_400_000_000L : 619_400_000;
    internal long Download(bool cuda) => PythonDownload + TorchDownload(cuda) + Runtime.MissingPackageBytes + ModelDownload;
    // Wheel, unpacked libraries, temporary files and model snapshots must coexist during setup.
    internal long RequiredSpace(bool cuda) => (Runtime.Python ? 0 : 180_000_000) +
        4 * (TorchDownload(cuda) + Runtime.MissingPackageBytes) + ModelDownload + 64_000_000;
    internal bool HasCore => Runtime.Python && (Runtime.Torch is "2.8.0+cpu" or "2.8.0+cu128") &&
        Runtime.MissingPackageBytes == 0 && ModelsReady;
}

internal sealed record SetupProgress(string Stage, int Step, int Total, string Label, long? Bytes, long? Of)
{
    private static readonly Regex Format = new(@"^STEFN-PROGRESS stage=(python|torch|packages|models|verify|done) step=(\d+) total=(\d+) label=(.+?)(?: bytes=(\d+) of=(\d+))?$", RegexOptions.CultureInvariant);
    internal static SetupProgress? Parse(string line)
    {
        var m = Format.Match(line);
        if (!m.Success || !int.TryParse(m.Groups[2].Value,out int step) || !int.TryParse(m.Groups[3].Value,out int total)
            || step < 1 || total < step) return null;
        long? bytes = long.TryParse(m.Groups[5].Value,out long b) ? b : null;
        long? of = long.TryParse(m.Groups[6].Value,out long o) && o > 0 ? o : null;
        return new(m.Groups[1].Value,step,total,m.Groups[4].Value,bytes,of);
    }
    internal double Percent(IReadOnlyList<long> pendingModels)
    {
        (double start,double weight) = Stage switch {
            "python" => (0,5), "torch" => (5,25), "packages" => (30,15),
            "models" => (45,51), "verify" => (96,3), _ => (99,0) };
        double fraction = Of is > 0 && Bytes.HasValue ? Math.Clamp((double)Bytes.Value / Of.Value,0,1) : 0;
        long bytes=Stage=="models" && pendingModels.Count==Total ? pendingModels.Sum() : 0;
        if (bytes>0)
        {
            double transferred=pendingModels.Take(Step-1).Sum()+pendingModels[Step-1]*fraction;
            return start+weight*transferred/bytes;
        }
        return start+weight*(Step-1+fraction)/Total;
    }
}

internal static class SpeechSetup
{
    private sealed record Model(string Group,string Id,string Revision,ModelFile[] Files);
    private sealed record ModelFile(string Name,long Bytes,string? Sha256);
    internal static readonly string LogPath = Path.Combine(StorePaths.Root,"runtime.log");
    private static readonly string Shell = Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
    private const string PythonFile = "cpython-3.11.18+20261124-x86_64-pc-windows-msvc-install_only_stripped.tar.gz";
    private const string PythonHash = "ae1f5a86e700982f23eefec97fd71622a5719b5b7b952c0a43bad94c63a47825";
    private static ProcessStartInfo Hidden(string file,params string[] args)
    {
        var info = new ProcessStartInfo(file) { WorkingDirectory=StorePaths.Base,CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8 };
        if (file==Shell) info.Environment.Remove("PSModulePath");
        foreach (string arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree:true); }
        catch (InvalidOperationException) { }
    }

    private static async Task<string> Query(ProcessStartInfo info,CancellationToken cancel)
    {
        using var process = Process.Start(info) ?? throw new IOException(info.FileName);
        using var registration = cancel.Register(() => Kill(process));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await Task.WhenAll(stdout,stderr,process.WaitForExitAsync()).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        return process.ExitCode == 0 ? await stdout : "";
    }

    private static async Task<bool> Matches(string path,long bytes,string? digest,CancellationToken cancel)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != bytes) return false;
        if (digest == null) return true;
        using var input = file.OpenRead();
        return string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(input,cancel).ConfigureAwait(false)),digest,StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task<SpeechPlan> Inspect(string root,CancellationToken cancel)
    {
        var runtime = new RuntimeParts(false,"",SpeechPlan.AllPackages);
        string python = Path.Combine(root,@"runtime\python\python.exe");
        if (File.Exists(python))
        {
            try
            {
                string result = await Query(Hidden(python,"-I","-B","-X","utf8",Path.Combine(root,"source","install_runtime.py"),"--inspect"),cancel).ConfigureAwait(false);
                if (result.Length > 0 && JsonSerializer.Deserialize<RuntimeParts>(result,StorePaths.Json) is { Python:true } parts) runtime=parts;
            }
            catch (Exception e) when (e is Win32Exception or IOException or JsonException) { }
        }
        long pythonBytes = 0;
        if (!runtime.Python && !await Matches(Path.Combine(root,"runtime","setup-3.11.18",PythonFile),SpeechPlan.PythonArchive,PythonHash,cancel).ConfigureAwait(false))
            pythonBytes=SpeechPlan.PythonArchive;
        var models=JsonSerializer.Deserialize<Model[]>(await File.ReadAllTextAsync(Path.Combine(root,"source","models.json"),cancel).ConfigureAwait(false),StorePaths.Json)
            ?? throw new InvalidDataException("models.json");
        long missing=0;
        bool ready=true;
        var core=models.Where(m=>m.Group is "phones" or "asr").ToArray();
        if (core.Count(m=>m.Group=="phones")!=1 || core.Count(m=>m.Group=="asr")!=1) throw new InvalidDataException("models.json");
        var pendingFiles=new List<long>();
        // Fetch-Models emits file steps in manifest order, including already verified files.
        foreach (var m in core)
        {
            string cache=Path.Combine(root,"engine","models","hub","models--"+m.Id.Replace("/","--"));
            string pointer=Path.Combine(cache,"refs","main");
            ready &= File.Exists(pointer) && (await File.ReadAllTextAsync(pointer,cancel).ConfigureAwait(false)).Trim()==m.Revision;
            foreach (var f in m.Files)
            {
                bool valid=await Matches(Path.Combine(cache,"snapshots",m.Revision,f.Name),f.Bytes,f.Sha256,cancel).ConfigureAwait(false);
                pendingFiles.Add(valid?0:f.Bytes);
                if (valid) continue;
                missing+=f.Bytes;ready=false;
            }
        }
        return new(runtime,pythonBytes,missing,ready){PendingModels=pendingFiles.ToArray()};
    }

    internal static long FreeSpace() => new DriveInfo(Path.GetPathRoot(StorePaths.Base)!).AvailableFreeSpace;

    internal static async Task<bool> HasNvidia(CancellationToken cancel)
    {
        using var time=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        time.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            try { if ((await Query(Hidden("nvidia-smi.exe","-L"),time.Token)).Contains("GPU",StringComparison.OrdinalIgnoreCase)) return true; }
            catch (Win32Exception) { }
            string cards=await Query(Hidden(Shell,"-NoProfile","-NonInteractive","-Command",
                "Get-CimInstance Win32_VideoController | Select-Object -ExpandProperty Name"),time.Token);
            return cards.Contains("NVIDIA",StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is TimeoutException or Win32Exception or OperationCanceledException or IOException) { return false; }
    }

    internal static async Task Install(bool cuda,IProgress<SetupProgress> progress,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var info=Hidden(Shell,"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",Path.Combine(StorePaths.Base,"Install-Stefn.ps1"));
        if (cuda) info.ArgumentList.Add("-Cuda");
        using var log=new StreamWriter(new FileStream(LogPath,FileMode.Append,FileAccess.Write,FileShare.ReadWrite),new UTF8Encoding(false)){AutoFlush=true};
        using var process=Process.Start(info) ?? throw new IOException(info.FileName);
        using var registration=cancel.Register(()=>Kill(process));
        var last=new Queue<string>();
        string? detail=null;
        async Task Drain(StreamReader reader,bool error)
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lock (log)
                {
                    log.WriteLine(line);
                    if (SetupProgress.Parse(line) is { } item) progress.Report(item);
                    else if (error && !string.IsNullOrWhiteSpace(line))
                    {
                        string clean=line.Trim();
                        if (clean.StartsWith("curl:",StringComparison.OrdinalIgnoreCase)) detail??=clean;
                        else if (clean.StartsWith("ERROR:",StringComparison.OrdinalIgnoreCase) && detail==null)
                        {
                            int curl=clean.IndexOf("curl: (",StringComparison.OrdinalIgnoreCase);
                            detail=curl>=0 ? clean[curl..] : clean[6..].Trim();
                        }
                        if (!line.StartsWith(' ') && !clean.StartsWith('+') && !clean.StartsWith("At ") &&
                            !char.IsDigit(clean[0]) && !clean.EndsWith(" :") && !clean.StartsWith('%'))
                        {
                            if (last.Count==2) last.Dequeue();
                            last.Enqueue(clean);
                        }
                    }
                }
            }
        }
        try
        {
            await Task.WhenAll(Drain(process.StandardOutput,false),Drain(process.StandardError,true),process.WaitForExitAsync()).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if (process.ExitCode!=0)
                throw new IOException(detail ?? (last.Count==0 ? UiText.Tr("SetupExitError",process.ExitCode) : string.Join(Environment.NewLine,last)));
        }
        finally { Kill(process); }
    }
}
