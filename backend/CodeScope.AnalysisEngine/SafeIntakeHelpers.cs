using System.IO.Compression;
using System.Security.Cryptography;
using CodeScope.Contracts.V1;
using CodeScope.Domain.Enums;

namespace CodeScope.AnalysisEngine;

public static class ArtifactClassifier
{
    public static ArtifactClassification Classify(string fileName, ReadOnlySpan<byte> header)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".dll" or ".exe" => HasMzHeader(header) ? ArtifactClassification.ManagedPe : ArtifactClassification.Unsupported,
            ".zip" => HasZipHeader(header) ? ArtifactClassification.SourceArchive : ArtifactClassification.Unsupported,
            ".sln" => ArtifactClassification.Solution,
            ".csproj" => ArtifactClassification.Project,
            ".cs" => ArtifactClassification.CSharpSource,
            _ => ArtifactClassification.Unsupported
        };
    }

    public static bool HasMzHeader(ReadOnlySpan<byte> header) =>
        header.Length >= 2 && header[0] == (byte)'M' && header[1] == (byte)'Z';

    public static bool HasZipHeader(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && header[0] == 0x50 && header[1] == 0x4B &&
        (header[2] == 0x03 || header[2] == 0x05 || header[2] == 0x07);

    public static string SanitizeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName ?? string.Empty);
        if (string.IsNullOrWhiteSpace(name))
            return "artifact.bin";

        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return cleaned.Trim().TrimStart('.');
    }

    public static async Task<string> ComputeSha256Async(Stream stream, CancellationToken ct = default)
    {
        if (stream.CanSeek)
            stream.Position = 0;
        var hash = await SHA256.HashDataAsync(stream, ct);
        if (stream.CanSeek)
            stream.Position = 0;
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

public static class SafeArchiveExtractor
{
    public sealed record ExtractionReport(bool Succeeded, string? Error, int ExtractedFiles, long TotalBytes, List<string> Files);

    public static ExtractionReport ExtractSafely(
        string zipPath,
        string destinationDirectory,
        SafeIntakeOptions options)
    {
        var fullDest = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(fullDest);
        var destPrefix = fullDest.EndsWith(Path.DirectorySeparatorChar)
            ? fullDest
            : fullDest + Path.DirectorySeparatorChar;

        long totalBytes = 0;
        int entryCount = 0;
        var extracted = new List<string>();

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            entryCount++;
            if (entryCount > options.MaxArchiveEntries)
                return new(false, $"Archive exceeds maximum entry limit ({options.MaxArchiveEntries}).", extracted.Count, totalBytes, extracted);

            // Reject absolute paths, drive letters, and path traversal
            var rawName = entry.FullName.Replace('\\', '/');
            if (rawName.StartsWith('/') || rawName.Contains(':') || rawName.Split('/').Contains(".."))
                return new(false, $"Archive contains unsafe path entry: {entry.FullName}", extracted.Count, totalBytes, extracted);

            // Reject symlinks (Unix external attributes)
            var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixMode == 0xA000)
                return new(false, $"Archive contains forbidden symlink entry: {entry.FullName}", extracted.Count, totalBytes, extracted);

            if (string.IsNullOrEmpty(entry.Name))
                continue; // directory entry

            if (entry.CompressedLength > 0)
            {
                var ratio = (double)entry.Length / entry.CompressedLength;
                if (ratio > options.MaxCompressionRatio)
                    return new(false, $"Archive entry exceeds compression ratio limit ({ratio:F1}x).", extracted.Count, totalBytes, extracted);
            }

            totalBytes += entry.Length;
            if (totalBytes > options.MaxExpandedBytes)
                return new(false, $"Archive exceeds maximum expanded size ({options.MaxExpandedBytes} bytes).", extracted.Count, totalBytes, extracted);

            var targetPath = Path.GetFullPath(Path.Combine(fullDest, entry.FullName));
            if (!targetPath.StartsWith(destPrefix, StringComparison.OrdinalIgnoreCase))
                return new(false, $"Archive path escapes extraction directory: {entry.FullName}", extracted.Count, totalBytes, extracted);

            var parentDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parentDir))
                Directory.CreateDirectory(parentDir);

            entry.ExtractToFile(targetPath, overwrite: true);
            extracted.Add(targetPath);
        }

        return new(true, null, extracted.Count, totalBytes, extracted);
    }
}
