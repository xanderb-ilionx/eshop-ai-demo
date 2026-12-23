using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using eShop.EventBus.Events;

namespace eShop.Ordering.GoldenMaster;

// Drives one scenario against the API and records every step: the request, the response, the events delivered to
// Ordering and the events Ordering published. The record is the snapshot.
public sealed class Scenario(OrderingApp app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _client = app.CreateClient();
    private readonly JsonArray _steps = [];
    private int _requestCount;

    public Task<JsonNode?> GetAsync(string step, string path) => SendAsync(step, HttpMethod.Get, path, null);

    public Task<JsonNode?> GetAsUserAsync(string step, string path, string userId) => SendAsync(step, HttpMethod.Get, path, null, userId);

    public Task<JsonNode?> PostAsync(string step, string path, object body) => SendAsync(step, HttpMethod.Post, path, body);

    public Task<JsonNode?> PutAsync(string step, string path, object body) => SendAsync(step, HttpMethod.Put, path, body);

    public Task<JsonNode?> PutAsUserAsync(string step, string path, object body, string userId) => SendAsync(step, HttpMethod.Put, path, body, userId);

    public async Task DeliverAsync<TEvent>(string step, TEvent @event) where TEvent : IntegrationEvent
    {
        await app.DeliverAsync(@event);
        Record(step, new JsonObject { ["delivered"] = Describe(@event) });
    }

    public void Verify([System.Runtime.CompilerServices.CallerMemberName] string test = "", [System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Snapshot.Match(_steps.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), test, file);

    private async Task<JsonNode?> SendAsync(string step, HttpMethod method, string path, object? body, string? userId = null)
    {
        using var request = new HttpRequestMessage(method, path + (path.Contains('?') ? '&' : '?') + "api-version=1.0");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        if (userId is not null)
        {
            request.Headers.Add(OrderingApp.UserHeader, userId);
        }

        if (method != HttpMethod.Get)
        {
            // A fixed request id per step: the API deduplicates commands on it.
            request.Headers.Add("x-requestid", $"00000000-0000-0000-0000-{++_requestCount:D12}");
        }

        using var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var parsed = Parse(text);
        var details = new JsonObject { ["request"] = $"{method} {path}" };
        if (userId is not null)
        {
            details["signedInAs"] = userId;
        }

        details["requestBody"] = body is null ? null : JsonSerializer.SerializeToNode(body, body.GetType(), Json);
        details["status"] = (int)response.StatusCode;
        details["response"] = parsed?.DeepClone();
        Record(step, details);
        return parsed;
    }

    private void Record(string step, JsonObject details)
    {
        var entry = new JsonObject { ["step"] = step };
        foreach (var (key, value) in details.ToList())
        {
            details.Remove(key);
            entry[key] = value;
        }

        entry["published"] = new JsonArray(app.Events.TakePublished().Select(e => (JsonNode)Describe(e)).ToArray());
        _steps.Add(entry);
    }

    private static JsonObject Describe(IntegrationEvent @event) => new()
    {
        ["type"] = @event.GetType().Name,
        ["event"] = JsonSerializer.SerializeToNode(@event, @event.GetType(), Json),
    };

    private static JsonNode? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }
}
