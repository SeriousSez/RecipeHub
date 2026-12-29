using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RecipeHub.Api.Security;
using RecipeHub.Api.Services;
using RecipeHub.ApplicationService.Auth;
using RecipeHub.Domain.Entities;
using RecipeHub.Infrastructure;

namespace RecipeHub.Api.Assistant;

public sealed record AssistantOptions(string Issuer, string Web, string ClientId, string Callback,
    string Node, string Worker, int AccessSeconds = 600, int RenewalDays = 30,
    bool WeeklyEnabled = false, bool EmailEnabled = false)
{
    // Pinned fields from the two OpenAI client documents. Both support "none"
    // with PKCE. The URL is an exact identifier, never an outbound request.
    public const string DesktopId = "https://chatgpt.com/oauth/codex/client.json";
    public const string DesktopCallback = "http://127.0.0.1/callback";
    public const string ChatGptId = "https://chatgpt.com/oauth/client.json";
    public const string ChatGptCallback = "https://chatgpt.com/connector_platform_oauth_redirect";
    public bool Desktop => ClientId == DesktopId;
    public bool AcceptsClient(string id) => id == ClientId || (Desktop && id == ChatGptId);
    public string RegisteredCallback(string id) => Desktop && id == ChatGptId ? ChatGptCallback : Callback;
    public bool AcceptsCallback(string id, string value)
    {
        if (!AcceptsClient(id)) return false;
        if (id != DesktopId) return value == RegisteredCallback(id);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var u) || u.Port is < 1024 or > 65535) return false;
        return value == $"http://127.0.0.1:{u.Port}/callback" || value == $"http://localhost:{u.Port}/callback";
    }
    public string Resource => Issuer + "/mcp";
    public string Metadata => Issuer + "/.well-known/oauth-protected-resource/mcp";
    public static AssistantOptions Load(IConfiguration config)
    {
        var settings = config.GetSection("Assistant");
        string Required(string key) => !string.IsNullOrWhiteSpace(settings[key]) ? settings[key]
            : throw new InvalidOperationException("Missing Assistant:" + key);
        string Https(string key, bool origin)
        {
            var value = Required(key);
            if (!Uri.TryCreate(value, UriKind.Absolute, out var u) || u.Scheme != "https"
                || u.UserInfo != "" || u.Fragment != "" || u.Query != "" ||
                (origin && value != u.GetLeftPart(UriPartial.Authority)))
                throw new InvalidOperationException("Invalid Assistant:" + key);
            return value;
        }
        if (!config.GetValue<bool>("GrocerySync:Enabled"))
            throw new InvalidOperationException("Assistant requires grocery sync");
        var client = Required("ClientId");
        var renewal = settings.GetValue("RenewalDays", client == DesktopId ? 30 : 14);
        if (renewal is < 1 or > 30) throw new InvalidOperationException("Invalid Assistant:RenewalDays");
        var embedded = settings.GetValue<bool>("Embedded");
        return new(Https("Issuer", true), Https("Web", true), client,
            client == DesktopId ? DesktopCallback : Https("Callback", false),
            embedded ? null : Required("Node"),
            embedded ? System.IO.Path.Combine(AppContext.BaseDirectory, "planner.js") : Required("Worker"),
            RenewalDays:renewal,
            WeeklyEnabled:settings.GetValue<bool>("WeeklyEnabled"),
            EmailEnabled:config.GetValue<bool>("Email:Enabled") &&
                !string.IsNullOrWhiteSpace(config["Email:Host"]) && !string.IsNullOrWhiteSpace(config["Email:FromAddress"]));
    }
}

public sealed record Grant(Guid Id, string[] Scopes, string Session, string Challenge, int Generation,
    DateTime ExpiresUtc, string Callback = null);
public sealed record Decision(string Request, bool? Allow);
public sealed record ReviewDecision(string Version, bool? Approve, bool Replace = false);

