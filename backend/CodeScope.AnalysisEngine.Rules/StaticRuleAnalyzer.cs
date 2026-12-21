using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;

namespace CodeScope.AnalysisEngine.Rules;

public sealed class StaticRuleAnalyzer : IArtifactAnalyzer
{
    public string AnalyzerId => "codescope.rules.baseline";
    public string Version => "1.2.0";

    private static readonly string[] SecretNameKeywords =
        ["password", "secret", "apikey", "api_key", "accesstoken", "access_token", "privatekey", "clientsecret"];

    private static readonly string[] WeakCryptoKeywords =
        ["md5", "sha1", "rc2", "tripledes", "des_"];

    private static readonly string[] TlsBypassKeywords =
        ["dangerousacceptanyservercertificate", "servercertificatevalidationcallback", "servicepointmanager"];

    private static readonly string[] ExecKeywords =
        ["processstartinfo", "executesqlraw", "fromsqlraw", "binaryformatter"];

    public Task<AnalyzerResult> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var metrics = new List<MetricRecord>();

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

        // Rule CS0002, CS0005, CS0007, CS0008, CS0009, CS0010
        int totalInternalTypes = 0;
        foreach (var asm in context.Assemblies)
        {
            foreach (var type in asm.Types)
            {
                if (type.Visibility == "internal" && !type.Name.StartsWith('<'))
                    totalInternalTypes++;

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

                // Rule CS0007: Unreferenced internal type candidate (heuristic)
                if (type.Visibility == "internal" && type.Kind == "class" && !type.Name.StartsWith('<'))
                {
                    var isReferenced = context.Dependencies.Any(d =>
                        d.TargetName.Equals(type.Name, StringComparison.OrdinalIgnoreCase) ||
                        d.TargetName.Equals(type.FullName, StringComparison.OrdinalIgnoreCase));
                    if (!isReferenced && type.Members.Count <= 3)
                    {
                        findings.Add(new Finding
                        {
                            AnalysisRunId = context.AnalysisRunId,
                            RuleId = "CS0007",
                            RuleVersion = Version,
                            Title = $"Potential dead/minimal internal type: {type.Name}",
                            Severity = FindingSeverity.Info,
                            Confidence = FindingConfidence.Low,
                            Location = type.SourceLocation ?? type.FullName,
                            Evidence = "Internal class with <=3 members and no observed inheritance/interface target edges.",
                            Explanation = "Heuristic signal only; verify reflection, DI registration, and runtime usage before removing code.",
                            IsInferred = true
                        });
                    }
                }

                foreach (var member in type.Members)
                {
                    var lower = member.Name.ToLowerInvariant();

                    // Rule CS0005: Secret-bearing member name candidate (never logs raw secret values)
                    if (member.Kind is "field" or "property" && SecretNameKeywords.Any(k => lower.Contains(k, StringComparison.Ordinal)))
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

                    // Rule CS0008: Weak/legacy cryptography indicator
                    if (WeakCryptoKeywords.Any(k => lower.Contains(k, StringComparison.Ordinal)))
                    {
                        findings.Add(new Finding
                        {
                            AnalysisRunId = context.AnalysisRunId,
                            RuleId = "CS0008",
                            RuleVersion = Version,
                            Title = $"Weak/legacy crypto indicator: {type.Name}.{member.Name}",
                            Severity = FindingSeverity.Medium,
                            Confidence = FindingConfidence.Medium,
                            Location = member.SourceLocation ?? $"{type.FullName}.{member.Name}",
                            Evidence = $"Member name '{member.Name}' matches legacy algorithm heuristic (MD5/SHA1/DES/RC2).",
                            Explanation = "If used for security purposes (passwords, signatures, encryption), migrate to modern primitives (SHA-256+, AES-GCM, PBKDF2/Argon2).",
                            IsInferred = true
                        });
                    }

                    // Rule CS0009: TLS validation bypass indicator
                    if (TlsBypassKeywords.Any(k => lower.Contains(k, StringComparison.Ordinal)))
                    {
                        findings.Add(new Finding
                        {
                            AnalysisRunId = context.AnalysisRunId,
                            RuleId = "CS0009",
                            RuleVersion = Version,
                            Title = $"TLS validation configuration indicator: {type.Name}.{member.Name}",
                            Severity = FindingSeverity.High,
                            Confidence = FindingConfidence.Medium,
                            Location = member.SourceLocation ?? $"{type.FullName}.{member.Name}",
                            Evidence = $"Identifier '{member.Name}' relates to TLS certificate validation.",
                            Explanation = "Ensure server certificate validation is never bypassed in production deployments.",
                            IsInferred = true
                        });
                    }

                    // Rule CS0010: Risky execution / deserialization indicator
                    if (ExecKeywords.Any(k => lower.Contains(k, StringComparison.Ordinal)))
                    {
                        findings.Add(new Finding
                        {
                            AnalysisRunId = context.AnalysisRunId,
                            RuleId = "CS0010",
                            RuleVersion = Version,
                            Title = $"Sensitive execution/deserialization API indicator: {type.Name}.{member.Name}",
                            Severity = FindingSeverity.High,
                            Confidence = FindingConfidence.Medium,
                            Location = member.SourceLocation ?? $"{type.FullName}.{member.Name}",
                            Evidence = $"Identifier '{member.Name}' matches risky execution/raw SQL/deserialization heuristic.",
                            Explanation = "Verify strict input parameterization/allow-listing and avoid unsafe binary deserializers.",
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

        // Rule CS0006: Clean Architecture layer boundary heuristic
        foreach (var dep in context.Dependencies.Where(d => d.Kind is DependencyKind.AssemblyReference or DependencyKind.ProjectReference))
        {
            var srcIsDomain = dep.SourceName.EndsWith(".Domain", StringComparison.OrdinalIgnoreCase);
            var targetIsForbidden =
                dep.TargetName.Contains(".Infrastructure", StringComparison.OrdinalIgnoreCase) ||
                dep.TargetName.Contains(".API", StringComparison.OrdinalIgnoreCase) ||
                dep.TargetName.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase);

            if (srcIsDomain && targetIsForbidden)
            {
                findings.Add(new Finding
                {
                    AnalysisRunId = context.AnalysisRunId,
                    RuleId = "CS0006",
                    RuleVersion = Version,
                    Title = $"Architecture layer violation: {dep.SourceName} -> {dep.TargetName}",
                    Severity = FindingSeverity.High,
                    Confidence = FindingConfidence.High,
                    Location = $"{dep.SourceName} -> {dep.TargetName}",
                    Evidence = dep.Evidence,
                    Explanation = "Domain layers should remain independent of Infrastructure, API, and persistence frameworks.",
                    IsInferred = false
                });
            }
        }

        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "ruleCountEvaluated", Value = "10" });
        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "internalTypeCount", Value = totalInternalTypes.ToString() });
        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "findingCount", Value = findings.Count.ToString() });

        return Task.FromResult(new AnalyzerResult
        {
            Succeeded = true,
            Summary = $"Evaluated rules CS0001-CS0010 (v{Version}) and produced {findings.Count} finding(s).",
            Findings = findings,
            Metrics = metrics
        });
    }
}
