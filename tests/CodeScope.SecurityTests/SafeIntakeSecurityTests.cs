using System.IO.Compression;
using CodeScope.AnalysisEngine;
using CodeScope.AnalysisEngine.Metadata;
using CodeScope.Contracts.V1;
using CodeScope.Domain.Enums;
using Xunit;

namespace CodeScope.SecurityTests;

public class SafeIntakeSecurityTests
{
    [Fact]
    public void SafeArchiveExtractor_RejectsPathTraversal()
    {
        var zipPath = Path.Combine(Path.GetTempPath(), $"codescope_trav_{Guid.NewGuid():N}.zip");
        var destDir = Path.Combine(Path.GetTempPath(), $"codescope_dest_{Guid.NewGuid():N}");

        try
        {
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("../../evil.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("malicious");
            }

            var report = SafeArchiveExtractor.ExtractSafely(zipPath, destDir, new SafeIntakeOptions());
            Assert.False(report.Succeeded);
            Assert.Contains("unsafe path", report.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            if (Directory.Exists(destDir)) Directory.Delete(destDir, true);
        }
    }

    [Fact]
    public async Task ManagedMetadataAnalyzer_FailsSafelyOnMalformedPe()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"codescope_bad_{Guid.NewGuid():N}.dll");
        await File.WriteAllBytesAsync(tempFile, [0x4D, 0x5A, 0x00, 0x01, 0xFF, 0xFE]);

        try
        {
            var ctx = new AnalysisContext
            {
                AnalysisRunId = Guid.NewGuid(),
                ArtifactPath = tempFile,
                OriginalFileName = "bad.dll",
                ArtifactHash = "bad-hash",
                Classification = ArtifactClassification.ManagedPe,
                WorkingDirectory = Path.GetTempPath()
            };

            var analyzer = new ManagedMetadataAnalyzer();
            var result = await analyzer.AnalyzeAsync(ctx, CancellationToken.None);

            Assert.False(result.Succeeded);
            Assert.NotEmpty(result.Diagnostics);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }
}