public sealed class AssistantAccess(AssistantOptions options, RecipeHubContext db, TimeProvider clock,
    IDataProtectionProvider protection, IMemoryCache cache, ILogger<AssistantAccess> log)
{
    private static readonly string[] Scopes = ["recipes.read", "pantry.read", "groceries.read", "groceries.write",
        "foodplan.read", "foodplan.write", "offers.read", "preferences.read", "offline_access"];
    private static string[] Supported(AssistantOptions o) => o.Desktop
        ? Scopes.Where(s => !s.EndsWith(".write", StringComparison.Ordinal)).ToArray() : Scopes;
    private sealed record Pending(string ClientId, string State, string Challenge, string[] Scopes, string Callback)
    {
        public int Used;
    }
    private sealed record Ticket(string Owner, Guid GrantId, int Generation, DateTime Until);

    public DateTime Now => clock.GetUtcNow().UtcDateTime;
    public void Audit(string action, string owner, string outcome, Guid? operation = null) =>
        log.LogInformation("Assistant {Action} {Subject} {Outcome} {Operation}", action,
            owner == null ? "-" : ShoppingStore.Hash(owner)[..16], outcome, operation);

    public static void Map(IEndpointRouteBuilder endpoints, AssistantOptions o)
    {
        var group = endpoints.MapGroup("").RequireRateLimiting("Assistant")
            .WithMetadata(o, new RequestSizeLimitAttribute(16384))
            .AddEndpointFilter(async (ctx, next) =>
            {
                var http = ctx.HttpContext;
                http.Response.Headers.CacheControl = "no-store";
                http.Response.Headers["Referrer-Policy"] = "no-referrer";
                if (!http.Request.IsHttps && http.Connection.RemoteIpAddress is not null &&
                    !System.Net.IPAddress.IsLoopback(http.Connection.RemoteIpAddress)) return Results.StatusCode(403);
                try { return await next(ctx); }
                catch (ShoppingError e) { return Results.Json(new { code = e.Message }, statusCode: e.Status); }
                catch (DbUpdateConcurrencyException) { return Results.StatusCode(412); }
            });
        var external = group.MapGroup("").AllowAnonymous();
        external.MapGet("/.well-known/oauth-protected-resource/mcp", () => Results.Json(new {
            resource = o.Resource, authorization_servers = new[] { o.Issuer }, scopes_supported = Supported(o),
            bearer_methods_supported = new[] { "header" }
        }));
        external.MapGet("/.well-known/oauth-authorization-server", () => Results.Json(new {
            issuer = o.Issuer, authorization_endpoint = o.Issuer + "/oauth/authorize",
            client_id_metadata_document_supported = o.Desktop,
            token_endpoint = o.Issuer + "/oauth/token", revocation_endpoint = o.Issuer + "/oauth/revoke",
            authorization_response_iss_parameter_supported = true, scopes_supported = Supported(o),
            response_types_supported = new[] { "code" }, grant_types_supported = new[] { "authorization_code", "refresh_token" },
            token_endpoint_auth_methods_supported = new[] { "none" }, code_challenge_methods_supported = new[] { "S256" }
        }));
        external.MapGet("/oauth/authorize", (HttpRequest r, AssistantAccess a) => a.Authorize(r));
        external.MapPost("/oauth/token", (HttpRequest r, AssistantAccess a) => a.Exchange(r, false));
        external.MapPost("/oauth/revoke", (HttpRequest r, AssistantAccess a) => a.Exchange(r, true));
        external.MapPost("/mcp", (HttpContext http, McpServer server) => server.Handle(http));
        external.MapGet("/mcp", () => Results.StatusCode(405));

        // SECURITY1's default bearer policy applies only to first-party routes.
        var owner = group.MapGroup("/assistant").RequireAuthorization(policy =>
            policy.AddAuthenticationSchemes("Bearer").RequireAuthenticatedUser());
        owner.MapGet("", (HttpContext http, AssistantAccess a) => a.Status(http));
        owner.MapPost("/consent", (Decision body, HttpContext http, AssistantAccess a) => a.Consent(http, body));
        owner.MapDelete("/grant", (HttpContext http, AssistantAccess a) => a.Disconnect(http));
        owner.MapPut("/preferences", async (Targets body, HttpContext http, AssistantAccess a) =>
        {
            try { return await a.SavePreferences(http, body); }
            catch (ShoppingError e)
            {
                a.Audit("preferences", http.User.AccountId(), e.Message);
                throw;
            }
        });
        owner.MapPost("/prepare", (PeriodRequest body, HttpContext http, AssistantPlanning p) =>
            p.PrepareForOwner(http.User.AccountId(), body, http.RequestAborted));
        owner.MapGet("/draft/{id:guid}", (Guid id, HttpContext http, AssistantPlanning p) =>
            p.OwnerReview(http.User.AccountId(), id, null));
        owner.MapPost("/draft/{id:guid}", (Guid id, ReviewDecision body, HttpContext http, AssistantPlanning p) =>
            p.OwnerReview(http.User.AccountId(), id, body));
        owner.MapPost("/draft/{id:guid}/save", (Guid id, ReviewDecision body, HttpContext http, AssistantPlanning p) =>
            p.OwnerReview(http.User.AccountId(), id, body, save:true));
    }

    // Apply the bound before JSON binding, including requests using chunked transfer.
    public static async Task BoundBody(HttpContext context, RequestDelegate next)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<AssistantOptions>() != null)
        {
            if (!context.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("GrocerySync:Enabled"))
            {
                context.Response.StatusCode = 404;
                return;
            }
            if (context.Request.ContentLength > 16384)
            {
                if (HttpProtocol.IsHttp11(context.Request.Protocol)) context.Response.Headers.Connection = "close";
                context.Response.StatusCode = 413;
                return;
            }
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                size.MaxRequestBodySize = 16384;
        }
        await next(context);
    }

    // Only fixed reason codes reach logs and responses. Never log the query,
    // form, callback, state, PKCE material or a credential.
    private IResult Reject(string stage, string reason, string error = "invalid_request")
    {
        log.LogWarning("Assistant OAuth {Stage} rejected: {Reason}", stage, reason);
        return Results.BadRequest(new { error, error_description = reason });
    }

    private IResult Authorize(HttpRequest request)
    {
        var q = request.Query;
        string client = q["client_id"], challenge = q["code_challenge"], state = q["state"];
        var scopes = q["scope"].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        if (q.Any(x => x.Value.Count != 1)) return Reject("authorize", "duplicate_parameter");
        if (!options.AcceptsClient(client)) return Reject("authorize", "unknown_client");
        if (q["response_type"] != "code") return Reject("authorize", "response_type_required_code");
        if (!options.AcceptsCallback(client, q["redirect_uri"])) return Reject("authorize", "redirect_uri_mismatch");
        if (!q.ContainsKey("resource")) return Reject("authorize", "missing_resource", "invalid_target");
        if (q["resource"] != options.Resource) return Reject("authorize", "resource_mismatch", "invalid_target");
        if (q["code_challenge_method"] != "S256") return Reject("authorize", "pkce_s256_required");
        if (!Regex.IsMatch(challenge ?? "", @"\A[A-Za-z0-9_-]{43}\z")) return Reject("authorize", "invalid_code_challenge");
        if (state?.Length is not (>= 1 and <= 512) || state.Any(char.IsControl)) return Reject("authorize", "invalid_state");
        if (scopes.Length == 0 || scopes.Except(Supported(options)).Any())
            return Reject("authorize", "unsupported_scope", "invalid_scope");
        var id = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        cache.Set("oauth:" + id, new Pending(client, state, challenge, scopes, q["redirect_uri"]), TimeSpan.FromMinutes(5));
        return Results.Redirect(options.Web + "/assistant?request=" + id);
    }

    private Pending Request(string id) => id?.Length == 43 ? cache.Get<Pending>("oauth:" + id) : null;

    internal async Task<bool> HasLocation(string owner)
    {
        var saved = await db.ShoppingPreferences.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == owner);
        return saved != null && JsonSerializer.Deserialize<Controllers.ShoppingController.Preferences>(saved.Document)
            is { Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180, RadiusKm: >= 1 and <= 50 };
    }

    private string ScheduleIssue(User user, bool hasLocation) =>
        !options.WeeklyEnabled ? "weekly_unavailable" :
        user == null ? "account_ineligible" :
        !hasLocation ? "save_location_first" : null;

    private async Task<IResult> Status(HttpContext http)
    {
        var owner = http.User.AccountId();
        var account = await db.AssistantAccounts.FindAsync(owner);
        var user = await Eligible(owner);
        var session = user == null ? null : JwtFactory.SessionVersion(user);
        var hasLocation = await HasLocation(owner);
        var preferences = WeeklySchedule.TargetsFor(account);
        var run = WeeklySchedule.Read(account);
        var weekly = preferences?.Weekly == true;
        var issue = ScheduleIssue(user, hasLocation);
        if (weekly && issue == null && run?.Session != session) issue = "renew_schedule";
        var now = Now;
        var active = Grants(account)
            .Where(pair => session != null && pair.Value.Session == session && pair.Value.Generation > 0).ToArray();
        var connections = active.Select(pair => new {
                client = pair.Key, callback = new Uri(pair.Value.Callback ?? options.RegisteredCallback(pair.Key)).Authority,
                pair.Value.Scopes, pair.Value.ExpiresUtc
            }).ToArray();
        var grantIds = active.Select(pair => pair.Value.Id).Append(Guid.Empty).ToArray();
        var drafts = await db.AssistantDrafts.AsNoTracking().Where(d => d.OwnerId == owner &&
            grantIds.Contains(d.GrantId) && d.ExpiresUtc > now)
            .OrderByDescending(d => d.ExpiresUtc)
            .Select(d => new { d.OperationId, d.GrantId, d.Approved, d.ExpiresUtc }).ToListAsync();
        var sunday = drafts.FirstOrDefault(d => d.GrantId == Guid.Empty && d.OperationId == run?.Id);
        var connected = drafts.FirstOrDefault(d => d.GrantId != Guid.Empty);
        var started = run != null && run.Start != default;
        var proposalState = started ? WeeklySchedule.ProposalState(now, run, sunday != null, weekly && issue == null) : null;
        var pending = Request(http.Request.Query["request"]);
        var first = connections.FirstOrDefault();
        return Results.Json(new { connections, client = pending?.ClientId ?? first?.client ?? options.ClientId,
            callback = pending != null ? new Uri(pending.Callback).Authority : first?.callback ?? new Uri(options.Callback).Authority,
            options.RenewalDays, options.WeeklyEnabled, options.EmailEnabled, hasLocation, scheduleIssue = issue,
            nextProposalUtc = weekly && issue == null ? WeeklySchedule.Next(now, run) : (DateTime?)null,
            proposalState, proposalStart = started ? run.Start : (DateTime?)null,
            weeklyDraft = weekly && issue == null ? sunday?.OperationId : null,
            connectedDraft = connected?.OperationId, connectedApproved = connected?.Approved,
            connectedExpiresUtc = connected == null ? (DateTime?)null : DateTime.SpecifyKind(connected.ExpiresUtc, DateTimeKind.Utc),
            username = http.User.Identity.Name, scopes = first?.Scopes, first?.ExpiresUtc,
            requested = pending?.Scopes, preferences });
    }

    public async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> Lock(string owner)
    {
        if (!db.Database.IsRelational()) throw new ShoppingError(503, "storage_unavailable");
        var tx = await db.Database.BeginTransactionAsync();
        if (await db.LockOwnerAsync(owner)) return tx;
        await tx.DisposeAsync();
        throw new ShoppingError(401, "login_required");
    }

    private async Task<AssistantAccount> Account(string owner)
    {
        var account = await db.AssistantAccounts.FindAsync(owner);
        if (account != null) return account;
        account = new() { OwnerId = owner };
        db.Add(account);
        return account;
    }

    private async Task<IResult> SavePreferences(HttpContext http, Targets value)
    {
        value.Validate();
        var owner = http.User.AccountId();
        await using var tx = await Lock(owner);
        var user = value.Weekly ? await Eligible(owner) : null;
        if (value.Weekly)
        {
            var issue = ScheduleIssue(user, await HasLocation(owner));
            if (issue != null) throw new ShoppingError(409, issue);
            if (value.Notify && !options.EmailEnabled) throw new ShoppingError(409, "email_unavailable");
        }
        var account = await Account(owner);
        var schedule = WeeklySchedule.Read(account) ?? new WeeklyRun();
        var session = user == null ? null : JwtFactory.SessionVersion(user);
        if (!value.Weekly || schedule.Session != session ||
            JsonSerializer.Serialize(value) != JsonSerializer.Serialize(WeeklySchedule.TargetsFor(account)))
        {
            var removed = await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM AssistantDrafts WHERE OwnerId = {owner} AND GrantId = {Guid.Empty}");
            if (removed > 0 && schedule.Complete && Now < WeeklySchedule.Midnight(schedule.Start))
                schedule = schedule with { Outcome = "withdrawn" };
        }
        WeeklySchedule.Store(account, value, schedule with { Session = session });
        await db.SaveChangesAsync();
        var result = await Status(http);
        await tx.CommitAsync();
        Audit("preferences", owner, "saved");
        return result;
    }

    internal async Task<User> Eligible(string owner)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == owner);
        return user is { EmailConfirmed: true } && !string.IsNullOrEmpty(user.SecurityStamp) &&
            !(user.LockoutEnabled && user.LockoutEnd > clock.GetUtcNow()) ? user : null;
    }

    private async Task<IResult> Consent(HttpContext http, Decision body)
    {
        var pending = Request(body.Request);
        if (body.Allow == null || pending == null || Interlocked.Exchange(ref pending.Used, 1) != 0)
            return Reject("consent", "invalid_decision_or_request");
        cache.Remove("oauth:" + body.Request);
        var owner = http.User.AccountId();
        var values = new Dictionary<string, string> { ["state"] = pending.State, ["iss"] = options.Issuer };
        if (body.Allow == true)
        {
            await using var tx = await Lock(owner);
            var user = await Eligible(owner);
            if (user == null) return Results.Unauthorized();
            var account = await Account(owner);
            var grants = Grants(account);
            if (grants.TryGetValue(pending.ClientId, out var previous)) await ClearDrafts(owner, previous.Id);
            var grant = new Grant(Guid.NewGuid(), pending.Scopes, JwtFactory.SessionVersion(user),
                pending.Challenge, 0, Now.AddMinutes(2), pending.Callback);
            grants[pending.ClientId] = grant;
            Store(account, grants);
            values["code"] = Issue("code", pending.ClientId, owner, grant, grant.ExpiresUtc);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        else values["error"] = "access_denied";
        Audit("consent", owner, body.Allow.Value ? "allowed" : "denied");
        return Results.Json(new { redirect = QueryHelpers.AddQueryString(pending.Callback, values) });
    }

    // Distinct data-protection purposes prevent substitution between credentials,
    // deployments, clients, callbacks and audiences. None is a RecipeHub login JWT.
    private IDataProtector Protector(string kind, string client) => protection.CreateProtector("RecipeHub.Assistant.v1",
        options.Resource, client, options.RegisteredCallback(client), kind);

    // The marker only selects a protector when MCP receives a bearer token.
    // Keep the original Codex wire format and protection purposes byte-for-byte.
    private const string ChatGptPrefix = "gpt.";
    private string Issue(string kind, string client, string owner, Grant grant, DateTime until)
    {
        var ticket = new Ticket(owner, grant.Id, grant.Generation, until);
        var token = Protector(kind, client).Protect(JsonSerializer.Serialize(ticket));
        return options.Desktop && client == AssistantOptions.ChatGptId ? ChatGptPrefix + token : token;
    }

    private Ticket Read(string kind, string client, string token)
    {
        if (token?.Length is not (> 0 and < 4096)) return null;
        if (options.Desktop && client == AssistantOptions.ChatGptId)
        {
            if (!token.StartsWith(ChatGptPrefix, StringComparison.Ordinal)) return null;
            token = token[ChatGptPrefix.Length..];
        }
        try { return JsonSerializer.Deserialize<Ticket>(Protector(kind, client).Unprotect(token)); }
        catch (CryptographicException) { return null; }
    }

    // Keep the original grant at the root for existing Codex sessions. The
    // second slot is independent and only enabled for the pinned OpenAI pair.
    internal Dictionary<string, Grant> Grants(AssistantAccount account)
    {
        var grants = new Dictionary<string, Grant>();
        if (account?.Grant == null) return grants;
        using var document = JsonDocument.Parse(account.Grant);
        var root = document.RootElement;
        if (root.TryGetProperty(nameof(Grant.Id), out _)) Add(options.ClientId, root);
        if (options.Desktop && root.TryGetProperty("ChatGPT", out var chat)) Add(AssistantOptions.ChatGptId, chat);
        return grants;

        void Add(string client, JsonElement value)
        {
            var grant = value.Deserialize<Grant>();
            if (grant.ExpiresUtc > Now) grants.Add(client, grant);
        }
    }

    private void Store(AssistantAccount account, Dictionary<string, Grant> grants)
    {
        var root = JsonSerializer.SerializeToNode(grants.GetValueOrDefault(options.ClientId));
        if (options.Desktop && grants.TryGetValue(AssistantOptions.ChatGptId, out var chat))
        {
            root ??= new System.Text.Json.Nodes.JsonObject();
            root["ChatGPT"] = JsonSerializer.SerializeToNode(chat);
        }
        account.Grant = root?.ToJsonString();
    }

    private Task ClearDrafts(string owner, Guid id) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM AssistantDrafts WHERE OwnerId = {owner} AND GrantId = {id} AND GrantId <> {Guid.Empty}");

    private async Task<IResult> Disconnect(HttpContext http)
    {
        var query = http.Request.Query;
        string client = query["client_id"];
        if (query.Count != 0 && (query.Count != 1 || query["client_id"].Count != 1 || !options.AcceptsClient(client)))
            return Reject("disconnect", "unknown_client");
        await Revoke(http.User.AccountId(), client);
        return await Status(http);
    }

    private async Task Revoke(string owner, string client, Guid? id = null)
    {
        await using var tx = await Lock(owner);
        var account = await db.AssistantAccounts.FindAsync(owner);
        var grants = Grants(account);
        if (account != null && client == null)
        {
            // Existing owner endpoint without a selector revokes all connections.
            account.Grant = null;
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM AssistantDrafts WHERE OwnerId = {owner} AND GrantId <> {Guid.Empty}");
        }
        else if (client != null && grants.TryGetValue(client, out var grant) && (id == null || grant.Id == id))
        {
            grants.Remove(client);
            Store(account, grants);
            await ClearDrafts(owner, grant.Id);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Audit("grant", owner, "revoked");
    }

    private async Task<IResult> Exchange(HttpRequest request, bool revoke)
    {
        var stage = revoke ? "revoke" : "token";
        if (request.ContentType?.Split(';')[0] != "application/x-www-form-urlencoded" || request.Query.Count != 0)
            return Reject(stage, "form_required");
        var form = await request.ReadFormAsync();
        string client = form["client_id"];
        if (form.Any(x => x.Value.Count != 1)) return Reject(stage, "duplicate_parameter");
        if (!options.AcceptsClient(client)) return Reject(stage, "unknown_client", "invalid_client");
        if (request.Headers.ContainsKey("Authorization") || form.ContainsKey("client_secret") ||
            form.ContainsKey("client_assertion") || form.ContainsKey("client_assertion_type"))
            return Reject(stage, "unsupported_client_authentication", "invalid_client");
        if (revoke)
        {
            var credential = Read("refresh", client, form["token"]) ?? Read("access", client, form["token"]);
            if (credential != null) await Revoke(credential.Owner, client, credential.GrantId);
            return Results.Ok();
        }
        bool refresh = form["grant_type"] == "refresh_token";
        if (!refresh && form["grant_type"] != "authorization_code")
            return Reject(stage, "unsupported_grant_type", "unsupported_grant_type");
        // Existing clients can renew with the resource already bound to the
        // refresh token. ChatGPT must send the indicator on every token request.
        if (!form.ContainsKey("resource"))
        {
            if (!refresh || client == AssistantOptions.ChatGptId) return Reject(stage, "missing_resource", "invalid_target");
        }
        else if (form["resource"] != options.Resource) return Reject(stage, "resource_mismatch", "invalid_target");
        var ticket = refresh ? Read("refresh", client, form["refresh_token"]) : Read("code", client, form["code"]);
        if (ticket == null || ticket.Until <= Now) return Reject(stage, "invalid_or_expired_grant", "invalid_grant");
        await using var tx = await Lock(ticket.Owner);
        var account = await db.AssistantAccounts.FindAsync(ticket.Owner);
        var grants = Grants(account);
        var grant = grants.GetValueOrDefault(client);
        var user = await Eligible(ticket.Owner);
        if (user == null || grant?.Id != ticket.GrantId || grant.Session != JwtFactory.SessionVersion(user))
            return Reject(stage, "inactive_grant", "invalid_grant");
        if (!refresh)
        {
            string verifier = form["code_verifier"];
            if (grant.Generation != 0) return Reject(stage, "code_already_used", "invalid_grant");
            if (form["redirect_uri"] != (grant.Callback ?? options.RegisteredCallback(client)))
                return Reject(stage, "redirect_uri_mismatch", "invalid_grant");
            if (!Regex.IsMatch(verifier ?? "", @"\A[A-Za-z0-9._~-]{43,128}\z") ||
                WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) != grant.Challenge)
                return Reject(stage, "pkce_verification_failed", "invalid_grant");
        }
        else if (ticket.Generation != grant.Generation)
        {
            grants.Remove(client);
            Store(account, grants);
            await ClearDrafts(ticket.Owner, grant.Id);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            Audit("refresh", ticket.Owner, "replay_revoked");
            return Reject(stage, "refresh_replay", "invalid_grant");
        }
        if (form.ContainsKey("scope") && !grant.Scopes.ToHashSet().SetEquals(
                form["scope"].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            return Reject(stage, "scope_mismatch", "invalid_scope");
        var renewable = grant.Scopes.Contains("offline_access");
        var expiry = refresh ? grant.ExpiresUtc : renewable ? Now.AddDays(options.RenewalDays) : Now.AddSeconds(options.AccessSeconds);
        var seconds = Math.Min(options.AccessSeconds, (int)Math.Ceiling((expiry - Now).TotalSeconds));
        grant = grant with { Generation = grant.Generation + 1, Challenge = null, ExpiresUtc = expiry };
        grants[client] = grant;
        Store(account, grants);
        var result = new Dictionary<string, object> { ["token_type"] = "Bearer", ["expires_in"] = seconds,
            ["scope"] = string.Join(' ', grant.Scopes), ["access_token"] = Issue("access", client, ticket.Owner, grant, Now.AddSeconds(seconds)) };
        if (renewable) result["refresh_token"] = Issue("refresh", client, ticket.Owner, grant, expiry);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Audit("token", ticket.Owner, refresh ? "rotated" : "issued");
        return Results.Json(result);
    }

    public async Task<(string Owner, Grant Grant)> Authenticate(string token)
    {
        var client = options.Desktop && token?.StartsWith(ChatGptPrefix, StringComparison.Ordinal) == true
            ? AssistantOptions.ChatGptId : options.ClientId;
        var ticket = Read("access", client, token);
        if (ticket == null || ticket.Until <= Now) return default;
        var account = await db.AssistantAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.OwnerId == ticket.Owner);
        var grant = Grants(account).GetValueOrDefault(client);
        if (grant?.Id != ticket.GrantId || grant.Generation != ticket.Generation) return default;
        var user = await Eligible(ticket.Owner);
        return user != null && grant.Session == JwtFactory.SessionVersion(user) ? (ticket.Owner, grant) : default;
    }
}
