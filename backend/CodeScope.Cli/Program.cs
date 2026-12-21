using System.Text.Json;
using CodeScope.AnalysisEngine;
using CodeScope.AnalysisEngine.Metadata;
using CodeScope.AnalysisEngine.Rules;
using CodeScope.AnalysisEngine.Source;
using CodeScope.Domain.Enums;

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  codescope-inspect <path-to-dll-exe-or-cs> [--format json|text|sarif]");
    Console.WriteLine("  codescope-inspect diff <old.dll> <new.dll>");
    return args.Length == 0 ? 1 : 0;
}

if (string.Equals(args[0], "diff", StringComparison.OrdinalIgnoreCase))
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("Usage: codescope-inspect diff <old.dll> <new.dll>");
        return 1;
    }
    var oldCtx = await RunSingleAsync(Path.GetFullPath(args[1]));
    var newCtx = await RunSingleAsync(Path.GetFullPath(args[2]));
    var oldPub = oldCtx.Assemblies.SelectMany(a => a.Types).Where(t => t.Visibility == "public").Select(t => t.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var newPub = newCtx.Assemblies.SelectMany(a => a.Types).Where(t => t.Visibility == "public").Select(t => t.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var removed = oldPub.Except(newPub, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
    var added = newPub.Except(oldPub, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        baseFile = Path.GetFileName(args[1]),
        targetFile = Path.GetFileName(args[2]),
        hasBreakingChanges = removed.Count > 0,
        removedPublicTypes = removed,
        addedPublicTypes = added
    }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    return 0;
}

var targetPath = Path.GetFullPath(args[0]);
if (!File.Exists(targetPath))
{
    Console.Error.WriteLine($"Error: file not found: {targetPath}");
    return 2;
}

var format = "json";
for (var i = 1; i < args.Length - 1; i++)
{
    if (args[i] is "--format" or "-f")
        format = args[i + 1].ToLowerInvariant();
}

var (context, sha256, classification, diagnostics) = await RunSingleTupleAsync(targetPath);
var asm = context.Assemblies.FirstOrDefault();

if (format == "text")
{
    Console.WriteLine($"CodeScope Inspect: {context.OriginalFileName}");
    Console.WriteLine($"Classification:    {classification}");
    Console.WriteLine($"SHA-256:           {sha256}");
    if (asm is not null)
    {
        Console.WriteLine($"Assembly:          {asm.Name} v{asm.Version} ({asm.TargetFramework})");
        Console.WriteLine($"Types:             {asm.Types.Count}");
    }
    Console.WriteLine($"Dependencies:      {context.Dependencies.Count}");
    Console.WriteLine($"Findings:          {context.Findings.Count}");
    return 0;
}

if (format == "sarif")
{
    var sarif = new
    {
        version = "2.1.0",
        runs = new[]
        {
            new
            {
                tool = new { driver = new { name = "codescope-inspect", version = "1.0.0" } },
                results = context.Findings.Select(f => new
                {
                    ruleId = f.RuleId,
                    level = f.Severity is FindingSeverity.Critical or FindingSeverity.High ? "error" : f.Severity == FindingSeverity.Medium ? "warning" : "note",
                    message = new { text = f.Title },
                    locations = new[] { new { physicalLocation = new { artifactLocation = new { uri = f.Location } } } }
                })
            }
        }
    };
    Console.WriteLine(JsonSerializer.Serialize(sarif, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    return 0;
}

var payload = new
{
    classification = asm?.Classification ?? classification.ToString().ToLowerInvariant(),
    sha256,
    assembly = asm is null ? null : new { name = asm.Name, version = asm.Version },
    targetFramework = asm?.TargetFramework ?? string.Empty,
    references = context.Dependencies
        .Where(d => d.Kind is DependencyKind.AssemblyReference or DependencyKind.ProjectReference)
        .Select(d => new { name = d.TargetName, version = d.Version, kind = d.Kind.ToString() }),
    namespaces = asm?.Types
        .GroupBy(t => t.Namespace)
        .OrderBy(g => g.Key)
        .Select(g => new { name = g.Key, typeCount = g.Count() }) ?? Enumerable.Empty<object>(),
    findings = context.Findings.Select(f => new { f.RuleId, severity = f.Severity.ToString(), f.Title, f.Location }),
    diagnostics
};

Console.WriteLine(JsonSerializer.Serialize(payload, new JsonSerializerOptions
{
    WriteIndented = true,
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
}));
return 0;

static async Task<AnalysisContext> RunSingleAsync(string path) => (await RunSingleTupleAsync(path)).Context;

static async Task<(AnalysisContext Context, string Sha256, ArtifactClassification Classification, List<string> Diagnostics)> RunSingleTupleAsync(string path)
{
    var header = new byte[8];
    string sha256;
    await using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        await fs.ReadAtLeastAsync(header, 2, throwOnEndOfStream: false);
        sha256 = await ArtifactClassifier.ComputeSha256Async(fs);
    }

    var fileName = Path.GetFileName(path);
    var classification = ArtifactClassifier.Classify(fileName, header);
    var context = new AnalysisContext
    {
        AnalysisRunId = Guid.NewGuid(),
        ArtifactPath = path,
        OriginalFileName = fileName,
        ArtifactHash = sha256,
        Classification = classification,
        WorkingDirectory = Path.GetDirectoryName(path) ?? "."
    };

    var diagnostics = new List<string>();
    if (classification is ArtifactClassification.ManagedPe or ArtifactClassification.NativePe)
    {
        var meta = await new ManagedMetadataAnalyzer().AnalyzeAsync(context, CancellationToken.None);
        context.Assemblies.AddRange(meta.Assemblies);
        context.Dependencies.AddRange(meta.Dependencies);
        diagnostics.AddRange(meta.Diagnostics);
    }
    else if (classification is ArtifactClassification.CSharpSource or ArtifactClassification.Project)
    {
        var src = await new RoslynSourceAnalyzer().AnalyzeAsync(context, CancellationToken.None);
        context.Assemblies.AddRange(src.Assemblies);
        context.Dependencies.AddRange(src.Dependencies);
        diagnostics.AddRange(src.Diagnostics);
    }
    else
    {
        diagnostics.Add($"Unsupported classification: {classification}");
    }

    var rules = await new StaticRuleAnalyzer().AnalyzeAsync(context, CancellationToken.None);
    context.Findings.AddRange(rules.Findings);
    return (context, sha256, classification, diagnostics);
}
