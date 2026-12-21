using CodeScope.Domain.Enums;
using CodeScope.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CodeScope.IntegrationTests;

public class RepositoryIntegrationTests
{
    [Fact]
    public async Task Repository_PersistsWorkspaceProjectAndRunLifecycle()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"codescope_it_{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<CodeScopeDbContext>()
                .UseSqlite($"Data Source={dbPath};Pooling=False")
                .Options;

            await using var db = new CodeScopeDbContext(options);
            await db.Database.EnsureCreatedAsync();

            var repo = new CodeScopeRepository(db);
            var ws = await repo.CreateWorkspaceAsync(new("Test Workspace", "Integration test"));
            var project = await repo.CreateProjectAsync(new(ws.Id, "Sample API", "Desc", "dotnet"));
            var artifact = await repo.AddArtifactAsync(new()
            {
                ProjectId = project.Id,
                FileName = "Sample.dll",
                Sha256Hash = "abc123",
                SizeBytes = 1024,
                Classification = ArtifactClassification.ManagedPe,
                StorageKey = "test/sample.dll"
            });

            var run = await repo.CreateAnalysisRunAsync(project.Id, artifact.Id, "full");
            Assert.Equal("Queued", run.State);
            Assert.Equal(6, run.Stages.Count);

            var finding = new CodeScope.Domain.Entities.Finding
            {
                AnalysisRunId = run.Id,
                RuleId = "CS0005",
                Title = "Test secret candidate",
                Severity = FindingSeverity.Medium,
                Confidence = FindingConfidence.Low,
                Location = "Config.ApiKey",
                Evidence = "Heuristic match"
            };
            db.Findings.Add(finding);
            await db.SaveChangesAsync();

            var updated = await repo.UpdateFindingReviewStatusAsync(finding.Id, "Confirmed");
            Assert.True(updated);

            var refreshed = await repo.GetFindingsAsync(run.Id);
            Assert.Equal("Confirmed", refreshed[0].ReviewStatus);

            var audits = await repo.GetAuditEventsAsync();
            Assert.Contains(audits, a => a.Action == "finding.reviewed");
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }
}
