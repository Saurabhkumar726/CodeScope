using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;

namespace CodeScope.AnalysisEngine.Metadata;

public sealed class ManagedMetadataAnalyzer : IArtifactAnalyzer
{
    public string AnalyzerId => "codescope.metadata.ecma335";
    public string Version => "1.0.0";

    private const int MaxTypes = 5000;
    private const int MaxMembersPerType = 500;

    public Task<AnalyzerResult> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        if (context.Classification is not (ArtifactClassification.ManagedPe or ArtifactClassification.NativePe))
        {
            return Task.FromResult(AnalyzerResult.Skip("Artifact is not a PE binary."));
        }

        if (!File.Exists(context.ArtifactPath))
        {
            return Task.FromResult(AnalyzerResult.Fail("Artifact file not found on disk."));
        }

        var diagnostics = new List<string>();
        var assemblies = new List<AnalyzedAssembly>();
        var dependencies = new List<DependencyRecord>();
        var metrics = new List<MetricRecord>();

        try
        {
            using var stream = new FileStream(context.ArtifactPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var peReader = new PEReader(stream, PEStreamOptions.Default);

            if (!peReader.HasMetadata)
            {
                var nativeAssembly = new AnalyzedAssembly
                {
                    AnalysisRunId = context.AnalysisRunId,
                    Name = Path.GetFileNameWithoutExtension(context.OriginalFileName),
                    Version = "0.0.0.0",
                    ModuleName = context.OriginalFileName,
                    IsManaged = false,
                    Classification = "native-pe"
                };
                assemblies.Add(nativeAssembly);
                diagnostics.Add("PE binary does not contain CLI/managed metadata (likely native PE).");

                return Task.FromResult(new AnalyzerResult
                {
                    Succeeded = true,
                    HasWarnings = true,
                    Summary = "Classified as native PE (no managed metadata).",
                    Diagnostics = diagnostics,
                    Assemblies = assemblies,
                    Metrics = [new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "isManaged", Value = "false" }]
                });
            }

            var reader = peReader.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                diagnostics.Add("PE contains metadata tables but no Assembly manifest.");
                return Task.FromResult(new AnalyzerResult
                {
                    Succeeded = true,
                    HasWarnings = true,
                    Summary = "Metadata present without assembly manifest.",
                    Diagnostics = diagnostics
                });
            }

            var asmDef = reader.GetAssemblyDefinition();
            var modDef = reader.GetModuleDefinition();
            var asmName = reader.GetString(asmDef.Name);
            var targetFramework = ReadTargetFramework(reader, asmDef);

            var assembly = new AnalyzedAssembly
            {
                AnalysisRunId = context.AnalysisRunId,
                Name = asmName,
                Version = asmDef.Version.ToString(),
                Culture = asmDef.Culture.IsNil ? "neutral" : reader.GetString(asmDef.Culture),
                PublicKeyToken = asmDef.PublicKey.IsNil ? string.Empty : ComputePublicKeyToken(reader.GetBlobBytes(asmDef.PublicKey)),
                TargetFramework = targetFramework,
                ModuleName = reader.GetString(modDef.Name),
                RuntimeVersion = reader.MetadataVersion,
                IsManaged = true,
                Classification = "managed-dotnet-assembly"
            };

