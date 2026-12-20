namespace CodeScope.Contracts.V1;

public sealed class SafeIntakeOptions
{
    public const string SectionName = "SafeIntake";

    public long MaxUploadBytes { get; set; } = 100 * 1024 * 1024; // 100 MB
    public int MaxArchiveEntries { get; set; } = 2000;
    public long MaxExpandedBytes { get; set; } = 250 * 1024 * 1024; // 250 MB
    public double MaxCompressionRatio { get; set; } = 100.0;
    public int MaxArchiveNestingDepth { get; set; } = 4;
    public string StorageRoot { get; set; } = "data/artifacts";
    public string[] AllowedExtensions { get; set; } =
        [".dll", ".exe", ".zip", ".sln", ".csproj", ".cs"];
}
