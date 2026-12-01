using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

internal static class BuiltInCoach
{
    private const string LegacyModel = "Qwen2.5-1.5B-Instruct";
    private static readonly string Hub = Path.Combine(StorePaths.Base, "engine", "models", "hub");
    private static readonly string Cache = Path.Combine(Hub, "models--Qwen--" + LegacyModel);
    private static readonly string Runner = Path.Combine(StorePaths.Base,"runtime","llama","llama-completion.exe");
    private static readonly string QuantizedWeights = Path.Combine(Hub,"models--Qwen--Qwen2.5-3B-Instruct-GGUF","snapshots",
        "7dabda4d13d513e3e842b20f0d435c732f172cbe","qwen2.5-3b-instruct-q4_k_m.gguf");
    private static bool QuantizedAvailable => File.Exists(Runner) && File.Exists(QuantizedWeights);
    public static string Model => QuantizedAvailable ? "Qwen2.5-3B-Instruct Q4_K_M" : LegacyModel;
    private static string? Snapshot()
    {
        try
        {
            var revision = File.ReadAllText(Path.Combine(Cache, "refs", "main")).Trim();
            if (revision.Length != 40 || !revision.All(Uri.IsHexDigit)) return null;
            string folder = Path.Combine(Cache, "snapshots", revision);
            return File.Exists(Path.Combine(folder, "model.safetensors")) ? folder : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
    public static bool Available => QuantizedAvailable || Snapshot() != null;

    public static async Task<string> Ask(string instruction, string input, bool test, CancellationToken cancel)
    {
        bool quantized=QuantizedAvailable;
        string folder=quantized ? QuantizedWeights : Snapshot() ?? throw new InvalidOperationException(Tr("CoachMissingBuiltIn"));
        var python = Path.Combine(StorePaths.Base, "runtime", "python", "python.exe");
        var script = Path.Combine(StorePaths.Base, "engine", "reading_coach.py");
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo(quantized ? Runner : python) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8 };
        string? promptFile=null;
        string? schemaFile=null;
        using var process = new Process { StartInfo = info };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        cancel.ThrowIfCancellationRequested();
        try
        {
            if (quantized)
            {
                bool explain=instruction.StartsWith(ReadingCoach.DiagnosisPrompt,StringComparison.Ordinal);
                bool sentence=instruction.StartsWith(SentenceCoach.ChinesePrompt,StringComparison.Ordinal)
                    || instruction.StartsWith(SentenceCoach.EnglishPrompt,StringComparison.Ordinal);
                promptFile=Path.Combine(Path.GetTempPath(),"readaloud-"+Guid.NewGuid().ToString("N")+".txt");
                string safeInput=input.Replace("<|","\\u003c|",StringComparison.Ordinal);
                string prompt="<|im_start|>system\n"+instruction+"<|im_end|>\n<|im_start|>user\n"+safeInput+"<|im_end|>\n<|im_start|>assistant\n";
                await File.WriteAllTextAsync(promptFile,prompt,utf8,timeout.Token);
                foreach (var arg in new[]{ "-m",folder,"-t","4","-c",explain || test ? "4096" : "8192","-n",
                    test ? "24" : explain ? "320" : sentence ? "700" : "1400","--temp","0","--no-warmup","--no-conversation",
                    "--no-display-prompt","--simple-io","-f",promptFile })
                    info.ArgumentList.Add(arg);
                if (sentence)
                {
                    using var data=JsonDocument.Parse(input);
                    schemaFile=Path.ChangeExtension(promptFile,"schema.json");
                    await File.WriteAllTextAsync(schemaFile,SentenceCoach.Schema(data.RootElement.GetProperty("spans")),utf8,timeout.Token);
                    info.ArgumentList.Add("-jf");
                    info.ArgumentList.Add(schemaFile);
                }
                else if (explain)
                {
                    using var payload=JsonDocument.Parse(input);
                    var pairs=payload.RootElement.GetProperty("differences").EnumerateObject().Select(pair =>
                    {
                        object Sentence(string term) => new { type="string",pattern="^"+term+" · .+$" };
                        var fields=new Dictionary<string,object> {
                            ["feature"]=new { type="string",@enum=new[]{pair.Name} },
                            ["target"]=Sentence(pair.Value[0].GetString()!),["contrast"]=Sentence(pair.Value[1].GetString()!),
                            ["practice"]=new { type="string" }
                        };
                        return new { type="object",properties=fields,required=fields.Keys,additionalProperties=false };
                    }).ToArray();
                    info.ArgumentList.Add("-j");
                    info.ArgumentList.Add(pairs.Length==1 ? JsonSerializer.Serialize(pairs[0]) : JsonSerializer.Serialize(new { oneOf=pairs }));
                }
            }
            else foreach (var argument in new[] { "-I","-X","utf8",script,folder }) info.ArgumentList.Add(argument);
            if (!process.Start()) throw new InvalidOperationException(Tr("CoachLocalFailed"));
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                if (!quantized)
                {
                    var request = JsonSerializer.Serialize(new { instruction, input, maxTokens = test ? 24 : 1400 });
                    await process.StandardInput.WriteAsync(request.AsMemory(), timeout.Token);
                }
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                string reply = await output;
                if (process.ExitCode != 0) throw new InvalidOperationException(Tr("CoachLocalFailed"));
                if (quantized)
                {
                    string result=reply.Trim();
                    const string end="[end of text]";
                    if (result.EndsWith(end,StringComparison.Ordinal)) result=result[..^end.Length].TrimEnd();
                    return result.Length>0 ? result : throw CoachClient.BadReply();
                }
                using var data = JsonDocument.Parse(reply);
                return CoachClient.String(data.RootElement, "answer") is { Length: > 0 } answer ? answer : throw CoachClient.BadReply();
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (process.HasExited) { }
                }
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new InvalidOperationException(Tr("CoachTimeout")); }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException)
        { throw new InvalidOperationException(Tr("CoachLocalFailed")); }
        catch (JsonException) { throw CoachClient.BadReply(); }
        finally
        {
            if (promptFile!=null) File.Delete(promptFile);
            if (schemaFile!=null) File.Delete(schemaFile);
        }
    }
}