            // Assembly references
            foreach (var refHandle in reader.AssemblyReferences)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var asmRef = reader.GetAssemblyReference(refHandle);
                var refName = reader.GetString(asmRef.Name);
                dependencies.Add(new DependencyRecord
                {
                    AnalysisRunId = context.AnalysisRunId,
                    SourceName = asmName,
                    TargetName = refName,
                    Kind = DependencyKind.AssemblyReference,
                    Version = asmRef.Version.ToString(),
                    Evidence = $"AssemblyRef token 0x{MetadataTokens.GetToken(refHandle):X8}",
                    IsInferred = false,
                    Confidence = FindingConfidence.High
                });
            }

            int totalTypes = 0;
            int totalMembers = 0;

            foreach (var typeHandle in reader.TypeDefinitions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (totalTypes >= MaxTypes)
                {
                    diagnostics.Add($"Type extraction truncated at {MaxTypes} types (bounded limit).");
                    break;
                }

                var typeDef = reader.GetTypeDefinition(typeHandle);
                var typeName = reader.GetString(typeDef.Name);
                var typeNs = reader.GetString(typeDef.Namespace);
                if (typeName == "<Module>")
                    continue;

                totalTypes++;
                var fullName = string.IsNullOrEmpty(typeNs) ? typeName : $"{typeNs}.{typeName}";
                var baseType = GetEntityHandleName(reader, typeDef.BaseType);
                var interfaces = new List<string>();
                foreach (var ifaceHandle in typeDef.GetInterfaceImplementations())
                {
                    var iface = reader.GetInterfaceImplementation(ifaceHandle);
                    var ifaceName = GetEntityHandleName(reader, iface.Interface);
                    if (!string.IsNullOrEmpty(ifaceName))
                    {
                        interfaces.Add(ifaceName);
                        dependencies.Add(new DependencyRecord
                        {
                            AnalysisRunId = context.AnalysisRunId,
                            SourceName = fullName,
                            TargetName = ifaceName,
                            Kind = DependencyKind.InterfaceImplementation,
                            Evidence = $"TypeDef token 0x{MetadataTokens.GetToken(typeHandle):X8}",
                            IsInferred = false,
                            Confidence = FindingConfidence.High
                        });
                    }
                }

                if (!string.IsNullOrEmpty(baseType) && baseType is not ("System.Object" or "System.ValueType" or "System.Enum"))
                {
                    dependencies.Add(new DependencyRecord
                    {
                        AnalysisRunId = context.AnalysisRunId,
                        SourceName = fullName,
                        TargetName = baseType,
                        Kind = DependencyKind.Inheritance,
                        Evidence = $"TypeDef BaseType token 0x{MetadataTokens.GetToken(typeHandle):X8}",
                        IsInferred = false,
                        Confidence = FindingConfidence.High
                    });
                }

                var analyzedType = new AnalyzedType
                {
                    AssemblyId = assembly.Id,
                    Namespace = typeNs,
                    Name = typeName,
                    FullName = fullName,
                    Kind = DetermineTypeKind(typeDef, baseType),
                    Visibility = DetermineTypeVisibility(typeDef.Attributes),
                    MetadataToken = $"0x{MetadataTokens.GetToken(typeHandle):X8}",
                    BaseType = baseType,
                    Interfaces = string.Join(", ", interfaces)
                };

                int memberCount = 0;
                foreach (var methodHandle in typeDef.GetMethods())
                {
                    if (memberCount >= MaxMembersPerType)
                    {
                        diagnostics.Add($"Member extraction truncated for {fullName} at {MaxMembersPerType}.");
                        break;
                    }
                    var methodDef = reader.GetMethodDefinition(methodHandle);
                    var methodName = reader.GetString(methodDef.Name);
                    memberCount++;
                    totalMembers++;

                    analyzedType.Members.Add(new AnalyzedMember
                    {
                        TypeId = analyzedType.Id,
                        Name = methodName,
                        Kind = methodName is ".ctor" or ".cctor" ? "constructor" : "method",
                        Signature = FormatMethodSignature(methodDef, methodName),
                        ReturnType = "metadata",
                        Visibility = DetermineMethodVisibility(methodDef.Attributes),
                        MetadataToken = $"0x{MetadataTokens.GetToken(methodHandle):X8}"
                    });
                }

                foreach (var fieldHandle in typeDef.GetFields())
                {
                    if (memberCount >= MaxMembersPerType)
                        break;
                    var fieldDef = reader.GetFieldDefinition(fieldHandle);
                    memberCount++;
                    totalMembers++;

                    analyzedType.Members.Add(new AnalyzedMember
                    {
                        TypeId = analyzedType.Id,
                        Name = reader.GetString(fieldDef.Name),
                        Kind = "field",
                        Signature = reader.GetString(fieldDef.Name),
                        ReturnType = "field",
                        Visibility = DetermineFieldVisibility(fieldDef.Attributes),
                        MetadataToken = $"0x{MetadataTokens.GetToken(fieldHandle):X8}"
                    });
                }

                assembly.Types.Add(analyzedType);
            }

            assemblies.Add(assembly);
            metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "typeCount", Value = totalTypes.ToString() });
            metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "memberCount", Value = totalMembers.ToString() });
            metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "assemblyRefCount", Value = reader.AssemblyReferences.Count.ToString() });
            metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "manifestResourceCount", Value = reader.ManifestResources.Count.ToString() });
            metrics.Add(new MetricRecord { AnalysisRunId = context.AnalysisRunId, Key = "isManaged", Value = "true" });

            return Task.FromResult(new AnalyzerResult
            {
                Succeeded = true,
                HasWarnings = diagnostics.Count > 0,
                Summary = $"Extracted {asmName} v{asmDef.Version} ({totalTypes} types, {totalMembers} members, {reader.AssemblyReferences.Count} refs).",
                Diagnostics = diagnostics,
                Assemblies = assemblies,
                Dependencies = dependencies,
                Metrics = metrics
            });
        }
        catch (BadImageFormatException ex)
        {
            return Task.FromResult(AnalyzerResult.Fail($"Malformed or unsupported PE/CLI image: {ex.Message}"));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Task.FromResult(AnalyzerResult.Fail($"Metadata analysis failed safely: {ex.GetType().Name}"));
        }
    }

    private static string ReadTargetFramework(MetadataReader reader, AssemblyDefinition asmDef)
    {
        foreach (var attrHandle in asmDef.GetCustomAttributes())
        {
            var attr = reader.GetCustomAttribute(attrHandle);
            var attrTypeName = GetConstructorDeclaringTypeName(reader, attr.Constructor);
            if (attrTypeName == "System.Runtime.Versioning.TargetFrameworkAttribute")
            {
                try
                {
                    var blob = reader.GetBlobReader(attr.Value);
                    var prolog = blob.ReadUInt16();
                    if (prolog == 0x0001)
                    {
                        var framework = blob.ReadSerializedString();
                        if (!string.IsNullOrEmpty(framework))
                            return framework;
                    }
                }
                catch
                {
                    // Ignore malformed attribute payload
                }
            }
        }
        return string.Empty;
    }

    private static string GetConstructorDeclaringTypeName(MetadataReader reader, EntityHandle ctor)
    {
        return ctor.Kind switch
        {
            HandleKind.MemberReference => GetEntityHandleName(reader, reader.GetMemberReference((MemberReferenceHandle)ctor).Parent),
            HandleKind.MethodDefinition => GetEntityHandleName(reader, reader.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType()),
            _ => string.Empty
        };
    }

    private static string GetEntityHandleName(MetadataReader reader, EntityHandle handle)
    {
        if (handle.IsNil)
            return string.Empty;

        switch (handle.Kind)
        {
            case HandleKind.TypeReference:
                var tr = reader.GetTypeReference((TypeReferenceHandle)handle);
                var trNs = reader.GetString(tr.Namespace);
                var trName = reader.GetString(tr.Name);
                return string.IsNullOrEmpty(trNs) ? trName : $"{trNs}.{trName}";
            case HandleKind.TypeDefinition:
                var td = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
                var tdNs = reader.GetString(td.Namespace);
                var tdName = reader.GetString(td.Name);
                return string.IsNullOrEmpty(tdNs) ? tdName : $"{tdNs}.{tdName}";
            default:
                return string.Empty;
        }
    }

    private static string DetermineTypeKind(TypeDefinition typeDef, string baseType)
    {
        if ((typeDef.Attributes & TypeAttributes.Interface) != 0)
            return "interface";
        if (baseType == "System.Enum")
            return "enum";
        if (baseType == "System.ValueType")
            return "struct";
        if (baseType == "System.MulticastDelegate" || baseType == "System.Delegate")
            return "delegate";
        return "class";
    }

    private static string DetermineTypeVisibility(TypeAttributes attrs) =>
        (attrs & TypeAttributes.VisibilityMask) switch
        {
            TypeAttributes.Public or TypeAttributes.NestedPublic => "public",
            TypeAttributes.NestedPrivate => "private",
            TypeAttributes.NestedFamily => "protected",
            TypeAttributes.NestedFamORAssem => "protected internal",
            _ => "internal"
        };

    private static string DetermineMethodVisibility(MethodAttributes attrs) =>
        (attrs & MethodAttributes.MemberAccessMask) switch
        {
            MethodAttributes.Public => "public",
            MethodAttributes.Private => "private",
            MethodAttributes.Family => "protected",
            MethodAttributes.FamORAssem => "protected internal",
            _ => "internal"
        };

    private static string DetermineFieldVisibility(FieldAttributes attrs) =>
        (attrs & FieldAttributes.FieldAccessMask) switch
        {
            FieldAttributes.Public => "public",
            FieldAttributes.Private => "private",
            FieldAttributes.Family => "protected",
            FieldAttributes.FamORAssem => "protected internal",
            _ => "internal"
        };

    private static string FormatMethodSignature(MethodDefinition method, string name)
    {
        var modifiers = new List<string>();
        if ((method.Attributes & MethodAttributes.Static) != 0)
            modifiers.Add("static");
        if ((method.Attributes & MethodAttributes.Abstract) != 0)
            modifiers.Add("abstract");
        else if ((method.Attributes & MethodAttributes.Virtual) != 0)
            modifiers.Add("virtual");

        var prefix = modifiers.Count > 0 ? string.Join(" ", modifiers) + " " : string.Empty;
        return $"{DetermineMethodVisibility(method.Attributes)} {prefix}{name}(...)";
    }

    private static string ComputePublicKeyToken(byte[] publicKey)
    {
        if (publicKey.Length == 0)
            return string.Empty;
        var hash = System.Security.Cryptography.SHA1.HashData(publicKey);
        var token = hash[^8..];
        Array.Reverse(token);
        return Convert.ToHexString(token).ToLowerInvariant();
    }
}
