using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RecipeHub.Infrastructure;
using System;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RecipeHub.Api.Services;

// Installed immediately before transport. All instances sharing a database and pool
// share the same limits. No debit for cache hits, one debit for each attempted send.
public sealed class ProviderBudget(IServiceScopeFactory scopes, IConfiguration config, ILogger<ProviderBudget> log)
{
    public async Task<bool> Reserve(string provider, CancellationToken token)
    {
        try
        {
            var pool = config[$"ProviderBudgets:{provider}:Pool"] ?? provider;
            if (!Regex.IsMatch(pool, @"^[A-Za-z0-9_-]{1,64}$")) return false;
            var limits = config.GetSection("ProviderBudgets:" + pool);
            var daily = limits.GetValue<int>("Daily");
            var monthly = limits.GetValue<int>("Monthly");
            var minute = limits.GetValue<int>("PerMinute");
            if (daily <= 0 || monthly <= 0 || minute <= 0) return false;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<RecipeHubContext>();
            // One row per pool/month. Server UTC and a single conditional UPDATE
            // keep all limits atomic across instances without holding a connection
            // while calling a supermarket. If the month changes mid-call, deny.
            await db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO ProviderUsage (Pool, Period) VALUES ({pool}, EXTRACT(YEAR_MONTH FROM UTC_DATE()))
                ON DUPLICATE KEY UPDATE Used = Used", token);
            return await db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE ProviderUsage SET
                    Used = Used + 1,
                    DayUsed = IF(DayStart = UTC_DATE(), DayUsed + 1, 1),
                    MinuteUsed = IF(MinuteStart = UNIX_TIMESTAMP() DIV 60, MinuteUsed + 1, 1),
                    DayStart = UTC_DATE(), MinuteStart = UNIX_TIMESTAMP() DIV 60
                WHERE Pool = {pool} AND Period = EXTRACT(YEAR_MONTH FROM UTC_DATE())
                  AND Used < {monthly}
                  AND (DayStart IS NULL OR DayStart < UTC_DATE() OR DayUsed < {daily})
                  AND (MinuteStart IS NULL OR MinuteStart < UNIX_TIMESTAMP() DIV 60 OR MinuteUsed < {minute})", token) == 1;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("Cannot reserve {Provider} ({Type})", provider, e.GetType().Name);
            return false;
        }
    }
}

public sealed class BudgetHandler(string provider, ProviderBudget budget) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (!await budget.Reserve(provider, token))
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { RequestMessage = request };
        return await base.SendAsync(request, token);
    }
}
