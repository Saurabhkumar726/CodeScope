using System.Xml.Linq;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeScope.AnalysisEngine.Source;

public sealed class RoslynSourceAnalyzer : IArtifactAnalyzer
{
    public string AnalyzerId => "codescope.source.roslyn";
    public string Version => "1.0.0";

    private const int MaxSourceFiles = 500;

    public async Task<AnalyzerResult> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        if (context.Classification is not (ArtifactClassification.SourceArchive or ArtifactClassification.CSharpSource or ArtifactClassification.Project or ArtifactClassification.Solution))
        {
            return AnalyzerResult.Skip("Artifact is not a supported source input.");
        }

        var diagnostics = new List<string>();
        var assemblies = new List<AnalyzedAssembly>();
        var dependencies = new List<DependencyRecord>();
        var metrics = new List<MetricRecord>();

        var csFiles = new List<string>();
        var csprojFiles = new List<string>();

        if (context.Classification == ArtifactClassification.CSharpSource && File.Exists(context.ArtifactPath))
        {
            csFiles.Add(context.ArtifactPath);
        }
        else if (context.Classification == ArtifactClassification.Project && File.Exists(context.ArtifactPath))
        {
            csprojFiles.Add(context.ArtifactPath);
        }
        else if (Directory.Exists(context.WorkingDirectory))
        {
            csFiles.AddRange(Directory.EnumerateFiles(context.WorkingDirectory, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                         && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                .Take(MaxSourceFiles));
            csprojFiles.AddRange(Directory.EnumerateFiles(context.WorkingDirectory, "*.csproj", SearchOption.AllDirectories));
        }

        // Parse .csproj files as XML ONLY (never execute MSBuild!)
        foreach (var csproj in csprojFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var projName = Path.GetFileNameWithoutExtension(csproj);
            try
            {
                var doc = XDocument.Load(csproj);
                foreach (var projRef in doc.Descendants("ProjectReference"))
                {
                    var include = projRef.Attribute("Include")?.Value;
                    if (!string.IsNullOrWhiteSpace(include))
                    {
                        var targetName = Path.GetFileNameWithoutExtension(include.Replace('\\', '/'));
                        dependencies.Add(new DependencyRecord
                        {
                            AnalysisRunId = context.AnalysisRunId,
                            SourceName = projName,
                            TargetName = targetName,
                            Kind = DependencyKind.ProjectReference,
                            Evidence = $"{Path.GetFileName(csproj)} <ProjectReference Include=\"{include}\" />",
                            IsInferred = false,
                            Confidence = FindingConfidence.High
                        });
                    }
                }

                foreach (var pkgRef in doc.Descendants("PackageReference"))
                {
                    var include = pkgRef.Attribute("Include")?.Value;
                    var version = pkgRef.Attribute("Version")?.Value ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(include))
                    {
                        dependencies.Add(new DependencyRecord
                        {
                            AnalysisRunId = context.AnalysisRunId,
                            SourceName = projName,
                            TargetName = include,
                            Kind = DependencyKind.PackageReference,
                            Version = version,
                            Evidence = $"{Path.GetFileName(csproj)} <PackageReference Include=\"{include}\" />",
                            IsInferred = false,
                            Confidence = FindingConfidence.High
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                diagnostics.Add($"Could not parse project file {Path.GetFileName(csproj)}: {ex.Message}");
            }
        }

        var virtualAssembly = new AnalyzedAssembly
        {
            AnalysisRunId = context.AnalysisRunId,
            Name = Path.GetFileNameWithoutExtension(context.OriginalFileName),
            Version = "source",
            ModuleName = context.OriginalFileName,
            TargetFramework = "source-snapshot",
            IsManaged = true,
            Classification = "csharp-source"
        };

        int syntaxErrorCount = 0;
        int totalTypes = 0;
        int totalMembers = 0;
        int totalComplexity = 0;

        foreach (var csFile in csFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relPath = Directory.Exists(context.WorkingDirectory) && csFile.StartsWith(context.WorkingDirectory, StringComparison.OrdinalIgnoreCase)
                ? Path.GetRelativePath(context.WorkingDirectory, csFile).Replace('\\', '/')
                : Path.GetFileName(csFile);

            var sourceText = await File.ReadAllTextAsync(csFile, cancellationToken);
            var tree = CSharpSyntaxTree.ParseText(sourceText, path: relPath, cancellationToken: cancellationToken);
            var root = await tree.GetRootAsync(cancellationToken);

            syntaxErrorCount += tree.GetDiagnostics(cancellationToken)
                .Count(d => d.Severity == DiagnosticSeverity.Error);

            foreach (var typeDecl in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                totalTypes++;
                var ns = GetNamespace(typeDecl);
                var typeName = typeDecl.Identifier.Text;
                var fullName = string.IsNullOrEmpty(ns) ? typeName : $"{ns}.{typeName}";
                var line = typeDecl.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

                var kind = typeDecl switch
                {
                    InterfaceDeclarationSyntax => "interface",
                    StructDeclarationSyntax => "struct",
                    EnumDeclarationSyntax => "enum",
                    RecordDeclarationSyntax => "record",
                    _ => "class"
                };

                var baseTypes = typeDecl.BaseList?.Types.Select(t => t.Type.ToString()).ToList() ?? [];
                foreach (var bt in baseTypes)
                {
                    dependencies.Add(new DependencyRecord
                    {
                        AnalysisRunId = context.AnalysisRunId,
                        SourceName = fullName,
                        TargetName = bt,
                        Kind = bt.StartsWith('I') && bt.Length > 1 && char.IsUpper(bt[1])
                            ? DependencyKind.InterfaceImplementation
                            : DependencyKind.Inheritance,
                        Evidence = $"{relPath}:{line}",
                        IsInferred = true,
                        Confidence = FindingConfidence.Medium
                    });
                }

                var analyzedType = new AnalyzedType
                {
                    AssemblyId = virtualAssembly.Id,
                    Namespace = ns,
                    Name = typeName,
                    FullName = fullName,
                    Kind = kind,
                    Visibility = ExtractVisibility(typeDecl.Modifiers),
                    MetadataToken = $"src:{line}",
                    BaseType = baseTypes.FirstOrDefault() ?? string.Empty,
                    Interfaces = string.Join(", ", baseTypes.Skip(1)),
                    SourceLocation = $"{relPath}:{line}"
                };

                if (typeDecl is TypeDeclarationSyntax tds)
                {
                    foreach (var member in tds.Members)
                    {
                        switch (member)
                        {
                            case MethodDeclarationSyntax m:
                                totalMembers++;
                                var mLine = m.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                                totalComplexity += EstimateCyclomaticComplexity(m);
                                analyzedType.Members.Add(new AnalyzedMember
                                {
                                    TypeId = analyzedType.Id,
                                    Name = m.Identifier.Text,
                                    Kind = "method",
                                    Signature = $"{m.ReturnType} {m.Identifier.Text}({string.Join(", ", m.ParameterList.Parameters.Select(p => $"{p.Type} {p.Identifier}"))})",
                                    ReturnType = m.ReturnType.ToString(),
                                    Visibility = ExtractVisibility(m.Modifiers),
                                    MetadataToken = $"src:{mLine}",
                                    SourceLocation = $"{relPath}:{mLine}"
                                });
                                break;
                            case PropertyDeclarationSyntax p:
                                totalMembers++;
                                var pLine = p.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                                analyzedType.Members.Add(new AnalyzedMember
                                {
                                    TypeId = analyzedType.Id,
                                    Name = p.Identifier.Text,
                                    Kind = "property",
                                    Signature = $"{p.Type} {p.Identifier.Text}",
                                    ReturnType = p.Type.ToString(),
                                    Visibility = ExtractVisibility(p.Modifiers),
                                    MetadataToken = $"src:{pLine}",
                                    SourceLocation = $"{relPath}:{pLine}"
                                });
                                break;
                        }
                    }
                }

                virtualAssembly.Types.Add(analyzedType);
            }
        }

        if (virtualAssembly.Types.Count > 0 || csFiles.Count > 0)
        {
            assemblies.Add(virtualAssembly);
        }

        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "sourceFileCount", Value = csFiles.Count.ToString() });
        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "projectFileCount", Value = csprojFiles.Count.ToString() });
        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "typeCount", Value = totalTypes.ToString() });
        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "memberCount", Value = totalMembers.ToString() });
        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "syntaxErrorCount", Value = syntaxErrorCount.ToString() });
        metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "cyclomaticComplexityTotal", Value = totalComplexity.ToString() });

        if (syntaxErrorCount > 0)
        {
            diagnostics.Add($"Roslyn reported {syntaxErrorCount} syntax diagnostic error(s) in uploaded source.");
        }

        return new AnalyzerResult
        {
            Succeeded = true,
            HasWarnings = syntaxErrorCount > 0 || diagnostics.Count > 0,
            Summary = $"Parsed {csFiles.Count} C# file(s) and {csprojFiles.Count} project file(s) ({totalTypes} types, {totalMembers} members). No build targets executed.",
            Diagnostics = diagnostics,
            Assemblies = assemblies,
            Dependencies = dependencies,
            Metrics = metrics
        };
    }

    private static string GetNamespace(SyntaxNode node)
    {
        var ns = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault();
        return ns?.Name.ToString() ?? string.Empty;
    }

    private static int EstimateCyclomaticComplexity(MethodDeclarationSyntax method)
    {
        var complexity = 1;
        foreach (var node in method.DescendantNodes())
        {
            if (node is IfStatementSyntax or WhileStatementSyntax or ForStatementSyntax
                or ForEachStatementSyntax or CaseSwitchLabelSyntax or CatchClauseSyntax
                or ConditionalExpressionSyntax or SwitchExpressionArmSyntax)
            {
                complexity++;
            }
            else if (node is BinaryExpressionSyntax bin &&
                     (bin.IsKind(SyntaxKind.LogicalAndExpression) || bin.IsKind(SyntaxKind.LogicalOrExpression)))
            {
                complexity++;
            }
        }
        return complexity;
    }

    private static string ExtractVisibility(SyntaxTokenList modifiers)
    {
        if (modifiers.Any(SyntaxKind.PublicKeyword)) return "public";
        if (modifiers.Any(SyntaxKind.ProtectedKeyword) && modifiers.Any(SyntaxKind.InternalKeyword)) return "protected internal";
        if (modifiers.Any(SyntaxKind.ProtectedKeyword)) return "protected";
        if (modifiers.Any(SyntaxKind.PrivateKeyword)) return "private";
        return "internal";
    }
}
