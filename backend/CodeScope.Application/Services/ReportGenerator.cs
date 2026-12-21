using System.Net;
using System.Text;
using System.Text.Json;
using CodeScope.Application.Abstractions;
using CodeScope.Contracts.V1;

namespace CodeScope.Application.Services;

public sealed class ReportGenerator : IReportGenerator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string GenerateJson(
        AnalysisRunDto run,
        IReadOnlyList<AssemblyDto> assemblies,
        DependencyGraphDto graph,
        IReadOnlyList<FindingDto> findings)
    {
        var payload = new
        {
            schemaVersion = "1.0",
            generatedAt = DateTimeOffset.UtcNow,
            product = "CodeScope",
            run,
            assemblies,
            dependencies = graph,
            findings
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    public string GenerateHtml(
        AnalysisRunDto run,
        IReadOnlyList<AssemblyDto> assemblies,
        DependencyGraphDto graph,
        IReadOnlyList<FindingDto> findings)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>CodeScope Report - {WebUtility.HtmlEncode(run.ArtifactFileName)}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:system-ui,-apple-system,sans-serif;background:#F4F1E8;color:#202725;margin:2rem auto;max-width:960px;padding:0 1rem;line-height:1.5}");
        sb.AppendLine("h1,h2{color:#202725;border-bottom:2px solid #B76445;padding-bottom:.35rem}");
        sb.AppendLine(".meta{background:#fff;border:1px solid #d7d2c6;padding:1rem;border-radius:4px;margin-bottom:1.5rem}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;background:#fff;border:1px solid #d7d2c6;margin-bottom:1.5rem}");
        sb.AppendLine("th{background:#202725;color:#F4F1E8;text-align:left;padding:.5rem .75rem;font-size:.85rem}");
        sb.AppendLine("td{padding:.5rem .75rem;border-top:1px solid #e5e0d5;font-size:.9rem;vertical-align:top}");
        sb.AppendLine(".mono{font-family:ui-monospace,Consolas,monospace;font-size:.82rem}");
        sb.AppendLine(".badge{display:inline-block;padding:.15rem .45rem;border-radius:3px;font-size:.75rem;font-weight:600;background:#74818A;color:#fff}");
        sb.AppendLine(".High,.Critical{background:#B76445}.Medium{background:#C49A52}.Low,.Info{background:#74826A}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<h1>CodeScope Analysis Report</h1>");
        sb.AppendLine("<div class=\"meta\">");
        sb.AppendLine($"<p><strong>Artifact:</strong> {WebUtility.HtmlEncode(run.ArtifactFileName)}</p>");
        sb.AppendLine($"<p><strong>SHA-256:</strong> <span class=\"mono\">{WebUtility.HtmlEncode(run.ArtifactHash)}</span></p>");
        sb.AppendLine($"<p><strong>Run ID:</strong> <span class=\"mono\">{run.Id}</span> | <strong>State:</strong> {WebUtility.HtmlEncode(run.State)} | <strong>Engine:</strong> {WebUtility.HtmlEncode(run.EngineVersion)}</p>");
        sb.AppendLine($"<p><strong>Summary:</strong> {WebUtility.HtmlEncode(run.Summary)}</p>");
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>Assemblies</h2><table><thead><tr><th>Name</th><th>Version</th><th>Target Framework</th><th>Managed</th><th>Types</th></tr></thead><tbody>");
        foreach (var a in assemblies)
        {
            sb.AppendLine($"<tr><td class=\"mono\">{WebUtility.HtmlEncode(a.Name)}</td><td>{WebUtility.HtmlEncode(a.Version)}</td><td>{WebUtility.HtmlEncode(a.TargetFramework)}</td><td>{(a.IsManaged ? "Yes" : "No")}</td><td>{a.TypeCount}</td></tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine($"<h2>Dependencies ({graph.Edges.Count} edges, {graph.CircularChains.Count} cycles)</h2>");
        sb.AppendLine("<table><thead><tr><th>Source</th><th>Target</th><th>Kind</th><th>Version</th><th>Inferred</th></tr></thead><tbody>");
        foreach (var e in graph.Edges)
        {
            sb.AppendLine($"<tr><td class=\"mono\">{WebUtility.HtmlEncode(e.Source)}</td><td class=\"mono\">{WebUtility.HtmlEncode(e.Target)}</td><td>{WebUtility.HtmlEncode(e.Kind)}</td><td>{WebUtility.HtmlEncode(e.Version)}</td><td>{(e.IsInferred ? "Yes" : "Observed")}</td></tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine($"<h2>Findings ({findings.Count})</h2>");
        sb.AppendLine("<table><thead><tr><th>Rule</th><th>Severity</th><th>Title</th><th>Location</th><th>Evidence</th></tr></thead><tbody>");
        foreach (var f in findings)
        {
            sb.AppendLine($"<tr><td class=\"mono\">{WebUtility.HtmlEncode(f.RuleId)}</td><td><span class=\"badge {WebUtility.HtmlEncode(f.Severity)}\">{WebUtility.HtmlEncode(f.Severity)}</span></td><td>{WebUtility.HtmlEncode(f.Title)}</td><td class=\"mono\">{WebUtility.HtmlEncode(f.Location)}</td><td>{WebUtility.HtmlEncode(f.Evidence)}</td></tr>");
        }
        sb.AppendLine("</tbody></table>");
        sb.AppendLine("<footer style=\"color:#74818A;font-size:.8rem;border-top:1px solid #d7d2c6;padding-top:.75rem\">Generated by CodeScope — Static analysis results only; uploaded artifacts are never executed.</footer>");
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    public string GenerateSarif(AnalysisRunDto run, IReadOnlyList<FindingDto> findings)
    {
        var rules = findings
            .GroupBy(f => f.RuleId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return new
                {
                    id = first.RuleId,
                    shortDescription = new { text = first.Title },
                    fullDescription = new { text = first.Explanation },
                    defaultConfiguration = new { level = MapSarifLevel(first.Severity) },
                    properties = new { version = first.RuleVersion }
                };
            })
            .ToList();

        var results = findings.Select(f => new
        {
            ruleId = f.RuleId,
            level = MapSarifLevel(f.Severity),
            message = new { text = $"{f.Title}. Evidence: {f.Evidence}" },
            locations = new[]
            {
                new
                {
                    physicalLocation = new
                    {
                        artifactLocation = new { uri = string.IsNullOrWhiteSpace(f.Location) ? run.ArtifactFileName : f.Location }
                    }
                }
            },
            properties = new
            {
                confidence = f.Confidence,
                isInferred = f.IsInferred,
                analysisRunId = run.Id,
                artifactHash = run.ArtifactHash
            }
        }).ToList();

        var sarif = new
        {
            version = "2.1.0",
            runs = new[]
            {
                new
                {
                    tool = new
                    {
                        driver = new
                        {
                            name = "CodeScope",
                            version = run.EngineVersion,
                            informationUri = "https://github.com/Saurabhkumar726/CodeScope",
                            rules
                        }
                    },
                    results
                }
            }
        };

        return JsonSerializer.Serialize(sarif, JsonOptions);
    }

    private static string MapSarifLevel(string severity) => severity.ToLowerInvariant() switch
    {
        "critical" or "high" => "error",
        "medium" => "warning",
        _ => "note"
    };

    public string GenerateCycloneDxSbom(
        AnalysisRunDto run,
        IReadOnlyList<AssemblyDto> assemblies,
        DependencyGraphDto graph)
    {
        var components = graph.Edges
            .Where(e => e.Kind is "AssemblyReference" or "PackageReference" or "ProjectReference")
            .GroupBy(e => e.Target, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var first = g.First();
                return new
                {
                    type = "library",
                    name = first.Target,
                    version = string.IsNullOrWhiteSpace(first.Version) ? "unknown" : first.Version,
                    scope = "required",
                    licenses = GuessDeclaredLicense(first.Target),
                    properties = new[]
                    {
                        new { name = "codescope:dependencyKind", value = first.Kind },
                        new { name = "codescope:evidence", value = first.Evidence },
                        new { name = "codescope:licenseNote", value = "Inventory hint only; verify package license metadata before distribution (not legal advice)." }
                    }
                };
            })
            .ToList();

        var sbom = new
        {
            bomFormat = "CycloneDX",
            specVersion = "1.5",
            version = 1,
            serialNumber = $"urn:uuid:{run.Id}",
            metadata = new
            {
                timestamp = DateTimeOffset.UtcNow,
                tools = new[] { new { vendor = "CodeScope", name = "CodeScope", version = run.EngineVersion } },
                component = new
                {
                    type = "application",
                    name = assemblies.FirstOrDefault()?.Name ?? run.ArtifactFileName,
                    version = assemblies.FirstOrDefault()?.Version ?? "0.0.0",
                    hashes = new[] { new { alg = "SHA-256", content = run.ArtifactHash } }
                }
            },
            components
        };

        return JsonSerializer.Serialize(sbom, JsonOptions);
    }

    private static object[] GuessDeclaredLicense(string packageName)
    {
        if (packageName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
            packageName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
            packageName.StartsWith("ICSharpCode.", StringComparison.OrdinalIgnoreCase))
        {
            return [new { license = new { id = "MIT" } }];
        }
        return [new { license = new { name = "Unknown - review package metadata" } }];
    }

    public string GenerateMarkdown(
        AnalysisRunDto run,
        IReadOnlyList<AssemblyDto> assemblies,
        DependencyGraphDto graph,
        IReadOnlyList<FindingDto> findings)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# CodeScope Report: `{run.ArtifactFileName}`");
        sb.AppendLine();
        sb.AppendLine($"- **Run ID**: `{run.Id}`");
        sb.AppendLine($"- **State**: `{run.State}` | **Profile**: `{run.EngineProfile}` | **Engine**: `{run.EngineVersion}`");
        sb.AppendLine($"- **SHA-256**: `{run.ArtifactHash}`");
        sb.AppendLine($"- **Summary**: {run.Summary}");
        sb.AppendLine();

        sb.AppendLine("## Assemblies");
        sb.AppendLine("| Name | Version | Target Framework | Managed | Types |");
        sb.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var a in assemblies)
            sb.AppendLine($"| `{a.Name}` | {a.Version} | {a.TargetFramework} | {(a.IsManaged ? "Yes" : "No")} | {a.TypeCount} |");
        sb.AppendLine();

        if (graph.Edges.Count > 0)
        {
            sb.AppendLine("## Dependency Graph");
            sb.AppendLine("```mermaid");
            sb.AppendLine("flowchart LR");
            foreach (var e in graph.Edges.Take(40))
            {
                var src = SanitizeMermaidId(e.Source);
                var dst = SanitizeMermaidId(e.Target);
                sb.AppendLine($"    {src}[\"{e.Source}\"] -->|\"{e.Kind}\"| {dst}[\"{e.Target}\"]");
            }
            sb.AppendLine("```");
            sb.AppendLine();
        }

        sb.AppendLine($"## Findings ({findings.Count})");
        if (findings.Count == 0)
        {
            sb.AppendLine("No findings reported.");
        }
        else
        {
            sb.AppendLine("| Rule | Severity | Title | Location | Review |");
            sb.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (var f in findings)
                sb.AppendLine($"| `{f.RuleId}` | {f.Severity} | {f.Title} | `{f.Location}` | {f.ReviewStatus} |");
        }

        sb.AppendLine();
        sb.AppendLine("> Generated by **CodeScope** — static analysis only; uploaded artifacts are never executed.");
        return sb.ToString();
    }

    private static string SanitizeMermaidId(string raw)
    {
        var chars = raw.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        var s = new string(chars);
        return string.IsNullOrEmpty(s) ? "node" : (char.IsDigit(s[0]) ? "n_" + s : s);
    }
}
