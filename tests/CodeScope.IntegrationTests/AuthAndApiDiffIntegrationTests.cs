using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using CodeScope.Infrastructure.Auth;
using CodeScope.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CodeScope.IntegrationTests;

public class AuthAndApiDiffIntegrationTests
{
    [Fact]
    public void PasswordHasher_And_SessionTokenService_RoundTrip()
    {
        var hash = PasswordHasher.Hash("StrongPass123!");
        Assert.True(PasswordHasher.Verify("StrongPass123!", hash));
        Assert.False(PasswordHasher.Verify("WrongPass!", hash));

        var tokens = new SessionTokenService("unit-test-secret-key-1234567890");
        var id = Guid.NewGuid();
        var token = tokens.CreateToken(id, "alice", "Owner");
        var parsed = tokens.ValidateToken(token);

        Assert.NotNull(parsed);
        Assert.Equal(id, parsed!.Value.UserId);
        Assert.Equal("alice", parsed.Value.Username);
        Assert.Equal("Owner", parsed.Value.Role);
        Assert.Null(tokens.ValidateToken(token + "tamper"));
    }

    [Fact]
    public async Task CompareApiSurfaceAsync_FlagsRemovedPublicTypesAndMembers()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"codescope_diff_{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<CodeScopeDbContext>()
                .UseSqlite($"Data Source={dbPath};Pooling=False")
                .Options;

            await using var db = new CodeScopeDbContext(options);
            await db.Database.EnsureCreatedAsync();
            var repo = new CodeScopeRepository(db);

            var ws = await repo.CreateWorkspaceAsync(new("WS", "desc"));
            var proj = await repo.CreateProjectAsync(new(ws.Id, "Lib", "desc"));
            var art = await repo.AddArtifactAsync(new()
            {
                ProjectId = proj.Id, FileName = "Lib.dll", Sha256Hash = "h1", SizeBytes = 100,
                Classification = ArtifactClassification.ManagedPe, StorageKey = "lib.dll"
            });

            var run1 = await repo.CreateAnalysisRunAsync(proj.Id, art.Id, "full");
            var run2 = await repo.CreateAnalysisRunAsync(proj.Id, art.Id, "full");

            var asm1 = new AnalyzedAssembly { AnalysisRunId = run1.Id, Name = "Lib" };
            var t1 = new AnalyzedType { AssemblyId = asm1.Id, Name = "Client", FullName = "Lib.Client", Visibility = "public" };
            t1.Members.Add(new AnalyzedMember { TypeId = t1.Id, Name = "Send", Kind = "method", Visibility = "public" });
            t1.Members.Add(new AnalyzedMember { TypeId = t1.Id, Name = "LegacyMethod", Kind = "method", Visibility = "public" });
            asm1.Types.Add(t1);
            db.Assemblies.Add(asm1);

            var asm2 = new AnalyzedAssembly { AnalysisRunId = run2.Id, Name = "Lib" };
            var t2 = new AnalyzedType { AssemblyId = asm2.Id, Name = "Client", FullName = "Lib.Client", Visibility = "public" };
            t2.Members.Add(new AnalyzedMember { TypeId = t2.Id, Name = "Send", Kind = "method", Visibility = "public" });
            asm2.Types.Add(t2);
            db.Assemblies.Add(asm2);
            await db.SaveChangesAsync();

            var diff = await repo.CompareApiSurfaceAsync(run1.Id, run2.Id);
            Assert.NotNull(diff);
            Assert.True(diff!.HasBreakingChanges);
            Assert.Contains(diff.RemovedPublicMembers, m => m.Contains("LegacyMethod"));

            var mod = await repo.GetModernizationAssessmentAsync(run1.Id);
            Assert.NotNull(mod);
            Assert.Equal("Ready", mod!.ReadinessLevel);

            var sweep = await repo.RunRetentionSweepAsync();
            Assert.Equal(0, sweep.PurgedRuns);

            Assert.True(await repo.DeleteAnalysisRunAsync(run2.Id));
            var deletedKey = await repo.DeleteArtifactAsync(art.Id);
            Assert.Equal("lib.dll", deletedKey);
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }
}
