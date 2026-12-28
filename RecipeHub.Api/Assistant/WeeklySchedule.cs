using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RecipeHub.ApplicationService.Auth;
using RecipeHub.ApplicationService.Interfaces;
using RecipeHub.Domain.Entities;
using RecipeHub.Infrastructure;

namespace RecipeHub.Api.Assistant;

// Only server code can set this sibling of the saved preferences. It never enters
// the public Targets DTO, provider payload or the planning input fingerprint.
internal sealed record WeeklyRun(string Session = null, DateTime Start = default, Guid Id = default,
    DateTime RetryUtc = default, int Attempts = 0, bool Complete = false, string Outcome = null);

public sealed class WeeklySchedule(RecipeHubContext db, AssistantAccess auth, AssistantOptions options,
    AssistantPlanning planning, IEmailSender mail, ILogger<WeeklySchedule> logger)
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
    internal static DateTime Midnight(DateTime monday) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(monday.Date, DateTimeKind.Unspecified), Zone);
    public static DateTime? Monday(DateTime utc)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, Zone);
        return local.DayOfWeek == DayOfWeek.Sunday && local.Hour >= 9 ? local.Date.AddDays(1) : null;
    }

    // Use the same Copenhagen window, durable claim and UTC sweep boundaries as Run and Tick.
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    internal static DateTime Next(DateTime utc, WeeklyRun run)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, Zone);
        var sunday = local.Date.AddDays((7 - (int)local.DayOfWeek) % 7);
        if (Monday(utc) is { } start)
        {
            var claimed = run?.Start == start;
            if (!claimed || !run.Complete && run.Attempts < 3)
            {
                var due = claimed && run.RetryUtc > utc ? run.RetryUtc : utc;
                var ticks = (due.Ticks + Interval.Ticks - 1) / Interval.Ticks * Interval.Ticks;
                var sweep = new DateTime(ticks, DateTimeKind.Utc);
                if (sweep < Midnight(start)) return sweep;
            }
            sunday = sunday.AddDays(7);
        }
        return TimeZoneInfo.ConvertTimeToUtc(sunday.AddHours(9), Zone);
    }

    internal static string ProposalState(DateTime now, WeeklyRun run, bool hasDraft, bool scheduled)
    {
        if (run.Outcome != null) return run.Outcome;
        if (run.Complete && !hasDraft) return "expired";
        if (!scheduled) return "paused";
        if (hasDraft) return "ready";
        if (now >= Midnight(run.Start) || run.Attempts >= 3 && now >= run.RetryUtc) return "failed";
        return "preparing";
    }

    internal static Targets TargetsFor(AssistantAccount account) => account?.Preferences == null ? null :
        JsonSerializer.Deserialize<Targets>(account.Preferences);
    internal static WeeklyRun Read(AssistantAccount account)
    {
        if (account?.Preferences == null) return null;
        using var data = JsonDocument.Parse(account.Preferences);
        return data.RootElement.TryGetProperty("WeeklyRun", out var state) ? state.Deserialize<WeeklyRun>() : null;
    }
    internal static void Store(AssistantAccount account, Targets targets, WeeklyRun run)
    {
        var value = JsonSerializer.SerializeToNode(targets);
        value["WeeklyRun"] = JsonSerializer.SerializeToNode(run);
        account.Preferences = value.ToJsonString();
    }
    internal static async Task<bool> Allowed(RecipeHubContext db, AssistantAccess auth, string owner, Guid id)
    {
        var account = await db.AssistantAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == owner);
        var run = Read(account);
        return run?.Id == id && TargetsFor(account).Weekly && await auth.Eligible(owner) is { } user &&
            run.Session == JwtFactory.SessionVersion(user);
    }

    public async Task Run(string owner, CancellationToken stop)
    {
        if (!options.WeeklyEnabled || Monday(auth.Now) is not { } start) return;
        WeeklyRun run;
        Targets targets;
        // A short, durable claim serializes restarts and overlapping IIS workers.
        // Never hold the owner lock during a catalogue request, planning or SMTP.
        await using (var tx = await auth.Lock(owner))
        {
            var account = await db.AssistantAccounts.FindAsync(owner);
            targets = TargetsFor(account);
            if (targets?.Weekly != true || Read(account) is not { } prior ||
                await auth.Eligible(owner) is not { } user || prior.Session != JwtFactory.SessionVersion(user)) return;
            if (prior.Start == start && (prior.Complete || prior.RetryUtc > auth.Now || prior.Attempts >= 3)) return;
            if (!await auth.HasLocation(owner)) return;
            run = new(prior.Session, start, Guid.NewGuid(), auth.Now.AddMinutes(30),
                prior.Start == start ? prior.Attempts + 1 : 1);
            Store(account, targets, run);
            await db.SaveChangesAsync(stop);
            await tx.CommitAsync(stop);
        }
        db.ChangeTracker.Clear();
        await planning.Prepare(owner, Guid.Empty, null, run.Id, start, targets.Language, null, stop);
        auth.Audit("weekly", owner, "ready", run.Id);

        if (!targets.Notify || !options.EmailEnabled || !await Allowed(db, auth, owner, run.Id) ||
            !await db.AssistantDrafts.AsNoTracking().AnyAsync(d => d.OwnerId == owner && d.OperationId == run.Id, stop))
            return;
        var recipient = await auth.Eligible(owner);
        if (recipient == null || JwtFactory.SessionVersion(recipient) != run.Session) return;
        var da = targets.Language == "da";
        var title = da ? "Din madplan er klar" : "Your meal plan is ready";
        var label = da ? "Gennemgå i RecipeHub inden midnat" : "Review in RecipeHub before Copenhagen midnight";
        // An authenticated link, never a capability to read or approve.
        var link = System.Net.WebUtility.HtmlEncode(options.Web + "/assistant?draft=" + run.Id);
        try { await mail.SendAsync(recipient.Email, title, $"<a href=\"{link}\">{label}</a>"); }
        catch (Exception) { logger.LogWarning("Weekly email failed. The private in-app review is still available."); }
    }
}

public sealed class WeeklyService(IServiceScopeFactory factory, TimeProvider clock, IConfiguration config,
    ILogger<WeeklyService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = WeeklySchedule.Interval;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Tick(stoppingToken); }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Weekly scheduler could not check for due accounts.");
            }
            // Check immediately on cold start, then align to wall time including 09:00.
            var elapsed = clock.GetUtcNow().Ticks % interval.Ticks;
            await Task.Delay(interval - TimeSpan.FromTicks(elapsed), clock, stoppingToken);
        }
    }

    public async Task Tick(CancellationToken stop)
    {
        if (!config.GetValue<bool>("GrocerySync:Enabled") || WeeklySchedule.Monday(clock.GetUtcNow().UtcDateTime) == null)
            return;
        using var scope = factory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RecipeHubContext>();
        var owners = await db.AssistantAccounts.AsNoTracking()
            .Where(x => x.Preferences != null && x.Preferences.Contains("\"Weekly\":true"))
            .Select(x => x.OwnerId).ToArrayAsync(stop);
        foreach (var owner in owners)
        {
            stop.ThrowIfCancellationRequested();
            using var one = factory.CreateScope();
            try { await one.ServiceProvider.GetRequiredService<WeeklySchedule>().Run(owner, stop); }
            catch (Exception) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("Weekly proposal failed. Retry is bounded by the stored schedule.");
            }
        }
    }
}
