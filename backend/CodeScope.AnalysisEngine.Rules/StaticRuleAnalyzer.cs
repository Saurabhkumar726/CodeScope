using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;

namespace CodeScope.AnalysisEngine.Rules;

public sealed class StaticRuleAnalyzer : IArtifactAnalyzer
{
    public string AnalyzerId => "codescope.rules.baseline";
    public string Version => "1.1.0";

    private static readonly string[] SecretNameKeywords =
        ["password", "secret", "apikey", "api_key", "accesstoken", "access_token", "privatekey", "clientsecret"];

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

                // Rule CS0005: Secret-bearing member name candidate (never logs raw secret values)
                foreach (var member in type.Members.Where(m => m.Kind is "field" or "property"))
                {
                    var lower = member.Name.ToLowerInvariant();
                    if (SecretNameKeywords.Any(k => lower.Contains(k, StringComparison.Ordinal)))
                    {
                        findings.Add(new Finding
                        {
                            AnalysisRunId = context.AnalysisRunId,
                            RuleId = "CS0005",
                            RuleVersion = Version,
                            Title = $"Potential secret-bearing member: {type.Name}.{member.Name}",
                            Severity = FindingSeverity.Medium,
                            Confidence = FindingConfidence.Low,
                            Location = member.SourceLocation ?? $"{type.FullName}.{member.Name}",
                            Evidence = $"Member name '{member.Name}' matches credential keyword heuristic (value not inspected or logged).",
                            Explanation = "Review whether sensitive values are sourced securely from environment/secret storage rather than embedded in code.",
                            IsInferred = true
                        });
                    }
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

        // Rule CS0004: High fan-out dependency indicator
        var fanOut = context.Dependencies
            .Where(d => d.Kind is DependencyKind.AssemblyReference or DependencyKind.ProjectReference)
            .GroupBy(d => d.SourceName, StringComparer.OrdinalIgnoreCase);

        foreach (var group in fanOut)
        {
            var distinctTargets = group.Select(g => g.TargetName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (distinctTargets >= 25)
            {
                findings.Add(new Finding
                {
                    AnalysisRunId = context.AnalysisRunId,
                    RuleId = "CS0004",
                    RuleVersion = Version,
                    Title = $"High dependency fan-out: {group.Key} ({distinctTargets} references)",
                    Severity = FindingSeverity.Low,
                    Confidence = FindingConfidence.Medium,
                    Location = group.Key,
                    Evidence = $"Observed {distinctTargets} distinct direct assembly/project references (threshold: 25).",
                    Explanation = "High fan-out can indicate tight coupling or broad orchestration responsibilities; review module boundaries during modernization.",
                    IsInferred = true
                });
            }
        }

        return Task.FromResult(new AnalyzerResult
        {
            Succeeded = true,
            Summary = $"Evaluated baseline rules v{Version} and produced {findings.Count} finding(s).",
            Findings = findings
        });
    }
}
