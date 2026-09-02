using LiveRecorder.Application.Abstractions.Storage;

namespace LiveRecorder.Infrastructure.Services;

public sealed class DriveInfoStorageCapacityProvider : IStorageCapacityProvider
{
    public StorageVolumeCapacity GetCapacity(string outputPath)
    {
        var volumes = new List<StorageVolumeCapacity>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady)
                {
                    volumes.Add(new StorageVolumeCapacity(
                        drive.RootDirectory.FullName,
                        drive.TotalSize,
                        drive.AvailableFreeSpace));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException or ArgumentException or NotSupportedException)
            {
                // Ignore malformed FUSE/cloud mount capacities and continue
                // looking for the volume that contains the output path.
            }
        }

        var selected = SelectBestVolume(outputPath, volumes);
        if (selected is not null)
        {
            return selected;
        }

        var fallbackRoot = Path.GetPathRoot(outputPath);
        if (string.IsNullOrWhiteSpace(fallbackRoot))
        {
            throw new InvalidOperationException($"No mounted volume contains output path '{outputPath}'.");
        }

        var fallback = new DriveInfo(fallbackRoot);
        if (!fallback.IsReady)
        {
            throw new IOException($"Storage volume '{fallbackRoot}' is not ready.");
        }

        return new StorageVolumeCapacity(
            fallback.RootDirectory.FullName,
            fallback.TotalSize,
            fallback.AvailableFreeSpace);
    }

    internal static StorageVolumeCapacity? SelectBestVolume(
        string outputPath,
        IReadOnlyCollection<StorageVolumeCapacity> volumes)
    {
        var normalizedPath = NormalizeForMountComparison(outputPath);
        return volumes
            .Select(volume => new
            {
                Volume = volume,
                NormalizedRoot = NormalizeForMountComparison(volume.VolumeRoot)
            })
            .Where(item => IsPathWithinMount(normalizedPath, item.NormalizedRoot))
            .OrderByDescending(item => item.NormalizedRoot.Length)
            .Select(item => item.Volume)
            .FirstOrDefault();
    }

    private static bool IsPathWithinMount(string path, string mountRoot)
    {
        if (mountRoot == "/")
        {
            return path.StartsWith("/", StringComparison.Ordinal);
        }

        return string.Equals(path, mountRoot, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(mountRoot + "/", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeForMountComparison(string path)
    {
        var normalized = path.Trim().Replace((char)92, '/');
        if (normalized.Length > 1)
        {
            normalized = normalized.TrimEnd('/');
        }

        return normalized;
    }
}
