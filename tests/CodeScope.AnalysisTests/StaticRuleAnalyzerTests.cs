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
}
