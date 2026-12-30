namespace LiveRecorder.Application.Models.Recovery;

public static class OrphanArtifactCategories
{
    public const string TempFiles = "tempFiles";
    public const string RecoveryBackups = "recoveryBackups";
    public const string OrphanThumbnails = "orphanThumbnails";
    public const string OrphanMediaFiles = "orphanMediaFiles";
    public const string EmptyDirectories = "emptyDirectories";
}

public sealed class OrphanArtifactItemDto
{
    public string RelativePath { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTimeOffset LastModifiedAt { get; init; }
}

public sealed class OrphanArtifactCategorySummaryDto
{
    public string Category { get; init; } = string.Empty;
    public int Count { get; init; }
    public long TotalBytes { get; init; }
}

public sealed class OrphanArtifactScanResultDto
{
    public string OutputRoot { get; init; } = string.Empty;
    public DateTimeOffset ScannedAt { get; init; }
    public int TotalFileCount { get; init; }
    public long TotalBytes { get; init; }
    public int EmptyDirectoryCount { get; init; }
    public IReadOnlyList<OrphanArtifactCategorySummaryDto> Categories { get; init; } = [];
    public IReadOnlyList<OrphanArtifactItemDto> Items { get; init; } = [];
    public bool Truncated { get; init; }
}

public sealed class OrphanArtifactCleanupRequest
{
    public IReadOnlyList<string> Categories { get; init; } = [];
    public IReadOnlyList<string> RelativePaths { get; init; } = [];
    public bool PruneEmptyDirectories { get; init; } = true;
}

public sealed class OrphanArtifactCleanupResultDto
{
    public int DeletedFileCount { get; init; }
    public long FreedBytes { get; init; }
    public int DeletedDirectoryCount { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class SafeArtifactGcResultDto
{
    public int DeletedTempFiles { get; init; }
    public int DeletedSystemTempLogs { get; init; }
    public int DeletedOrphanThumbnails { get; init; }
    public int DeletedExpiredRecoveryDirs { get; init; }
    public int DeletedEmptyDirectories { get; init; }
    public long FreedBytes { get; init; }
}
