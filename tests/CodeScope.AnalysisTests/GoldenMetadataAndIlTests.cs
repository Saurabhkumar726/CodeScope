using CodeScope.AnalysisEngine;
using CodeScope.AnalysisEngine.Decompiler;
using CodeScope.AnalysisEngine.Metadata;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using Xunit;

namespace CodeScope.AnalysisTests;

public class GoldenMetadataAndIlTests
{
    [Fact]
    public async Task ManagedMetadataAnalyzer_MatchesGoldenSnapshotForDomainAssembly()
    {
        var dllPath = typeof(Workspace).Assembly.Location;
        var ctx = new AnalysisContext
        {
            AnalysisRunId = Guid.NewGuid(),
            ArtifactPath = dllPath,
            OriginalFileName = "CodeScope.Domain.dll",
            ArtifactHash = "golden-hash",
            Classification = ArtifactClassification.ManagedPe,
            WorkingDirectory = Path.GetTempPath()
        };

        var analyzer = new ManagedMetadataAnalyzer();
        var result = await analyzer.AnalyzeAsync(ctx, CancellationToken.None);

        Assert.True(result.Succeeded);
        var asm = Assert.Single(result.Assemblies);
        Assert.Equal("CodeScope.Domain", asm.Name);
        Assert.True(asm.IsManaged);
        Assert.Contains(asm.Types, t => t.FullName == "CodeScope.Domain.Entities.Workspace" && t.Kind == "class" && t.Visibility == "public");
        Assert.Contains(asm.Types, t => t.FullName == "CodeScope.Domain.Entities.AnalysisRun" && t.Kind == "class");
        Assert.Contains(asm.Types, t => t.FullName == "CodeScope.Domain.Enums.AnalysisRunState" && t.Kind == "enum");
    }

    [Fact]
    public async Task DecompilerService_DisassemblesRealIlForDomainMethod()
    {
        var dllPath = typeof(Workspace).Assembly.Location;
        var ctx = new AnalysisContext
        {
            AnalysisRunId = Guid.NewGuid(),
            ArtifactPath = dllPath,
            OriginalFileName = "CodeScope.Domain.dll",
            ArtifactHash = "il-hash",
            Classification = ArtifactClassification.ManagedPe,
            WorkingDirectory = Path.GetTempPath()
        };

        var analyzer = new ManagedMetadataAnalyzer();
        var result = await analyzer.AnalyzeAsync(ctx, CancellationToken.None);
        var workspaceType = result.Assemblies[0].Types.First(t => t.FullName == "CodeScope.Domain.Entities.Workspace");
        var ctor = workspaceType.Members.First(m => m.Name == ".ctor");

        var decompiler = new DecompilerService();
        var il = decompiler.DisassembleMethodIlByToken(dllPath, ctor.Id, workspaceType.FullName, ctor.Name, ctor.MetadataToken);

        Assert.True(il.IsReconstructed);
        Assert.Equal("il", il.Language);
        Assert.Contains(".method", il.Code);
    }
}
