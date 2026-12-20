using System.Security.Cryptography;
using CodeScope.Application.Abstractions;
using CodeScope.Contracts.V1;
using CodeScope.Domain.Enums;
using Microsoft.Extensions.Options;

namespace CodeScope.Infrastructure.Storage;

public sealed class LocalArtifactStorage : IArtifactStorage
{
    private readonly string _root;

    public LocalArtifactStorage(IOptions<SafeIntakeOptions> options)
    {
        _root = Path.GetFullPath(options.Value.StorageRoot);
        Directory.CreateDirectory(_root);
    }

    public string ResolveSafePath(string storageKey)
    {
        var normalized = storageKey.Replace('\\', '/').TrimStart('/');
        var full = Path.GetFullPath(Path.Combine(_root, normalized));
        var rootPrefix = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Storage key escapes private storage root.");
        }
        return full;
    }

    public async Task<string> SaveAsync(string storageKey, Stream content, CancellationToken cancellationToken = default)
    {
        var path = ResolveSafePath(storageKey);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (content.CanSeek)
            content.Position = 0;

        await using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(fs, cancellationToken);
        return storageKey;
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var path = ResolveSafePath(storageKey);
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Task.FromResult(stream);
    }

    public Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var path = ResolveSafePath(storageKey);
        return Task.FromResult(File.Exists(path));
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var path = ResolveSafePath(storageKey);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }
}

public sealed class ArtifactIntakeService(IOptions<SafeIntakeOptions> options) : IArtifactIntakeService
{
    public async Task<IntakeValidationResult> ValidateAndHashAsync(
        string fileName,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        var opts = options.Value;
        var rawName = Path.GetFileName(fileName ?? string.Empty);
        if (string.IsNullOrWhiteSpace(rawName))
            return Fail("Missing file name.");

        var ext = Path.GetExtension(rawName).ToLowerInvariant();
        if (!opts.AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            return Fail($"File extension '{ext}' is not supported. Allowed: {string.Join(", ", opts.AllowedExtensions)}.");

        var invalidChars = Path.GetInvalidFileNameChars();
        var safeFileName = new string(rawName.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());

        if (content.CanSeek)
            content.Position = 0;

        var header = new byte[8];
        var read = await content.ReadAsync(header.AsMemory(0, 8), cancellationToken);
        if (content.CanSeek)
            content.Position = 0;

        var classification = ext switch
        {
            ".dll" or ".exe" => read >= 2 && header[0] == (byte)'M' && header[1] == (byte)'Z'
                ? ArtifactClassification.ManagedPe
                : ArtifactClassification.Unsupported,
            ".zip" => read >= 4 && header[0] == 0x50 && header[1] == 0x4B
                ? ArtifactClassification.SourceArchive
                : ArtifactClassification.Unsupported,
            ".sln" => ArtifactClassification.Solution,
            ".csproj" => ArtifactClassification.Project,
            ".cs" => ArtifactClassification.CSharpSource,
            _ => ArtifactClassification.Unsupported
        };

        if (classification == ArtifactClassification.Unsupported)
            return Fail($"File signature for '{safeFileName}' does not match a supported format.");

        long sizeBytes = content.CanSeek ? content.Length : 0;
        if (sizeBytes > opts.MaxUploadBytes)
            return Fail($"File exceeds maximum upload limit ({opts.MaxUploadBytes / (1024 * 1024)} MB).");

        var hashBytes = await SHA256.HashDataAsync(content, cancellationToken);
        var sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();

        if (content.CanSeek)
        {
            sizeBytes = content.Length;
            content.Position = 0;
        }

        return new IntakeValidationResult(true, null, sha256, sizeBytes, classification, safeFileName);
    }

    private static IntakeValidationResult Fail(string message) =>
        new(false, message, string.Empty, 0, ArtifactClassification.Unsupported, string.Empty);
}
