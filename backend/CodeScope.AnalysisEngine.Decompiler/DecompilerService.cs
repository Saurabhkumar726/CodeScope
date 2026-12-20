using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using CodeScope.Contracts.V1;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.Disassembler;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;

namespace CodeScope.AnalysisEngine.Decompiler;

public sealed class DecompilerService
{
    private const int MaxDecompiledChars = 64_000;

    public DecompileResultDto DecompileType(
        string assemblyPath,
        Guid memberId,
        string typeFullName,
        string memberName = "")
    {
        var limitations = new List<string>
        {
            "Reconstructed C# from IL via ICSharpCode.Decompiler; original comments, local variable names and formatting may differ.",
            "Static reconstruction does not capture runtime behavior, dynamic dispatch or reflection targets."
        };

        try
        {
            using var peStream = new FileStream(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var peReader = new PEReader(peStream);
            if (!peReader.HasMetadata)
            {
                return new DecompileResultDto(
                    memberId,
                    typeFullName,
                    memberName,
                    "text",
                    "// Native PE binary: no managed CLI metadata available for C# decompilation.",
                    false,
                    ["Native binary cannot be decompiled to C#."]);
            }

            var settings = new DecompilerSettings(LanguageVersion.Latest)
            {
                ThrowOnAssemblyResolveErrors = false,
                ShowXmlDocumentation = false
            };

            var decompiler = new CSharpDecompiler(assemblyPath, settings);
            var fullTypeName = new FullTypeName(typeFullName);
            var code = decompiler.DecompileTypeAsString(fullTypeName);

            if (code.Length > MaxDecompiledChars)
            {
                code = code[..MaxDecompiledChars] + "\n\n// ... [CodeScope: output truncated at bounded limit of 64,000 characters]";
                limitations.Add("Decompiled output exceeded 64,000 characters and was truncated for safety.");
            }

            return new DecompileResultDto(
                memberId,
                typeFullName,
                string.IsNullOrWhiteSpace(memberName) ? typeFullName : memberName,
                "csharp",
                code,
                true,
                limitations);
        }
        catch (Exception ex)
        {
            limitations.Add($"Fallback triggered: {ex.GetType().Name} - {ex.Message}");
            return new DecompileResultDto(
                memberId,
                typeFullName,
                memberName,
                "text",
                $"// Unable to reconstruct C# for {typeFullName}.\n// Reason: {ex.Message}",
                false,
                limitations);
        }
    }

    public DecompileResultDto DecompileMethodByToken(
        string assemblyPath,
        Guid memberId,
        string typeFullName,
        string memberName,
        string metadataTokenHex)
    {
        if (string.IsNullOrWhiteSpace(metadataTokenHex) ||
            !int.TryParse(metadataTokenHex.Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber,
                null,
                out var token))
        {
            return DecompileType(assemblyPath, memberId, typeFullName, memberName);
        }

        try
        {
            var settings = new DecompilerSettings(LanguageVersion.Latest)
            {
                ThrowOnAssemblyResolveErrors = false
            };
            var decompiler = new CSharpDecompiler(assemblyPath, settings);
            var handle = MetadataTokens.EntityHandle(token);
            if (handle.Kind == HandleKind.MethodDefinition)
            {
                var code = decompiler.DecompileAsString(handle);
                return new DecompileResultDto(
                    memberId,
                    typeFullName,
                    memberName,
                    "csharp",
                    code.Length > MaxDecompiledChars ? code[..MaxDecompiledChars] : code,
                    true,
                    ["Reconstructed C# method from IL via ICSharpCode.Decompiler."]);
            }
        }
        catch
        {
            // Fall back to whole type decompilation
        }

        return DecompileType(assemblyPath, memberId, typeFullName, memberName);
    }

    public DecompileResultDto DisassembleMethodIlByToken(
        string assemblyPath,
        Guid memberId,
        string typeFullName,
        string memberName,
        string metadataTokenHex)
    {
        if (string.IsNullOrWhiteSpace(metadataTokenHex) ||
            !int.TryParse(metadataTokenHex.Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber,
                null,
                out var token))
        {
            return new DecompileResultDto(
                memberId, typeFullName, memberName, "il",
                "// No valid metadata token available for IL disassembly.", false,
                ["IL disassembly requires a valid ECMA-335 method metadata token."]);
        }

        try
        {
            using var peFile = new PEFile(assemblyPath);
            var handle = MetadataTokens.EntityHandle(token);
            if (handle.Kind != HandleKind.MethodDefinition)
            {
                return new DecompileResultDto(
                    memberId, typeFullName, memberName, "il",
                    "// Selected member is not a MethodDefinition token.", false,
                    ["Only MethodDefinition tokens can be disassembled to IL."]);
            }

            var output = new PlainTextOutput();
            var disassembler = new ReflectionDisassembler(output, CancellationToken.None);
            disassembler.DisassembleMethod(peFile, (MethodDefinitionHandle)handle);
            var il = output.ToString();

            var limitations = new List<string>
            {
                "Disassembled ECMA-335 CIL instructions directly from PE metadata via ICSharpCode.Decompiler."
            };

            if (il.Length > MaxDecompiledChars)
            {
                il = il[..MaxDecompiledChars] + "\n// ... [CodeScope: IL output truncated at 64,000 characters]";
                limitations.Add("IL output exceeded 64,000 characters and was truncated for safety.");
            }

            return new DecompileResultDto(memberId, typeFullName, memberName, "il", il, true, limitations);
        }
        catch (Exception ex)
        {
            return new DecompileResultDto(
                memberId, typeFullName, memberName, "il",
                $"// Unable to disassemble IL for {typeFullName}.{memberName}.\n// Reason: {ex.Message}",
                false,
                [$"IL disassembly fallback: {ex.GetType().Name}"]);
        }
    }
}
