using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

// Share individual public catalogue reads, never account data or a completed basket.
public sealed class DealRequests(IHttpClientFactory clients, IConfiguration config, ILogger<DealRequests> log) : IDisposable
{
    public record Result(JsonElement Data, string Status, bool Cached = false);
    private sealed class Flight
    {
        public readonly CancellationTokenSource Stop = new();
        public Task<Result> Work;
        public int Waiters;
    }
    private sealed class Budget(int concurrency, int perMinute)
    {
        public readonly SemaphoreSlim Slots = new(concurrency);
        public readonly int Limit = perMinute;
        public readonly Queue<DateTime> Recent = new();
        public DateTime Resume;
    }

    private readonly Dictionary<string, Budget> budgets = new()
    {
        ["ShelfAtlas"] = new(5, 58), ["Madpris"] = new(2, 60), ["Photon"] = new(1, 15)
    };
    private readonly Dictionary<string, Flight> pending = new();
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });

    public async Task<Result> Get(string provider, string path, TimeSpan ttl, CancellationToken token, bool refresh = false)
    {
        token.ThrowIfCancellationRequested();
        if (provider == "ShelfAtlas" && string.IsNullOrWhiteSpace(config["ShelfAtlas:ApiKey"]))
            return new(default, "unconfigured");
        var key = provider + "|" + path;
        Flight flight;
        lock (pending)
        {
            if (!refresh && cache.TryGetValue(key, out JsonElement cached)) return new(cached, "ok", true);
            if (!pending.TryGetValue(key, out flight))
            {
                flight = new Flight();
                pending.Add(key, flight);
                flight.Work = Fetch(provider, path, key, ttl, flight.Stop.Token);
            }
            flight.Waiters++;
        }
        try { return await flight.Work.WaitAsync(token); }
        finally
        {
            lock (pending)
            {
                if (--flight.Waiters == 0)
                {
                    pending.Remove(key);
                    if (!flight.Work.IsCompleted) flight.Stop.Cancel();
                    flight.Stop.Dispose();
                }
            }
        }
    }

    private async Task<Result> Fetch(string provider, string path, string key, TimeSpan ttl, CancellationToken token)
    {
        var budget = budgets[provider];
        await budget.Slots.WaitAsync(token);
        var watch = Stopwatch.StartNew();
        var status = "unavailable";
        try
        {
            using var client = clients.CreateClient(provider);
            client.MaxResponseContentBufferSize = 3_000_000;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                lock (budget)
                {
                    var now = DateTime.UtcNow;
                    while (budget.Recent.TryPeek(out var time) && time < now.AddMinutes(-1)) budget.Recent.Dequeue();
                    if (budget.Resume > now || budget.Recent.Count >= budget.Limit)
                        return new(default, status = "limited");
                    budget.Recent.Enqueue(now);
                }
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                if (provider == "ShelfAtlas")
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config["ShelfAtlas:ApiKey"]);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(provider == "Madpris" ? 11 : 8));
                try
                {
                    using var response = await client.SendAsync(request, deadline.Token);
                    var code = (int)response.StatusCode;
                    if (code == 429)
                    {
                        lock (budget) budget.Resume = response.Headers.RetryAfter?.Date?.UtcDateTime ??
                            DateTime.UtcNow.Add(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
                        return new(default, status = "limited");
                    }
                    if (code is 401 or 403) return new(default, status = "unauthorized");
                    if (response.IsSuccessStatusCode)
                    {
                        var bytes = await response.Content.ReadAsByteArrayAsync(deadline.Token);
                        using var doc = JsonDocument.Parse(bytes);
                        var root = doc.RootElement.Clone();
                        if (root.ValueKind != JsonValueKind.Object ||
                            (provider == "ShelfAtlas" && (root.Field("ok").ValueKind != JsonValueKind.True ||
                                (path.StartsWith("stores?", StringComparison.Ordinal)
                                    ? root.Field("data") : root.Field("data").Field("groups")).ValueKind != JsonValueKind.Array)) ||
                            (provider == "Photon" && root.Field("features").ValueKind != JsonValueKind.Array) ||
                            (provider == "Madpris" && root.Field("products").ValueKind != JsonValueKind.Array))
                            return new(default, status = "invalid");
                        if (ttl > TimeSpan.Zero)
                            cache.Set(key, root, new MemoryCacheEntryOptions().SetSize(bytes.Length * 2L + key.Length * 2L).SetAbsoluteExpiration(ttl));
                        return new(root, status = "ok");
                    }
                    if (code < 500 && code != 408) break;
                }
                catch (HttpRequestException) { status = "unavailable"; }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    status = "timeout";
                    if (provider == "Madpris") break;
                }
                catch (JsonException) { return new(default, status = "invalid"); }
                if (attempt == 0) await Task.Delay(Random.Shared.Next(200, 500), token);
            }
            return new(default, status);
        }
        finally
        {
            budget.Slots.Release();
            log.LogInformation("Catalogue {Provider} {Status} in {Milliseconds} ms", provider,
                token.IsCancellationRequested ? "cancelled" : status, watch.ElapsedMilliseconds);
        }
    }

    public void Dispose()
    {
        cache.Dispose();
        foreach (var b in budgets.Values) b.Slots.Dispose();
    }
}

internal static class DealJson
{
    public static JsonElement Field(this JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value : default;
    public static string Text(this JsonElement item, string key) => item.Field(key).ValueKind == JsonValueKind.String ? item.Field(key).GetString() : null;
    public static decimal? Number(this JsonElement item, string key) =>
        item.Field(key).ValueKind == JsonValueKind.Number && item.Field(key).TryGetDecimal(out var number) ? number : null;
    public static IEnumerable<JsonElement> Rows(this JsonElement item, string key) =>
        item.Field(key).ValueKind == JsonValueKind.Array ? item.Field(key).EnumerateArray() : Enumerable.Empty<JsonElement>();
}
