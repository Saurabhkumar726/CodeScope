using CodeScope.AnalysisEngine;
using CodeScope.AnalysisEngine.Metadata;
using CodeScope.AnalysisEngine.Rules;
using CodeScope.AnalysisEngine.Source;
using CodeScope.Contracts.V1;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using CodeScope.Infrastructure;
using CodeScope.Infrastructure.Persistence;
using CodeScope.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddCodeScopeInfrastructure(builder.Configuration);
builder.Services.AddSingleton<ManagedMetadataAnalyzer>();
builder.Services.AddSingleton<RoslynSourceAnalyzer>();
builder.Services.AddSingleton<StaticRuleAnalyzer>();
builder.Services.AddHostedService<AnalysisWorkerService>();

var host = builder.Build();

using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CodeScopeDbContext>();
    await db.Database.EnsureCreatedAsync();
}

await host.RunAsync();

public sealed class AnalysisWorkerService(
    IServiceProvider serviceProvider,
    IOptions<SafeIntakeOptions> intakeOptions,
    ManagedMetadataAnalyzer metadataAnalyzer,
    RoslynSourceAnalyzer sourceAnalyzer,
    StaticRuleAnalyzer ruleAnalyzer,
    ILogger<AnalysisWorkerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("CodeScope Analysis Worker started. Static-analysis-only mode active.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CodeScopeDbContext>();
                var storage = (LocalArtifactStorage)scope.ServiceProvider.GetRequiredService<CodeScope.Application.Abstractions.IArtifactStorage>();

                var run = await db.AnalysisRuns
                    .Include(r => r.Artifact)
                    .Include(r => r.Stages)
                    .Where(r => r.State == AnalysisRunState.Queued && !r.CancellationRequested)
                    .OrderBy(r => r.CreatedAt)
                    .FirstOrDefaultAsync(stoppingToken);

                if (run is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                    continue;
                }

                await ProcessRunAsync(db, storage, run, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error in analysis worker loop.");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task ProcessRunAsync(
        CodeScopeDbContext db,
        LocalArtifactStorage storage,
        AnalysisRun run,
        CancellationToken ct)
    {
        var jobDir = Path.Combine(Path.GetTempPath(), "codescope-jobs", run.Id.ToString("N"));
        Directory.CreateDirectory(jobDir);
        var hasWarnings = false;

        try
        {
            run.State = AnalysisRunState.Validating;
            run.StartedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            if (run.Artifact is null)
                throw new InvalidOperationException("Analysis run has no associated artifact.");

            var artifactPath = storage.ResolveSafePath(run.Artifact.StorageKey);
            if (!File.Exists(artifactPath))
                throw new FileNotFoundException("Stored artifact is missing from private storage.");

            await UpdateStage(db, run, "intake", AnalysisStageState.Completed, 100, "codescope.intake", "1.0.0",
                $"Verified SHA-256 {run.Artifact.Sha256Hash[..Math.Min(16, run.Artifact.Sha256Hash.Length)]}... ({run.Artifact.Classification}).", ct);

            // Stage: Safe Extraction
            var extractDir = Path.Combine(jobDir, "extracted");
            if (run.Artifact.Classification == ArtifactClassification.SourceArchive)
            {
                await UpdateStage(db, run, "extract", AnalysisStageState.Running, 20, "codescope.extractor", "1.0.0", "Extracting archive safely.", ct);
                var report = SafeArchiveExtractor.ExtractSafely(artifactPath, extractDir, intakeOptions.Value);
                if (!report.Succeeded)
                {
                    await UpdateStage(db, run, "extract", AnalysisStageState.Failed, 100, "codescope.extractor", "1.0.0", report.Error ?? "Extraction failed.", ct);
                    run.State = AnalysisRunState.Failed;
                    run.ErrorMessage = report.Error;
                    run.CompletedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(ct);
                    return;
                }
                await UpdateStage(db, run, "extract", AnalysisStageState.Completed, 100, "codescope.extractor", "1.0.0",
                    $"Safely extracted {report.ExtractedFiles} file(s) ({report.TotalBytes} bytes).", ct);
            }
            else
            {
                await UpdateStage(db, run, "extract", AnalysisStageState.Skipped, 100, "codescope.extractor", "1.0.0", "Direct file input; extraction not required.", ct);
            }

            run.State = AnalysisRunState.Analyzing;
            await db.SaveChangesAsync(ct);

            var context = new AnalysisContext
            {
                AnalysisRunId = run.Id,
                ArtifactPath = artifactPath,
                OriginalFileName = run.Artifact.FileName,
                ArtifactHash = run.Artifact.Sha256Hash,
                Classification = run.Artifact.Classification,
                WorkingDirectory = extractDir,
                EngineProfile = run.EngineProfile
            };

            var profile = (context.EngineProfile ?? "full").ToLowerInvariant();

            // Stage: Metadata
            if (profile == "source")
                await UpdateStage(db, run, "metadata", AnalysisStageState.Skipped, 100, metadataAnalyzer.AnalyzerId, metadataAnalyzer.Version, $"Skipped by profile '{profile}'.", ct);
            else
                hasWarnings |= await RunAnalyzerStageAsync(db, run, "metadata", metadataAnalyzer, context, ct);

            // Stage: Source (Roslyn)
            if (profile == "metadata")
                await UpdateStage(db, run, "source", AnalysisStageState.Skipped, 100, sourceAnalyzer.AnalyzerId, sourceAnalyzer.Version, $"Skipped by profile '{profile}'.", ct);
            else
                hasWarnings |= await RunAnalyzerStageAsync(db, run, "source", sourceAnalyzer, context, ct);

            // Stage: Static Rules
            if (profile is "quick" or "metadata" or "source")
                await UpdateStage(db, run, "rules", AnalysisStageState.Skipped, 100, ruleAnalyzer.AnalyzerId, ruleAnalyzer.Version, $"Skipped by profile '{profile}'.", ct);
            else
                hasWarnings |= await RunAnalyzerStageAsync(db, run, "rules", ruleAnalyzer, context, ct);

            // Stage: Persist
            run.State = AnalysisRunState.Persisting;
            await UpdateStage(db, run, "persist", AnalysisStageState.Running, 50, "codescope.persist", "1.0.0", "Saving immutable snapshot.", ct);

            db.Assemblies.AddRange(context.Assemblies);
            db.Dependencies.AddRange(context.Dependencies);
            db.Findings.AddRange(context.Findings);
            db.Metrics.AddRange(context.Metrics);

            await UpdateStage(db, run, "persist", AnalysisStageState.Completed, 100, "codescope.persist", "1.0.0", "Snapshot persisted.", ct);

            run.State = hasWarnings ? AnalysisRunState.CompletedWithWarnings : AnalysisRunState.Completed;
            run.CompletedAt = DateTimeOffset.UtcNow;
            run.Summary = $"{context.Assemblies.Count} assembly/unit(s), {context.Dependencies.Count} dependency edge(s), {context.Findings.Count} finding(s).";
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Completed AnalysisRun {RunId} with state {State}.", run.Id, run.State);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AnalysisRun {RunId} failed.", run.Id);
            run.State = AnalysisRunState.Failed;
            run.ErrorMessage = ex.Message;
            run.CompletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(CancellationToken.None);
        }
        finally
        {
            try
            {
                if (Directory.Exists(jobDir))
                    Directory.Delete(jobDir, recursive: true);
            }
            catch
            {
                // Best-effort ephemeral cleanup
            }
        }
    }

    private static async Task<bool> RunAnalyzerStageAsync(
        CodeScopeDbContext db,
        AnalysisRun run,
        string stageKey,
        IArtifactAnalyzer analyzer,
        AnalysisContext context,
        CancellationToken ct)
    {
        await UpdateStage(db, run, stageKey, AnalysisStageState.Running, 20, analyzer.AnalyzerId, analyzer.Version, "Running...", ct);
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budgetCts.CancelAfter(TimeSpan.FromSeconds(60));
        AnalyzerResult result;
        try
        {
            result = await analyzer.AnalyzeAsync(context, budgetCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            result = AnalyzerResult.Fail($"Analyzer stage '{stageKey}' exceeded 60-second wall-clock budget and was terminated safely.");
        }

        context.Assemblies.AddRange(result.Assemblies);
        context.Dependencies.AddRange(result.Dependencies);
        context.Findings.AddRange(result.Findings);
        context.Metrics.AddRange(result.Metrics);

        var stageState = result.Skipped
            ? AnalysisStageState.Skipped
            : !result.Succeeded
                ? AnalysisStageState.Failed
                : result.HasWarnings
                    ? AnalysisStageState.CompletedWithWarnings
                    : AnalysisStageState.Completed;

        var diag = string.Join(" | ", new[] { result.Summary }.Concat(result.Diagnostics).Where(s => !string.IsNullOrWhiteSpace(s)));
        await UpdateStage(db, run, stageKey, stageState, 100, analyzer.AnalyzerId, analyzer.Version, diag, ct);
        return result.HasWarnings || !result.Succeeded;
    }

    private static async Task UpdateStage(
        CodeScopeDbContext db,
        AnalysisRun run,
        string stageKey,
        AnalysisStageState state,
        int progress,
        string analyzerId,
        string version,
        string diagnostics,
        CancellationToken ct)
    {
        var stage = run.Stages.FirstOrDefault(s => s.StageKey == stageKey);
        if (stage is null) return;
        stage.State = state;
        stage.ProgressPercent = progress;
        stage.AnalyzerId = analyzerId;
        stage.AnalyzerVersion = version;
        stage.Diagnostics = diagnostics.Length > 1000 ? diagnostics[..1000] : diagnostics;
        stage.StartedAt ??= DateTimeOffset.UtcNow;
        if (state is AnalysisStageState.Completed or AnalysisStageState.CompletedWithWarnings or AnalysisStageState.Skipped or AnalysisStageState.Failed)
            stage.CompletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
