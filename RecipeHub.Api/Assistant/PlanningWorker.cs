using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RecipeHub.Api.Services;
using Jint;

namespace RecipeHub.Api.Assistant;

public sealed class PlanningWorker(AssistantOptions options)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim slots = new(options.Node == null ? 1 : 2);

    // Load only a deployment-owned bundle. No CLR interop, modules, network or filesystem.
    private T Embedded<T>(object input, CancellationToken stop)
    {
        try
        {
            using var engine = new Engine(o => o.Strict().LimitRecursion(128)
                .LimitMemory(384L * 1024 * 1024).TimeoutInterval(TimeSpan.FromSeconds(15)).CancellationToken(stop));
            engine.Execute(File.ReadAllText(options.Worker));
            engine.SetValue("payload", JsonSerializer.Serialize(input, Json));
            return JsonSerializer.Deserialize<T>(
                engine.Evaluate("JSON.stringify(RecipeHubPlanner.prepare(JSON.parse(payload)))").AsString(), Json);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            stop.ThrowIfCancellationRequested();
            throw new ShoppingError(503, "worker_failed");
        }
    }

    public async Task<T> Run<T>(object input, CancellationToken stop)
    {
        if (!await slots.WaitAsync(0, stop)) throw new ShoppingError(429, "planner_busy");
        try
        {
            if (!Path.IsPathFullyQualified(options.Worker) || !File.Exists(options.Worker))
                throw new ShoppingError(503, "worker_unavailable");
            if (options.Node == null) return Embedded<T>(input, stop);
            if (!Path.IsPathFullyQualified(options.Node) || !File.Exists(options.Node))
                throw new ShoppingError(503, "worker_unavailable");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var start = new ProcessStartInfo(options.Node) {
                WorkingDirectory = Path.GetDirectoryName(options.Worker), CreateNoWindow = true,
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8, ArgumentList = { "--max-old-space-size=128", options.Worker }
            };
            start.Environment.Clear();
            if (OperatingSystem.IsWindows()) start.Environment["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot");
            using var process = Process.Start(start);
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, input, Json, timeout.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                await errors;
                if (process.ExitCode != 0) throw new ShoppingError(503, "worker_failed");
                return JsonSerializer.Deserialize<T>(await output, Json);
            }
            finally { if (!process.HasExited) process.Kill(); }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new ShoppingError(503, "worker_timeout");
        }
        finally { slots.Release(); }
    }
}

public sealed record Targets(int Adults, int Budget, int KcalMin, int KcalMax, int ProteinMin,
    int ProteinMax, int Distinct, int Minutes, bool Freezer, bool Batch, int Sessions,
    int Visits, string[] Avoid, bool RepeatBreakfast = false, bool RepeatSnack = false,
    bool UsePantry = true, bool UseCampaigns = true, bool Economy = true,
    bool Weekly = false, string Language = "en", bool Notify = false)
{
    public void Validate()
    {
        if (Adults is < 1 or > 10 || Budget is < 1 or > 100000 || KcalMin < 1 || KcalMax > 20000 ||
            KcalMin > KcalMax || ProteinMin < 0 || ProteinMin > ProteinMax || ProteinMax > 2000 ||
            Distinct is < 1 or > 6 || Minutes is < 1 or > 1440 || Sessions is < 1 or > 7 ||
            Visits is < 1 or > 2 || Language is not ("en" or "da") || Notify && !Weekly ||
            Avoid is not { Length: <= 30 } ||
            Array.Exists(Avoid, word => string.IsNullOrWhiteSpace(word) || word.Length > 60 || Array.Exists(word.ToCharArray(), char.IsControl)))
            throw new ShoppingError(400, "invalid_preferences");
    }
}
