using CodeScope.AnalysisEngine;
using CodeScope.AnalysisEngine.Rules;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using Xunit;

namespace CodeScope.AnalysisTests;

public class StaticRuleAnalyzerTests
{
    [Fact]
    public async Task StaticRuleAnalyzer_FlagsSecretMemberNameWithoutLoggingValue()
    {
        var ctx = new AnalysisContext
        {
            AnalysisRunId = Guid.NewGuid(),
            ArtifactPath = "fake.dll",
            OriginalFileName = "fake.dll",
            ArtifactHash = "hash",
            Classification = ArtifactClassification.ManagedPe,
            WorkingDirectory = Path.GetTempPath()
        };

        var asm = new AnalyzedAssembly { Name = "Demo", IsManaged = true };
        var type = new AnalyzedType { Name = "Config", FullName = "Demo.Config" };
        type.Members.Add(new AnalyzedMember { Name = "ApiKey", Kind = "property" });
        asm.Types.Add(type);
        ctx.Assemblies.Add(asm);

        var analyzer = new StaticRuleAnalyzer();
        var result = await analyzer.AnalyzeAsync(ctx, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Contains(result.Findings, f => f.RuleId == "CS0005" && f.IsInferred && f.Title.Contains("ApiKey"));
    }

    [Fact]
    public async Task StaticRuleAnalyzer_DetectsLayerViolationCryptoTlsAndExecRules()
    {
        var ctx = new AnalysisContext
        {
            AnalysisRunId = Guid.NewGuid(),
            ArtifactPath = "domain.dll",
            OriginalFileName = "Acme.Domain.dll",
            ArtifactHash = "hash2",
            Classification = ArtifactClassification.ManagedPe,
            WorkingDirectory = Path.GetTempPath()
        };

        var asm = new AnalyzedAssembly { Name = "Acme.Domain", IsManaged = true };
        var type = new AnalyzedType { Name = "Helper", FullName = "Acme.Domain.Helper" };
        type.Members.Add(new AnalyzedMember { Name = "ComputeMd5", Kind = "method" });
        type.Members.Add(new AnalyzedMember { Name = "DangerousAcceptAnyServerCertificate", Kind = "property" });
        type.Members.Add(new AnalyzedMember { Name = "RunExecuteSqlRaw", Kind = "method" });
        asm.Types.Add(type);
        ctx.Assemblies.Add(asm);
        ctx.Dependencies.Add(new DependencyRecord
        {
            SourceName = "Acme.Domain",
            TargetName = "Acme.Infrastructure",
            Kind = DependencyKind.ProjectReference,
            Evidence = "Acme.Domain.csproj"
        });

        var result = await new StaticRuleAnalyzer().AnalyzeAsync(ctx, CancellationToken.None);

        Assert.Contains(result.Findings, f => f.RuleId == "CS0006");
        Assert.Contains(result.Findings, f => f.RuleId == "CS0008");
        Assert.Contains(result.Findings, f => f.RuleId == "CS0009");
        Assert.Contains(result.Findings, f => f.RuleId == "CS0010");
    }
}
