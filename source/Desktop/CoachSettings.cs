using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

internal sealed record CoachProvider(string Id, string Name, string BaseUrl, bool RequiresKey = true)
{
    public static readonly CoachProvider Off = new("off", "", "", false);
    public static readonly CoachProvider BuiltIn = new("builtin", "Qwen", "", false);
    public static readonly CoachProvider[] All = [
        BuiltIn,
        new("ollama", "Ollama", "http://127.0.0.1:11434/v1", false),
        new("lmstudio", "LM Studio", "http://127.0.0.1:1234/v1", false),
        new("openai", "OpenAI", "https://api.openai.com/v1"),
        new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1"),
        new("deepseek", "DeepSeek", "https://api.deepseek.com"),
        new("qwen", "Qwen", ""),
        new("gemini", "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai"),
        new("claude", "Anthropic Claude", "https://api.anthropic.com/v1"),
        new("custom", "", "", false)
    ];
    public string Label => Id switch { "off" => Tr("CoachUnconfigured"),
        "builtin" => Tr("CoachBuiltIn", BuiltInCoach.Available ? BuiltInCoach.Model : Name),
        "custom" => Tr("CoachCustom"), "qwen" => Tr("CoachQwen"), _ => Name };
    public string SuggestedModel => Id switch {
        "openrouter" => "qwen/qwen3.6-plus", "deepseek" => "deepseek-flash", "qwen" => "qwen-plus", _ => ""
    };
    public bool EditableAddress => BaseUrl.Length == 0 && this != BuiltIn && this != Off;

    public Uri Address(string? entered)
    {
        string value = EditableAddress ? entered?.Trim() ?? "" : BaseUrl;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Host.Length == 0 ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidOperationException(Tr("CoachBadAddress"));
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }
}

internal sealed record CoachConnection(CoachProvider Provider, Uri? Address, string Model, string Key)
{
    public Uri ApiAddress => Address ?? throw new InvalidOperationException();
}
internal sealed record CoachProfile(string Address, string Model, string ProtectedKey);

internal sealed class CoachSettings
{
    public string? Active { get; set; }
    public Dictionary<string, CoachProfile> Profiles { get; set; } = [];
    private static string FilePath => Path.Combine(StorePaths.Root, "coach-settings.json");
    public static CoachSettings Read()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<CoachSettings>(File.ReadAllText(FilePath), StorePaths.Json);
            return settings?.Profiles != null ? settings : new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public CoachProvider? CurrentProvider => CoachProvider.All.FirstOrDefault(p => p.Id == Active);
    private static byte[] Entropy(CoachProvider provider, Uri address) =>
        Encoding.UTF8.GetBytes("ReadAloudStudio\n" + provider.Id + "\n" + address.AbsoluteUri);

    public static string Unlock(CoachProvider provider, CoachProfile profile)
    {
        if (string.IsNullOrEmpty(profile.ProtectedKey)) return "";
        try
        {
            byte[] key = ProtectedData.Unprotect(Convert.FromBase64String(profile.ProtectedKey),
                Entropy(provider, provider.Address(profile.Address)), DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(key); }
            finally { CryptographicOperations.ZeroMemory(key); }
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        { throw new InvalidOperationException(Tr("CoachUnlockFailed")); }
    }

    public static CoachConnection Connection(CoachProvider provider, string? endpoint, string? model, string? key, bool needModel = true)
    {
        if (provider == CoachProvider.BuiltIn)
            return BuiltInCoach.Available ? new(provider, null, BuiltInCoach.Model, "") : throw new InvalidOperationException(Tr("CoachMissingBuiltIn"));
        var address = provider.Address(endpoint);
        model = model?.Trim() ?? "";
        key = key?.Trim() ?? "";
        bool publicCatalogue = provider.Id == "openrouter" && !needModel;
        if (key.Any(char.IsControl) || (provider.RequiresKey && !publicCatalogue && key.Length == 0))
            throw new InvalidOperationException(Tr("CoachNeedKey"));
        if (needModel && model.Length == 0) throw new InvalidOperationException(Tr("CoachNeedModel"));
        return new(provider, address, model, key);
    }

    public CoachConnection? Current()
    {
        var provider = CurrentProvider;
        if (provider == CoachProvider.BuiltIn) return Connection(provider, "", "", "");
        if (provider == null || Profiles.GetValueOrDefault(provider.Id) is not { } profile) return null;
        return Connection(provider, profile.Address, profile.Model, Unlock(provider, profile));
    }

    public void Save(CoachConnection connection)
    {
        var key = Encoding.UTF8.GetBytes(connection.Key);
        try
        {
            var profiles = new Dictionary<string, CoachProfile>(Read().Profiles);
            if (connection.Provider != CoachProvider.BuiltIn)
            {
                string secret = key.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(key,
                    Entropy(connection.Provider, connection.ApiAddress), DataProtectionScope.CurrentUser));
                profiles[connection.Provider.Id] = new(connection.ApiAddress.AbsoluteUri, connection.Model, secret);
            }
            Write(connection.Provider.Id, profiles);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public void Forget(string provider)
    {
        var latest = Read();
        latest.Profiles.Remove(provider);
        Write(latest.Active == provider ? null : latest.Active, latest.Profiles);
    }

    public void Disable() => Write(null, Read().Profiles);

    private void Write(string? active, Dictionary<string, CoachProfile> profiles)
    {
        Directory.CreateDirectory(StorePaths.Root);
        var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new { active, profiles }, StorePaths.Json));
            File.Move(temporary, FilePath, true);
            Active = active;
            Profiles = profiles;
        }
        finally { File.Delete(temporary); }
    }
}
