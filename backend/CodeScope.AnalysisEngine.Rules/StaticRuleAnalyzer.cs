using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;

namespace CodeScope.AnalysisEngine.Rules;

public sealed class StaticRuleAnalyzer : IArtifactAnalyzer
{
    public string AnalyzerId => "codescope.rules.baseline";
    public string Version => "1.0.0";

    public Task<AnalyzerResult> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();

        // Rule CS0001: Native binary limitation notice
        if (context.Assemblies.Any(a => !a.IsManaged))
        {
            findings.Add(new Finding
            {
                AnalysisRunId = context.AnalysisRunId,
                RuleId = "CS0001",
                RuleVersion = Version,
                Title = "Native PE binary detected (limited static insight)",
                Severity = FindingSeverity.Info,
                Confidence = FindingConfidence.High,
                Location = context.OriginalFileName,
                Evidence = "PE header present without CLI managed metadata directory.",
                Explanation = "CodeScope reconstructs C# and ECMA-335 metadata for managed .NET assemblies. Native or AOT binaries require specialized native reverse-engineering tools.",
                IsInferred = false
            });
        }

        // Rule CS0002: Large type indicator (maintainability heuristic)
        foreach (var asm in context.Assemblies)
        {
            foreach (var type in asm.Types)
            {
                if (type.Members.Count >= 30)
                {
                    findings.Add(new Finding
                    {
                        AnalysisRunId = context.AnalysisRunId,
                        RuleId = "CS0002",
                        RuleVersion = Version,
                        Title = $"Large type candidate: {type.Name} ({type.Members.Count} members)",
                        Severity = FindingSeverity.Low,
                        Confidence = FindingConfidence.Medium,
                        Location = type.SourceLocation ?? type.FullName,
                        Evidence = $"Observed {type.Members.Count} members (threshold: 30).",
                        Explanation = "Types with many members often carry multiple responsibilities and can increase modernization and review effort.",
                        IsInferred = true
                    });
                }
            }
        }

        // Rule CS0003: Legacy / risky assembly reference hint
        var legacyRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System.Web",
            "System.Runtime.Serialization.Formatters.Soap",
            "BinaryFormatter"
        };

        foreach (var dep in context.Dependencies.Where(d => d.Kind == DependencyKind.AssemblyReference && legacyRefs.Contains(d.TargetName)))
        {
            findings.Add(new Finding
            {
                AnalysisRunId = context.AnalysisRunId,
                RuleId = "CS0003",
                RuleVersion = Version,
                Title = $"Legacy framework dependency: {dep.TargetName}",
                Severity = FindingSeverity.Medium,
                Confidence = FindingConfidence.High,
                Location = $"{dep.SourceName} -> {dep.TargetName}",
                Evidence = dep.Evidence,
                Explanation = "This assembly references a legacy .NET Framework component that typically requires migration planning for modern .NET targets.",
                IsInferred = false
            });
        }

        return Task.FromResult(new AnalyzerResult
        {
            Succeeded = true,
            Summary = $"Evaluated baseline rules and produced {findings.Count} finding(s).",
            Findings = findings
        });
    }
}
