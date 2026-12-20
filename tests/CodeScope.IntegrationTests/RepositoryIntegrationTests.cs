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
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }
}
