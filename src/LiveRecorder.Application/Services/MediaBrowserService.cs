using LiveRecorder.Application.Abstractions.Recording;
using LiveRecorder.Application.Abstractions.Settings;
using LiveRecorder.Application.Models.Media;

namespace LiveRecorder.Application.Services;

public sealed class MediaBrowserService
{
    private static readonly string[] PreviewableExtensions = [".mp4"];
    private static readonly string[] TranscodableExtensions = [".ts"];

    private readonly ISystemSettingsService _systemSettingsService;
    private readonly IFfmpegService _ffmpegService;
    private readonly IVideoMetadataService _videoMetadataService;

    public MediaBrowserService(
        ISystemSettingsService systemSettingsService,
        IFfmpegService ffmpegService,
        IVideoMetadataService videoMetadataService)
    {
        _systemSettingsService = systemSettingsService;
        _ffmpegService = ffmpegService;
        _videoMetadataService = videoMetadataService;
    }

    public async Task<MediaBrowserResponseDto> BrowseAsync(string? relativePath, bool includeMetadata = false, CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var rootPath = ResolveOutputRoot(settings.OutputRoot);
        var normalizedRelativePath = NormalizeRelativePath(relativePath);
        var targetPath = ResolveScopedPath(rootPath, normalizedRelativePath);

        if (!Directory.Exists(targetPath))
        {
            throw new DirectoryNotFoundException("The requested media directory does not exist.");
        }

        var directories = Directory
            .EnumerateDirectories(targetPath)
            .Select(static directoryPath => new DirectoryInfo(directoryPath))
            .Where(static info => !IsHiddenInternalDirectory(info.Name))
            .Select(info => new MediaBrowserItemDto
            {
                Name = info.Name,
                RelativePath = Path.GetRelativePath(rootPath, info.FullName).Replace('\\', '/'),
                Type = "directory",
                ModifiedAt = info.LastWriteTimeUtc == DateTime.MinValue
                    ? null
                    : new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                CanPreview = false,
                CanTranscode = false
            });

        var items = new List<MediaBrowserItemDto>();
        items.AddRange(directories);

        foreach (var filePath in Directory.EnumerateFiles(targetPath))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var info = new FileInfo(filePath);
            if (IsHiddenInternalFile(info.Name))
            {
                continue;
            }

            var extension = info.Extension.ToLowerInvariant();
            var absolutePath = info.FullName;
            VideoMetadataDto? metadata = null;
            string? thumbnailUrl = null;

            if (includeMetadata && PreviewableExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                var extracted = await _videoMetadataService.ExtractMetadataAsync(absolutePath, cancellationToken);
                if (extracted is not null)
                {
                    metadata = new VideoMetadataDto(
                        extracted.DurationSeconds,
                        extracted.Width,
                        extracted.Height,
                        extracted.VideoCodec,
                        extracted.AudioCodec,
                        extracted.FrameRate,
                        extracted.BitRate);
                }

                var thumb = await _videoMetadataService.GenerateThumbnailAsync(
                    absolutePath,
                    rootPath,
                    extracted?.DurationSeconds,
                    cancellationToken);
                if (thumb is not null)
                {
                    thumbnailUrl = Path.GetRelativePath(rootPath, thumb).Replace('\\', '/');
                }
            }

            items.Add(new MediaBrowserItemDto
            {
                Name = info.Name,
                RelativePath = Path.GetRelativePath(rootPath, absolutePath).Replace('\\', '/'),
                Type = ResolveItemType(extension),
                SizeBytes = info.Length,
                ModifiedAt = info.LastWriteTimeUtc == DateTime.MinValue
                    ? null
                    : new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                CanPreview = PreviewableExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase),
                CanTranscode = TranscodableExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase),
                Metadata = metadata,
                ThumbnailUrl = thumbnailUrl
            });
        }

        var sortedItems = items
            .OrderBy(static item => item.Type != "directory")
            .ThenBy(static item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new MediaBrowserResponseDto
        {
            CurrentPath = normalizedRelativePath,
            ParentPath = string.IsNullOrWhiteSpace(normalizedRelativePath)
                ? null
                : GetParentRelativePath(normalizedRelativePath),
            Breadcrumbs = BuildBreadcrumbs(normalizedRelativePath),
            Items = sortedItems
        };
    }

    /// <summary>
    /// Metadata (and thumbnail) for one media file. Kept as a separate, cancellable call so the UI can
    /// resolve rows lazily instead of blocking the whole directory listing on ffprobe.
    /// </summary>
    public async Task<MediaFileMetadataDto> GetFileMetadataAsync(
        string? relativePath,
        CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var rootPath = ResolveOutputRoot(settings.OutputRoot);
        var normalizedRelativePath = NormalizeRelativePath(relativePath);
        var filePath = ResolveScopedPath(rootPath, normalizedRelativePath);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("The requested file does not exist.", normalizedRelativePath);
        }

        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        if (!PreviewableExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return new MediaFileMetadataDto { RelativePath = normalizedRelativePath };
        }

        var extracted = await _videoMetadataService.ExtractMetadataAsync(filePath, cancellationToken);
        var thumbnail = await _videoMetadataService.GenerateThumbnailAsync(
            filePath,
            rootPath,
            extracted?.DurationSeconds,
            cancellationToken);

        return new MediaFileMetadataDto
        {
            RelativePath = normalizedRelativePath,
            Metadata = extracted is null
                ? null
                : new VideoMetadataDto(
                    extracted.DurationSeconds,
                    extracted.Width,
                    extracted.Height,
                    extracted.VideoCodec,
                    extracted.AudioCodec,
                    extracted.FrameRate,
                    extracted.BitRate),
            ThumbnailUrl = thumbnail is null
                ? null
                : Path.GetRelativePath(rootPath, thumbnail).Replace('\\', '/')
        };
    }

    internal static bool IsHiddenInternalDirectory(string name) =>
        string.IsNullOrWhiteSpace(name) ||
        name.StartsWith(".", StringComparison.Ordinal);

    internal static bool IsHiddenInternalFile(string name) =>
        string.IsNullOrWhiteSpace(name) ||
        name.StartsWith(".", StringComparison.Ordinal) ||
        name.EndsWith(".remux.mp4", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".repairing", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".repairing.mp4", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".ffconcat", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".segments.json", StringComparison.OrdinalIgnoreCase) ||
        name.Contains(".segments.json.", StringComparison.OrdinalIgnoreCase) ||
        name.Contains(".partial.", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".tmp.jpg", StringComparison.OrdinalIgnoreCase);

    public async Task<TranscodeMediaFileResultDto> TranscodeFileAsync(
        TranscodeMediaFileRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var rootPath = ResolveOutputRoot(settings.OutputRoot);
        var normalizedRelativePath = NormalizeRelativePath(request.RelativePath);
        var sourcePath = ResolveScopedPath(rootPath, normalizedRelativePath);

        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The selected .ts file does not exist.", normalizedRelativePath);
        }

        if (!sourcePath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only .ts files can be transcoded from the media browser.");
        }

        return await _ffmpegService.StartManualFinalizeFileAsync(sourcePath, cancellationToken);
    }

    public async Task<string> ResolveFilePathAsync(string? relativePath, CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var rootPath = ResolveOutputRoot(settings.OutputRoot);
        var normalizedRelativePath = NormalizeRelativePath(relativePath);
        var filePath = ResolveScopedPath(rootPath, normalizedRelativePath);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("The requested file does not exist.", normalizedRelativePath);
        }

        return filePath;
    }

    public async Task<string?> ResolveThumbnailPathAsync(string? relativePath, CancellationToken cancellationToken = default)
    {
        var settings = await _systemSettingsService.GetAsync(cancellationToken);
        var rootPath = ResolveOutputRoot(settings.OutputRoot);
        var normalizedRelativePath = NormalizeRelativePath(relativePath);
        var filePath = ResolveScopedPath(rootPath, normalizedRelativePath);
        if (!File.Exists(filePath))
        {
            return null;
        }

        var canonicalRelative = Path.GetRelativePath(rootPath, filePath).Replace('\\', '/').TrimStart('/');
        var thumbKey = canonicalRelative.Replace('/', '_');
        var thumbRoot = Path.Combine(rootPath, ".thumbnails");
        var thumbPath = ResolveScopedPath(thumbRoot, $"{thumbKey}.jpg");
        return File.Exists(thumbPath) ? thumbPath : null;
    }

    internal static string ResolveOutputRoot(string outputRoot) =>
        Path.IsPathRooted(outputRoot)
            ? Path.GetFullPath(outputRoot)
            : Path.GetFullPath(outputRoot, AppContext.BaseDirectory);

    public static string NormalizeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return string.Empty;
        }

        return relativePath
            .Replace('\\', '/')
            .Trim('/')
            .Trim();
    }

    internal static string ResolveScopedPath(string rootPath, string relativePath)
    {
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var normalizedRoot = Path.GetFullPath(rootPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var combinedPath = string.IsNullOrWhiteSpace(relativePath)
            ? normalizedRoot
            : Path.GetFullPath(Path.Combine(normalizedRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        var normalizedCombined = Path.GetFullPath(combinedPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!IsWithinRoot(normalizedCombined, normalizedRoot, pathComparison))
        {
            throw new InvalidOperationException("The requested path is outside the recording output root.");
        }

        // Guard against symlink targets escaping the root directory.
        EnsureNoSymlinkEscape(normalizedCombined, normalizedRoot, pathComparison);

        return normalizedCombined;
    }

    private static bool IsWithinRoot(string candidatePath, string normalizedRoot, StringComparison comparison) =>
        string.Equals(candidatePath, normalizedRoot, comparison) ||
        candidatePath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, comparison);

    private static void EnsureNoSymlinkEscape(string candidatePath, string normalizedRoot, StringComparison comparison)
    {
        FileSystemInfo? info = File.Exists(candidatePath)
            ? new FileInfo(candidatePath)
            : Directory.Exists(candidatePath)
                ? new DirectoryInfo(candidatePath)
                : null;

        if (info is null)
        {
            return;
        }

        var resolvedTarget = info.ResolveLinkTarget(returnFinalTarget: true);
        if (resolvedTarget is not null)
        {
            var normalizedTarget = Path.GetFullPath(resolvedTarget.FullName)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!IsWithinRoot(normalizedTarget, normalizedRoot, comparison))
            {
                throw new InvalidOperationException("The requested symbolic link points outside the recording output root.");
            }
        }
    }

    private static string ResolveItemType(string extension) =>
        extension switch
        {
            ".mp4" => "mp4",
            ".ts" => "ts",
            ".xml" => "xml",
            _ => "other"
        };

    private static string? GetParentRelativePath(string relativePath)
    {
        var parts = relativePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length <= 1)
        {
            return string.Empty;
        }

        return string.Join('/', parts.Take(parts.Length - 1));
    }

    private static IReadOnlyList<MediaBrowserBreadcrumbDto> BuildBreadcrumbs(string relativePath)
    {
        var breadcrumbs = new List<MediaBrowserBreadcrumbDto>
        {
            new()
            {
                Label = "平台目录",
                RelativePath = string.Empty
            }
        };

        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return breadcrumbs;
        }

        var current = string.Empty;
        foreach (var part in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            current = string.IsNullOrWhiteSpace(current) ? part : $"{current}/{part}";
            breadcrumbs.Add(new MediaBrowserBreadcrumbDto
            {
                Label = part,
                RelativePath = current
            });
        }

        return breadcrumbs;
    }
}
