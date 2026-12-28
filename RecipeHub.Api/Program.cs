using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RecipeHub.ApplicationService.Auth;
using RecipeHub.Infrastructure;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RecipeHub
{
    public class Program
    {
        public static void Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--validate-jwt")
            {
                var configuration = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory)
                    .AddJsonFile("appsettings.Production.json").Build();
                _ = new JwtKeyRing(configuration);
                if (configuration.GetValue<bool>("Assistant:Enabled"))
                {
                    var assistant = Api.Assistant.AssistantOptions.Load(configuration);
                    if (!assistant.Desktop || assistant.Node != null || !File.Exists(assistant.Worker))
                        throw new InvalidOperationException("Expected desktop registration and embedded planner.");
                }
                return;
            }

            RegisterGlobalExceptionHandlers();

            try
            {
                var host = CreateHostBuilder(args).Build();

                CheckDatabase(host);

                host.Run();
            }
            catch (Exception ex)
            {
                TryWriteFatalStartupLog("Fatal exception during application startup.", ex);
                throw;
            }
        }

        private static void RegisterGlobalExceptionHandlers()
        {
            AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            {
                var exception = eventArgs.ExceptionObject as Exception;
                TryWriteFatalStartupLog("Unhandled exception.", exception);
            };

            TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
            {
                TryWriteFatalStartupLog("Unobserved task exception.", eventArgs.Exception);
            };
        }

        private static void TryWriteFatalStartupLog(string message, Exception exception)
        {
            try
            {
                var baseDirectory = AppContext.BaseDirectory;
                var logsDirectory = Path.Combine(baseDirectory, "logs");
                Directory.CreateDirectory(logsDirectory);

                var timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH-mm-ssZ");
                var logPath = Path.Combine(logsDirectory, $"startup-fatal-{timestamp}.log");

                var content = $"[{DateTime.UtcNow:O}] {message}{Environment.NewLine}{exception}";
                File.WriteAllText(logPath, content);

                var latestLogPath = Path.Combine(logsDirectory, "startup-fatal-latest.log");
                File.WriteAllText(latestLogPath, content);
            }
            catch
            {
            }
        }

        public static void CheckDatabase(IHost host)
        {
            using var scope = host.Services.CreateScope();
            var services = scope.ServiceProvider;
            var context = services.GetRequiredService<RecipeHubContext>();
            var development = services.GetRequiredService<IHostEnvironment>().IsDevelopment();
            if (!context.Database.IsRelational())
            {
                if (!development) throw new InvalidOperationException("A relational database is required outside development.");
                return;
            }

            if (development)
            {
                if (context.Database.GetPendingMigrations().Any(m =>
                    string.CompareOrdinal(m, Infrastructure.Migrations.AddShoppingSync.MigrationId) >= 0))
                    throw new InvalidOperationException("Apply the reviewed database migrations explicitly.");
                context.Database.Migrate();
            }
            else if (context.Database.GetPendingMigrations().Any())
                throw new InvalidOperationException("Pending migrations require a separately approved database release.");
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureAppConfiguration((hostingContext, config) =>
                {
                    if (hostingContext.HostingEnvironment.IsDevelopment())
                    {
                        config.AddJsonFile("appsettings.Development.local.json", optional: true, reloadOnChange: true);
                    }
                })
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseStartup<Startup>();
                });
    }
}
