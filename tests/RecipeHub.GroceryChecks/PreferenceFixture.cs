using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RecipeHub.ApplicationService.Interfaces;
using RecipeHub.Domain.Entities;
using RecipeHub.Infrastructure;
using System.Net;
using System.Text.RegularExpressions;

// A disposable loopback-only host. Never deliver mail or use a live catalogue.
sealed class FixtureMail : IEmailSender
{
    public string Confirmation { get; private set; }
    public int Proposals { get; private set; }

    public Task SendAsync(string recipient, string subject, string htmlBody)
    {
        if (!recipient.EndsWith("@example.invalid")) throw new Exception("Unexpected recipient");
        if (subject == "Din madplan er klar" && htmlBody.Contains("/assistant?draft=")) Proposals++;
        if (recipient == "fresh@example.invalid" && htmlBody.Contains("/confirm-email?"))
            Confirmation = WebUtility.HtmlDecode(Regex.Match(htmlBody, @"confirm-email(\?[^""]+)").Groups[1].Value);
        return Task.CompletedTask;
    }
}

static class PreferenceFixture
{
    public static async Task Run(WebApplication app, RecipeHubContext db, UserManager<User> users, string stage)
    {
        var init = stage == "setup";
        if (init)
        {
            await db.GetService<IMigrator>().MigrateAsync("20261228000300_AddWeeklyMealsAndProviderUsage");
            var user = new User { UserName = "legacy", Email = "legacy@example.invalid", EmailConfirmed = true };
            if (!(await users.CreateAsync(user, "Testpass1")).Succeeded) throw new Exception("Fixture user");
            await db.Database.MigrateAsync();
        }
        RecipeHub.Program.CheckDatabase(app);
        var clock = (FixtureClock)app.Services.GetRequiredService<TimeProvider>();
        clock.Offset = DateTimeOffset.Parse(stage switch {
            "sunday" => "2027-01-03T08:01:00Z",
            "desktop" or "flex" => "2026-12-29T09:00:00Z",
            "summer" => "2027-03-27T10:00:00Z",
            _ => "2027-01-01T10:00:00Z"
        }) - DateTimeOffset.UtcNow;
        const string url = "http://127.0.0.1:55847";
        app.Urls.Add(url);
        await app.StartAsync();
        var mail = (FixtureMail)app.Services.GetRequiredService<IEmailSender>();
        if (init)
        {
            using var api = new HttpClient { BaseAddress = new Uri(url) };
            (await api.PostAsJsonAsync("/account/create", new {
                username = "fresh", email = "fresh@example.invalid", password = "Testpass1",
                firstName = "Test", lastName = "Cook"
            })).EnsureSuccessStatusCode();
            if (string.IsNullOrEmpty(mail.Confirmation)) throw new Exception("Missing fixture email");
            (await api.GetAsync("/auth/confirmemail" + mail.Confirmation)).EnsureSuccessStatusCode();
            Console.WriteLine("PASS pre-assistant identities and registration with captured confirmation");
        }
        var start = new System.Diagnostics.ProcessStartInfo("node") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "../../../preferences.cjs"));
        start.ArgumentList.Add(stage);
        foreach (var name in new[] { "MYSQL_PASSWORD", "MYSQL_ROOT_PASSWORD", "FIXTURE_SIGNER" })
            start.Environment.Remove(name);
        using var browser = System.Diagnostics.Process.Start(start);
        var stdout = browser.StandardOutput.ReadToEndAsync();
        var stderr = browser.StandardError.ReadToEndAsync();
        await browser.WaitForExitAsync();
        Console.WriteLine(await stdout);
        if (browser.ExitCode != 0) Console.Error.WriteLine(await stderr);
        await app.StopAsync();
        if (browser.ExitCode != 0) throw new Exception("Chrome checks failed in " + stage);
        var prices = (FixturePrices)app.Services.GetRequiredService<RecipeHub.Api.Services.IGroceryOfferService>();
        // Desktop prepares one private draft per client. Only Sunday sends mail.
        var expectedPrices = stage is "sunday" or "desktop" or "flex" ? 2 : 0;
        var expectedMail = stage == "sunday" ? 2 : 0;
        if (prices.Calls != expectedPrices || mail.Proposals != expectedMail)
            throw new Exception("Unexpected fixture price calls or notifications");
        Console.WriteLine($"PASS {stage} with {prices.Calls} fixture price calls and {mail.Proposals} captured proposals");
    }
}
