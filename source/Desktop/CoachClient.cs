using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

internal static class CoachClient
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 4 * 1024 * 1024 };

    private static async Task<JsonElement> Send(CoachConnection connection, string route, object? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, new Uri(connection.ApiAddress, route));
        if (connection.Provider.Id == "claude")
        {
            request.Headers.Add("anthropic-version", "2023-06-01");
            request.Headers.Add("x-api-key", connection.Key);
        }
        else if (connection.Key.Length != 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.Key);
        if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        try
        {
            using var response = await Http.SendAsync(request, cancel);
            if (!response.IsSuccessStatusCode)
            {
                string hint = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "CoachAuthFailed",
                    HttpStatusCode.TooManyRequests or HttpStatusCode.PaymentRequired => "CoachLimit",
                    HttpStatusCode.NotFound when body == null => "CoachNoList",
                    HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "CoachModelFailed",
                    _ => "CoachServiceFailed"
                };
                throw new InvalidOperationException(Tr(hint, (int)response.StatusCode));
            }
            using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel));
            if (data.RootElement.ValueKind != JsonValueKind.Object) throw BadReply();
            return data.RootElement.Clone();
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        { throw new InvalidOperationException(Tr("CoachTimeout")); }
        catch (HttpRequestException) { throw new InvalidOperationException(Tr("CoachUnreachable", connection.ApiAddress.Authority)); }
        catch (JsonException) { throw BadReply(); }
    }

    internal static InvalidOperationException BadReply() => new(Tr("CoachBadReply"));

    internal static string? String(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString() : null;

    public static async Task<string[]> Models(CoachConnection connection, CancellationToken cancel)
    {
        var response = await Send(connection, "models", null, cancel);
        if (!response.TryGetProperty("data", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException(Tr("CoachModelListUnreadable"));
        return rows.EnumerateArray().Select(item => String(item, "id")).OfType<string>()
            .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    public static async Task<string> Chat(CoachConnection connection, string instruction, string input, CancellationToken cancel, bool test = false)
    {
        if (connection.Provider == CoachProvider.BuiltIn) return await BuiltInCoach.Ask(instruction, input, test, cancel);
        var user = new { role = "user", content = input };
        int budget = test ? 512 : 4096;
        bool claude = connection.Provider.Id == "claude";
        var payload = new Dictionary<string, object> { ["model"] = connection.Model };
        if (claude)
        {
            payload["system"] = instruction;
            payload["messages"] = new[] { user };
            payload["max_tokens"] = budget;
        }
        else
        {
            payload["messages"] = new[] { new { role = "system", content = instruction }, user };
            if (connection.Provider.Id == "openai") payload["max_completion_tokens"] = budget;
            else if (connection.Provider.Id != "custom") payload["max_tokens"] = budget;
        }
        var result = await Send(connection, claude ? "messages" : "chat/completions", payload, cancel);
        string? reply = null;
        if (claude && result.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
            reply = string.Concat(blocks.EnumerateArray().Where(b => String(b, "type") == "text").Select(b => String(b, "text")));
        else if (!claude && result.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array &&
                 choices.GetArrayLength() > 0 && choices[0].ValueKind == JsonValueKind.Object && choices[0].TryGetProperty("message", out var message))
            reply = String(message, "content");
        if (string.IsNullOrWhiteSpace(reply)) throw BadReply();
        return reply.Trim();
    }
}
